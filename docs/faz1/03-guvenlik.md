# 03 · Güvenlik ve Kimlik Doğrulama

## 1. Tehdit modeli

| Tehdit | Örnek | Karşı önlem |
|---|---|---|
| Aynı ağdaki pasif dinleyici | Kafe / ofis Wi-Fi | TLS 1.3 zorunlu; düz `ws://` / `http://` hiç dinlenmez |
| Araya giren (MITM) | ARP spoofing, sahte mDNS kaydı | Sertifika parmak izi QR ile taşınır ve pinlenir; CA güveni kullanılmaz |
| Yetkisiz cihazın eşleşmesi | QR fotoğrafının çalınması | Tek kullanımlık, 120 sn ömürlü token + PC'de fiziksel onay + doğrulama kodu |
| Çalınan telefon | Kilitli olmayan, eşleşmiş cihaz | PC'den tek tıkla iptal; Android'de isteğe bağlı biyometrik kilit; kapsam sınırlaması |
| Telefondan keyfi komut | Saldırgan kontrollü istemci | **Keyfi kabuk komutu yok**: yalnızca PC'de tanımlı uygulama/makro kimlikleri çalıştırılır |
| Dosya ile yol aşımı | `../../Windows/System32/x.dll` | Dosya adı sunucuda temizlenir, hedef yol sunucu kurallarıyla belirlenir |
| Kaba kuvvet / DoS | Eşleştirme denemesi seli | IP başına hız sınırı, eşzamanlı bağlantı sınırı, el sıkışma zaman aşımı |
| Yetki yükseltme (PC) | Telefon üzerinden yönetici yetkisi | Agent kullanıcı yetkisiyle çalışır; SensorHost komut kabul etmez |

Kapsam dışı: PC'nin kendisinin ele geçirilmesi, root'lu/ele geçirilmiş Android.

## 2. Kimlikler ve anahtarlar

| Kimlik | Nerede üretilir | Biçim | Saklama |
|---|---|---|---|
| **PC kimliği (`pc_id`)** | İlk çalıştırma | 80 bit rastgele, base32 (16 karakter) | `config.json` |
| **PC TLS anahtarı** | İlk çalıştırma | ECDSA P-256, öz-imzalı X.509, 10 yıl | `tls.pfx`, DPAPI CurrentUser |
| **`cert_fp`** | Türetilir | `SHA-256(SubjectPublicKeyInfo)`, base64url | QR + Android profili |
| **Cihaz anahtarı** | Android, eşleştirmede | EC P-256, **Android Keystore** (StrongBox varsa), dışa aktarılamaz | Keystore |
| **`device_id`** | PC, onayda | `d_` + ULID | `devices.json` + Android profili |
| **`pairing_token`** | PC, QR başına | 128 bit rastgele | PC'de yalnızca SHA-256 özeti, bellekte |
| **`session_token`** | PC, her oturumda | 256 bit opak, 15 dk ömür, yenilenebilir | Yalnızca bellek (iki taraf) |

Neden **uzun ömürlü bearer `auth_token` değil, cihaz anahtarı?** Telefonda kalıcı bir token kopyalanabilir; Keystore'daki özel anahtar ise cihazdan çıkarılamaz. PC'de yalnızca açık anahtar tutulduğu için `devices.json` sızsa bile cihaz taklit edilemez. İstemde geçen `auth_token` kavramı bu tasarımda kısa ömürlü `session_token` olarak karşılanır.

Pinning SPKI üzerinden yapıldığından sertifika aynı anahtarla yeniden imzalanabilir (süre uzatma) ve cihazların yeniden eşleşmesi gerekmez.

## 3. Oturum açma (eşleşmiş cihaz)

```mermaid
sequenceDiagram
  autonumber
  participant A as Android
  participant PC as PC Agent
  A->>PC: TLS 1.3 (SPKI pin = cert_fp)
  A->>PC: WSS /v1/ws
  PC-->>A: hello {pc_id, proto:{min:1,max:1}, server_nonce(32B), caps}
  A->>PC: auth.response {device_id, client_nonce(32B), ts, sig}
  Note over PC: sig = ECDSA-P256-SHA256(device_key,<br/>"ccbridge-auth-v1" ‖ server_nonce ‖ client_nonce ‖ cert_fp ‖ device_id ‖ ts)
  PC->>PC: device_id kayıtlı ve iptal edilmemiş mi?<br/>imza geçerli mi? |ts - now| < 120 sn?
  PC-->>A: session.ready {session_id, session_token, expires_in:900, scopes, caps}
```

- `cert_fp`'nin imzaya dahil edilmesi **kanal bağlama** sağlar: başka bir TLS uç noktasına aktarılan imza geçersizdir.
- `server_nonce` tek kullanımlıktır; tekrar oynatma (replay) engellenir.
- `session_token`, aynı oturumun HTTP isteklerinde (`Authorization: Bearer ...`) kullanılır: dosya yükleme, ekran karesi indirme. WS kapanınca 60 sn sonra geçersiz olur; `auth.refresh` ile yenilenir.
- Başarısız kimlik doğrulama: bağlantı `4401` ile kapatılır; IP başına 10 başarısızlık / 5 dk → 15 dk blok.

## 4. Yetki kapsamları (scopes)

Eşleştirme diyaloğunda PC kullanıcısı seçer; sonradan PC panelinden değiştirilebilir. İstemci yalnızca sahip olduğu kapsamların işlemlerini çağırabilir; aksi `403 scope_denied`.

| Kapsam | İzin verdiği | Varsayılan |
|---|---|---|
| `telemetry.read` | Sensör akışı, eşik uyarıları | Açık |
| `apps.launch` | Katalogdaki uygulamaları açma, pencere odaklama | Açık |
| `macros.run` | PC'de tanımlı makroları çalıştırma | Açık |
| `media.control` | Oynat/duraklat, ses düzeyi, sessiz | Açık |
| `power.control` | Kilitle, uyku, yeniden başlat, kapat | **Kapalı** |
| `files.write` | PC'ye dosya gönderme | Açık |
| `clipboard.rw` | Pano okuma/yazma, uzaktan metin girişi | Kapalı |
| `screen.view` | Ekran önizleme / görüntü yakalama | **Kapalı** |
| `config.alerts` | Eşik kurallarını telefondan düzenleme | Açık |
| `input.control` | Touchpad: fareyi telefondan yönetme (1.5.1) | **Kapalı** |
| `pc.manage` | İşlem sonlandırma, Bluetooth'u açma ve kapatma | **Kapalı** |
| `discord.use` | Discord: ses kanalı, bildirimler ve iletiler | **Kapalı** |
| `zelora.control` | Zelora Tune: oyun modu, çalışma modu, hızlandırma (1.5.8) | **Kapalı** |

Ek kurallar:
- İzinler PC'de değiştirilince cihazın açık bağlantısı kapatılır; telefon hemen yeniden bağlanıp yeni izinleri öğrenir (1.5.1).
- `power.control` işlemleri `confirm: true` alanı ister ve PC'de 10 sn'lik iptal edilebilir bir geri sayım bildirimi gösterir (yeniden başlat/kapat için).
- `processes.end` `confirm: true` ister; Windows'un kendi işlemleri ve CommandCenter sonlandırılamaz.
- Discord uygulama kaydı ve oturumu PC'de DPAPI ile şifreli tutulur. İletiler ve bildirimler yalnızca bellektedir; diske ve günlüğe yazılmaz.
- Zelora Tune yalnızca bu PC'deki yerel borusundan (`\\.\pipe\ZeloraTune.Remote.v1`) yönetilir; ağ portu açılmaz. Telefon yalnızca iki moddan birini ve hızlandırmayı isteyebilir. İki ayrı izin gerekir: CommandCenter'da `zelora.control`, Zelora'nın ayarlarında "CommandCenter'dan kontrole izin ver". Yönetici hakkı isteyen Zelora'yı CommandCenter başlatmaz ve boruya bağlanırken kimliğini kullanma hakkı vermez.
- AI kotaları, araçların kendi kullanım raporlarından okunur; CommandCenter bu hesapların anahtarlarını okumaz.
- `screen.view` etkinken PC tepsi simgesi turuncu nokta ile işaretlenir ve önizleme başladığında bildirim gösterilir.
- Makro adımları yalnızca PC arayüzünde tanımlanır; telefon yalnızca `macro_id` gönderir. Telefon makro **oluşturamaz/düzenleyemez**.

## 5. Ağ sertleştirme

- TLS 1.3 tercih edilir; Windows 10 SChannel TLS 1.3 sunucu desteklemediği için 1.2 de açıktır (Faz 2 kararı). Güvenlik SPKI pinning + imzalı el sıkışmaya dayanır.
- Kaynak IP filtresi: bkz. [02 §5](02-baglanti-eslestirme.md#5-harici-ağ--vpn).
- Sınırlar: eşzamanlı en fazla 8 WS oturumu, el sıkışma (TLS + hello→auth) 10 sn, WS mesajı en fazla 1 MiB (JSON), HTTP parça en fazla 16 MiB.
- Eşleştirme penceresi kapalıyken `pair.request` → `4403 pairing_closed`.
- `Origin` başlığı içeren WS istekleri reddedilir (tarayıcıdan sahte istekleri engeller).

## 6. Dosya alımı güvenliği

- İstemcinin gönderdiği ad yalnızca **ipucu**dur: yol ayırıcıları, `..`, ADS (`:`), Windows ayrılmış adları (`CON`, `NUL`, …), kontrol karakterleri temizlenir; en fazla 120 karakter.
- Hedef klasör istemciden alınmaz; `category` değerine göre PC'deki kurallar belirler.
- Yazılan dosyaya **Mark-of-the-Web** (`Zone.Identifier`, ZoneId=3) eklenir; böylece gelen `.exe`/`.ps1` vb. Windows SmartScreen korumasına tabi olur. Agent gelen dosyayı **asla çalıştırmaz**.
- Disk boş alanı kontrolü: oluşturma anında `size` + %5 pay yoksa `507 insufficient_storage`.

## 7. Android tarafı

- Profil, Keystore anahtarıyla şifrelenmiş DataStore'da; `allowBackup=false`, `dataExtractionRules` ile profil yedeklenmez (cihaz anahtarı zaten taşınamaz).
- Ağ güvenlik yapılandırması: cleartext tamamen kapalı; pinning OkHttp `CertificatePinner` yerine özel `X509TrustManager` ile (öz-imzalı sertifika + SPKI karşılaştırma).
- İsteğe bağlı: uygulama açılışında / `power.control` ve `screen.view` öncesinde `BiometricPrompt`.

## 8. İptal ve denetim

- PC paneli: eşleşmiş cihaz listesi (ad, model, son görülme, yol: USB/Wi-Fi/VPN, kapsamlar) + "İptal et". İptal anında açık oturumlar `4401 revoked` ile kapanır.
- Denetim günlüğü (`logs/audit-YYYY-MM.jsonl`): eşleştirme, oturum açma, uygulama/makro/güç komutları, dosya alımı (ad, boyut, hedef), pano ve ekran erişimi. İçerik (pano metni, dosya içeriği) günlüğe yazılmaz.
