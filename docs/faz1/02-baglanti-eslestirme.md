# 02 · Bağlantı ve Eşleştirme (Wi-Fi + QR + USB)

## 1. Taşıma katmanı

Tüm taşıma yolları **aynı uç noktaya** çıkar: `wss://<host>:47820/v1/ws` ve `https://<host>:47820/v1/...`.
USB, Wi-Fi ve VPN arasında fark yalnızca `<host>` değeridir; TLS, pinning ve kimlik doğrulama her yolda aynıdır. Böylece USB yolu "güvenilir kablo" diye ayrı bir zayıf mod açmaz.

| Yol | `<host>` | Ne zaman |
|---|---|---|
| USB (ADB reverse) | `127.0.0.1` | Kablo takılı + USB hata ayıklama açık + PC'de adb mevcut |
| Yerel ağ | Son bilinen LAN IP'si | Aynı Wi-Fi |
| mDNS çözümleme | `_ccbridge._tcp` kaydından gelen IP | DHCP IP değiştiyse |
| Manuel / VPN | Kullanıcının girdiği IP/host (ör. Tailscale `100.x`) | Harici ağ |

### Bağlantı önceliği (Android `ConnectionManager`)

```mermaid
flowchart TD
  A[Bağlan] --> B{127.0.0.1:47820<br/>açık mı? 300 ms}
  B -- evet --> U[USB yolu]
  B -- hayır --> C{Son LAN IP<br/>800 ms}
  C -- evet --> L[Wi-Fi yolu]
  C -- hayır --> D{mDNS: pc_id eşleşen<br/>kayıt, 2 sn}
  D -- evet --> E[IP'yi profilde güncelle] --> L
  D -- hayır --> F{Manuel / VPN host<br/>tanımlı mı?}
  F -- evet --> V[Uzak yol]
  F -- hayır --> X[Bağlantı yok:<br/>'QR ile güncelle' öner]
```

- Her aday için **TLS el sıkışmasında sertifika parmak izi** doğrulanır. Parmak izi tutmuyorsa o aday atlanır (yanlış PC'ye veya araya girene bağlanmaz).
- Bağlıyken USB takılırsa / çıkarılırsa `ConnectionManager` arka planda daha öncelikli yolu dener ve oturumu **sıcak geçişle** taşır (yeni WS açılır, `session.resume` ile abonelikler aktarılır, eski kapatılır).
- Yeniden bağlanma: üstel geri çekilme 0.5 → 1 → 2 → 4 → 8 sn (en fazla 15 sn), ağ değişimi olayında (`ConnectivityManager.NetworkCallback`) sıfırlanır.

## 2. Wi-Fi keşfi (mDNS / DNS-SD)

PC şu servisi yayınlar (Windows `DnsServiceRegister` API):

```
Servis : _ccbridge._tcp.local
Ad     : <PC adı>
Port   : 47820
TXT    : v=1
         id=<pc_id>             (16 bayt, base32, sabit)
         fp=<ilk 8 bayt SHA-256(SPKI), base32>
```

- `fp` kısaltılmış olsa da yalnızca **eşleme ipucu**dur; asıl doğrulama TLS'te tam parmak iziyle yapılır.
- mDNS yalnızca "Özel" (Private) ağ profilinde yayınlanır. Genel ağda yayın kapalı.

## 3. QR kod ile eşleştirme

### 3.1 QR içeriği

Tek satır URI (ASCII, QR sürüm ~10, hata düzeltme M):

```
ccbridge://pair?v=1
  &id=K7Q2M4ZRAXW3TB6P             pc_id
  &n=OZGUN-WS                       PC görünen adı (URL-encoded, en fazla 32 karakter)
  &h=192.168.1.20,10.8.0.4          aday IP'ler (öncelik sırasıyla, en fazla 4)
  &p=47820                          port
  &fp=3q2-7wE...                    SHA-256(SPKI), base64url, 43 karakter
  &t=Zx8...                         pairing_token: 128 bit rastgele, base64url, 22 karakter
  &e=1764590400                     son geçerlilik (Unix sn), oluşturulmadan +120 sn
```

- `pairing_token` **tek kullanımlıktır**, yalnızca PC'de eşleştirme penceresi açıkken geçerlidir ve PC tarafında yalnızca `SHA-256` özeti tutulur.
- QR her 120 sn'de ve her başarılı/başarısız denemeden sonra yenilenir.
- QR'ın yanında aynı bilgilerle **manuel giriş** için 8 karakterlik kısa kod + IP gösterilir (kamera kullanılamazsa). Kısa kod, `pairing_token`'ın kendisi değil, ayrı bir 40 bit kod; kaba kuvvete karşı en fazla 5 deneme.

### 3.2 Akış

```mermaid
sequenceDiagram
  autonumber
  participant U as Kullanıcı
  participant PC as PC Agent
  participant A as Android

  U->>PC: "Yeni cihaz eşleştir"
  PC->>PC: pairing_token üret, QR göster (120 sn)
  U->>A: QR'ı tara
  A->>A: URI'yi doğrula (v, e süresi, alanlar)
  A->>A: Keystore'da EC P-256 cihaz anahtarı üret (yoksa)
  A->>PC: TLS bağlantısı (fp ile pin) → WSS /v1/ws
  PC-->>A: hello {server_nonce, proto, pc_id}
  A->>PC: pair.request {pairing_token, device_pubkey, device_name, model, sig}
  Note over PC: token özeti + süre kontrolü<br/>sig: device_key ile ("ccbridge-pair-v1"‖server_nonce‖fp‖token) imzası
  PC->>PC: 6 haneli doğrulama kodu = HMAC-SHA256(token, pubkey‖fp) mod 10^6
  PC-->>A: pair.pending {verify_code}
  A->>U: "PC'de 482 913 görünüyor mu?"
  PC->>U: Onay diyaloğu: cihaz adı, model, 482 913, izin kapsamları
  U->>PC: Onayla (kapsamları seçerek)
  PC->>PC: device_id ata, devices.json'a kaydet, token'ı yak
  PC-->>A: pair.result {device_id, scopes, pc_name, endpoints}
  A->>A: Profil kaydet (pc_id, fp, host listesi, device_id)
  A->>PC: auth.response (normal oturum açılışına devam)
```

- **Tek seferlik onay** PC tarafında fiziksel kullanıcıdan alınır. QR fotoğrafı sızsa bile, eşleştirme PC önündeki kişinin onayı olmadan tamamlanmaz.
- Doğrulama kodu iki ekranda da gösterilir; aynı ağdaki bir saldırgan QR'ı başkası taramadan önce kullanmaya çalışırsa PC'deki diyalogda yabancı cihaz adı/kodu görünür.
- Reddedilirse veya 60 sn içinde onay gelmezse token yakılır, QR yenilenir.

### 3.3 Profil ve IP değişimi

Android profil kaydı (şifreli DataStore, anahtar Keystore'da):

```json
{
  "pc_id": "K7Q2M4ZRAXW3TB6P",
  "pc_name": "OZGUN-WS",
  "cert_fp": "3q2-7wE...",
  "device_id": "d_01JDX...",
  "hosts": [
    {"addr": "192.168.1.20", "kind": "lan", "last_ok": 1764590000},
    {"addr": "100.92.14.7",  "kind": "vpn", "last_ok": null}
  ],
  "port": 47820,
  "scopes": ["telemetry.read", "apps.launch", "files.write"]
}
```

- **Kimlik IP'ye değil, `pc_id` + sertifika parmak izine bağlıdır.** DHCP IP değiştirirse mDNS ile otomatik bulunur; profil güncellenir, yeniden eşleştirme gerekmez.
- mDNS engelliyse (misafir ağı, AP izolasyonu): kullanıcı PC'deki **"Bağlantı bilgisi" QR**'ını tarar. Bu QR'da `t` yoktur (`ccbridge://endpoint?...`); yalnızca host/port günceller ve `id` + `fp` mevcut profille eşleşmezse reddedilir.
- Sertifika yenilenirse (kullanıcı "kimliği sıfırla" derse) tüm cihazların yeniden eşleşmesi gerekir; bu bilinçli bir tasarımdır.

## 4. USB kablo bağlantısı

### 4.1 Birincil yol: ADB reverse

```
adb -s <seri> reverse tcp:47820 tcp:47820
```

Android'deki `127.0.0.1:47820` bağlantısı USB üzerinden PC'deki Agent'ın `127.0.0.1:47820` soketine tünellenir. İnternet ve Wi-Fi gerekmez.

**PC tarafı (Agent `Usb/` modülü):**
1. `adb.exe` bul: ayarlardaki yol → `%LOCALAPPDATA%\Android\Sdk\platform-tools` → `PATH`. Bulunamazsa panelde "USB modu için Android Platform Tools gerekli" + resmi indirme bağlantısı + klasör seçici gösterilir (otomatik indirme yok).
2. `adb track-devices` akışını dinle; yeni `device` durumundaki her seri için yalnızca **eşleşmiş bir Android'in** bağlanmasına izin verecek şekilde `reverse` kur. (Reverse kurulsa bile bağlantı yine TLS + cihaz anahtarıyla doğrulanır.)
3. `unauthorized` durumunda panelde "Telefonda USB hata ayıklama iznini onaylayın" mesajı.
4. Kablo çıkınca reverse kendiliğinden düşer; Android Wi-Fi'ye sıcak geçiş yapar.

**Android tarafı:**
- `127.0.0.1` adayı her bağlantıda ilk denenir (300 ms zaman aşımı, maliyeti düşük).
- Ek olarak `ACTION_POWER_CONNECTED` / USB durum yayını gelince yeniden değerlendirme tetiklenir.
- Kurulum sihirbazı: Geliştirici seçenekleri → USB hata ayıklama adımlarını gösterir.

**Agent'ın loopback'i dinlemesi:** Kestrel hem `0.0.0.0:47820` (LAN) hem `127.0.0.1:47820` dinler. Loopback'ten gelen bağlantı `transport=usb` olarak etiketlenir (yalnızca arayüz/istatistik için; güven seviyesi değişmez).

### 4.2 Yedek yol: USB tethering (RNDIS/NCM)

USB hata ayıklama açılamıyorsa: telefonda "USB tethering" açılır, PC yeni bir ağ arayüzü (genellikle `192.168.42.x`) alır. Agent bu arayüzü de dinler; Android bağlantısı yerel ağ yolu gibi davranır (`h` listesine PC'nin tethering IP'si eklenir, mDNS bu arayüzde de yayınlanır). Telefonun mobil verisini PC'ye paylaşma yan etkisi olduğundan yalnızca yedek olarak önerilir.

## 5. Harici ağ / VPN

- Desteklenen model: kullanıcının kendi tüneli (Tailscale, WireGuard, ZeroTier). Agent'ı doğrudan internete açmak (port yönlendirme) **önerilmez** ve arayüzde uyarı gösterilir.
- Agent varsayılan olarak yalnızca şu kaynak adreslerinden bağlantı kabul eder: loopback, RFC1918 (`10/8`, `172.16/12`, `192.168/16`), link-local, IPv6 ULA. "Uzak erişime izin ver" ayarı açılırsa CGNAT (`100.64/10`, Tailscale) ve kullanıcı tanımlı CIDR'ler eklenir.
- Windows Güvenlik Duvarı kuralı kurulumda yalnızca **Özel** profil için eklenir.

## 6. Oturum yaşam döngüsü (özet)

```
TCP → TLS (pin) → WS upgrade → hello → [pair.* | auth.*] → session.ready
→ abonelikler / istekler → ping/pong (15 sn) → kapanış veya session.resume
```

Ayrıntılar: [04-protokol.md](04-protokol.md).
