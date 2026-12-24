# 04 · İstemci–Sunucu Protokolü (v1)

Makine tarafından doğrulanabilir sözleşme: [`contracts/protocol-v1.schema.json`](../../contracts/protocol-v1.schema.json).
Her iki taraf da gelen mesajı bu şemaya göre doğrular; şemaya uymayan mesaj `err: bad_request` ile yanıtlanır.

## 1. Kanallar

| Kanal | Uç nokta | Kullanım |
|---|---|---|
| Kontrol | `wss://host:47820/v1/ws` (metin çerçeveleri, UTF-8 JSON) | İstek/yanıt, olaylar, telemetri |
| İkili akış | Aynı WS, ikili çerçeveler | Ekran önizleme kareleri (Faz 4) |
| Dosya | `https://host:47820/v1/transfers/...` | Parçalı, devam ettirilebilir yükleme |

Tek WS bağlantısı her şeyi çoğullar; dosya gövdeleri WS'yi tıkamasın diye HTTP'ye ayrılmıştır.

## 2. Zarf (envelope)

```json
{
  "t": "req",               // req | res | evt | err
  "id": 42,                 // req/res/err: istemcinin artan sayacı; evt: yok
  "op": "apps.launch",      // işlem adı (alan.eylem)
  "ts": 1764590400123,      // gönderenin saati, ms
  "d": { ... }              // işleme özgü gövde
}
```

- `res` ve `err`, karşılık geldiği `req` ile aynı `id` ve `op`'u taşır.
- Sunucu da istek başlatabilir (nadiren; ör. `session.ping`); sunucu kimlikleri negatif sayıdır, çakışma olmaz.
- İstek zaman aşımı istemcide varsayılan 10 sn (`apps.list` gibi yavaş işlemler için 30 sn).

### Hata gövdesi

```json
{ "t": "err", "id": 42, "op": "apps.launch",
  "d": { "code": "not_found", "message": "app_id bulunamadı", "retry": false } }
```

| `code` | HTTP karşılığı | Anlam |
|---|---|---|
| `bad_request` | 400 | Şema/alan hatası |
| `unauthenticated` | 401 | Oturum yok/süresi dolmuş |
| `scope_denied` | 403 | Kapsam yetkisi yok |
| `not_found` | 404 | Kimlik bulunamadı |
| `conflict` | 409 | Ofset uyuşmazlığı, yinelenen işlem |
| `unsupported` | 501 | Bu PC'de yetenek yok (ör. CPU sıcaklığı) |
| `rate_limited` | 429 | `retry_after_ms` alanıyla |
| `insufficient_storage` | 507 | Disk dolu |
| `internal` | 500 | Beklenmeyen hata |

### WS kapanış kodları

`4400` protokol hatası · `4401` kimlik doğrulama başarısız / iptal · `4403` eşleştirme kapalı · `4408` el sıkışma zaman aşımı · `4426` desteklenmeyen protokol sürümü · `4429` hız sınırı.

## 3. El sıkışma ve oturum

| op | Yön | Gövde |
|---|---|---|
| `hello` (evt) | S→C | `pc_id, pc_name, proto{min,max}, server_nonce, caps[]` |
| `pair.request` (req) | C→S | `pairing_token, device_pubkey (SPKI b64url), device_name, device_model, os_version, sig` |
| `pair.pending` (evt) | S→C | `verify_code` |
| `pair.request` (res) | S→C | `device_id, scopes[], pc_name, endpoints[]` |
| `auth.response` (req) | C→S | `device_id, client_nonce, ts, sig, proto, caps[]?` (telefon uygulamasının yetenekleri, örn. `phone.screen`; eski uygulama göndermez) |
| `auth.response` (res) | S→C | `session_id, session_token, expires_in, scopes[], caps[]` |
| `auth.refresh` (req/res) | C↔S | → yeni `session_token, expires_in` |
| `session.resume` (req) | C→S | `prev_session_id, subscriptions[]` — USB↔Wi-Fi sıcak geçiş |
| `ping` / `pong` | iki yön | `{}` — 15 sn'de bir; 45 sn yanıtsızlık → bağlantı ölü |

`caps` (yetenekler) örneği: `["telemetry.cpu_temp","telemetry.gpu","media","power","screen.capture","usb.adb"]`. İstemci arayüzü bu listeye göre öğe gizler/gösterir.

## 4. Telemetri

### Abonelik

```json
{ "t":"req","id":7,"op":"telemetry.subscribe",
  "d":{ "interval_ms":1000, "metrics":["cpu","gpu","ram","disk","net"] } }
→ { "t":"res","id":7,"op":"telemetry.subscribe",
    "d":{ "sub_id":"tm1", "interval_ms":1000, "schema":{...metrik tanımları...} } }
```

`telemetry.unsubscribe {sub_id}` ile durdurulur. İstemci ekran kapalıyken aralığı 5000 ms'ye çeker (`telemetry.update {sub_id, interval_ms}`).

### Kare (`telemetry.frame`, evt)

Bant genişliğini düşük tutmak için metrik tanımı aboneliğe bir kez gönderilir, karelerde yalnızca değerler gider:

```json
{ "t":"evt","op":"telemetry.frame","ts":1764590401000,
  "d":{
    "sub_id":"tm1", "seq":1201,
    "cpu":  { "load":23.4, "temp":61.0, "clock_mhz":4520, "power_w":48.2,
              "cores":[12.1,30.5,8.0,41.2] },
    "gpu":  [{ "id":"gpu0", "load":67.0, "temp":72.0, "vram_used_mb":6120, "vram_total_mb":12288,
               "power_w":182.5, "fan_pct":54 }],
    "ram":  { "used_mb":21450, "total_mb":32768 },
    "disk": [{ "id":"C:", "used_pct":71.2, "read_bps":1048576, "write_bps":20480, "temp":41.0 }],
    "net":  [{ "id":"Ethernet", "rx_bps":125000, "tx_bps":34000 }]
  } }
```

- Okunamayan değer `null` (sıfır değil). Birimler alan adında (`_mb`, `_bps`, `_w`, `_pct`) veya sabit: `load` %, `temp` °C.
- `telemetry.snapshot` (req) tek seferlik aynı yapıyı döndürür.
- `system.info` (req): CPU/GPU modeli, çekirdek sayısı, toplam RAM, disk listesi, OS sürümü, açık kalma süresi.

### Eşik kuralları ve uyarılar

Kurallar **PC'de** değerlendirilir (telefon arka planda olsa da kayıt tutulur, bağlanınca bekleyen uyarılar iletilir).

```json
{ "rule_id":"r1", "metric":"cpu.temp", "op":">", "value":85,
  "for_ms":10000, "clear_below":80, "severity":"warn", "enabled":true }
```

| op | Açıklama |
|---|---|
| `alerts.list` / `alerts.set` / `alerts.delete` | Kural yönetimi (`config.alerts` kapsamı) |
| `alert.raised` (evt) | `rule_id, metric, value, threshold, severity, since` |
| `alert.cleared` (evt) | `rule_id, value, duration_ms` |
| `alerts.active` (req) | Şu an aktif uyarılar |

- `for_ms`: değer bu süre boyunca eşiğin üstünde kalmalı (anlık sıçramalar uyarı üretmez).
- `clear_below`: histerezis; uyarı bu değerin altına inince kapanır.
- `severity`: `warn` (turuncu) | `critical` (koyu turuncu). Android bunları ayrı bildirim kanallarında gösterir.

## 5. Uygulama, makro ve kontrol

| op | Gövde (istek → yanıt) | Kapsam |
|---|---|---|
| `apps.list` | `{}` → `apps[]: {app_id, name, kind:"exe"\|"uwp"\|"lnk"\|"url", icon_url, running, pinned}` | `apps.launch` |
| `apps.launch` | `{app_id, args_profile?}` → `{pid}` | `apps.launch` |
| `windows.list` | `{}` → `windows[]: {hwnd, title, app_id?, pid, minimized}` | `apps.launch` |
| `windows.focus` | `{hwnd}` → `{}` | `apps.launch` |
| `windows.action` | `{hwnd, action:"minimize"\|"maximize"\|"restore"\|"close"}` | `apps.launch` |
| `macros.list` | `{}` → `macros[]: {macro_id, name, icon, color_role, step_count}` | `macros.run` |
| `macros.run` | `{macro_id}` → `{run_id}`; ilerleme `macro.progress` evt, sonuç `macro.done` evt | `macros.run` |
| `media.key` | `{key:"play_pause"\|"next"\|"prev"\|"stop"}` | `media.control` |
| `audio.get` / `audio.set` | `{volume:0-100, muted}`, `device_id?` | `media.control` |
| `audio.devices` | → çıkış cihazları, varsayılanı değiştirme | `media.control` |
| `power.action` | `{action:"lock"\|"sleep"\|"restart"\|"shutdown"\|"signout", confirm:true, delay_s?}` | `power.control` |

- `icon_url` göreli bir HTTPS yoludur (`/v1/icons/<hash>.png`), `session_token` ile çekilir ve istemcide önbelleğe alınır.
- `args_profile`: PC'de uygulama için önceden tanımlanmış argüman setlerinden birinin adı. Serbest argüman **gönderilemez**.
- Makro adımı türleri (yalnızca PC'de tanımlanır): `launch`, `focus`, `keys` (kısayol dizisi), `text`, `media`, `audio`, `wait`, `open_url`, `open_folder`. Kabuk komutu adımı, kullanıcı PC'de ayrıca "gelişmiş: komut adımlarına izin ver" ayarını açarsa eklenebilir ve makro kartında işaretlenir.

## 6. Dosya aktarımı (HTTPS)

Tasarım tus.io protokolünden esinlenen sade bir sözleşmedir. Tüm isteklerde `Authorization: Bearer <session_token>`.

### 6.1 Oluşturma

```
POST /v1/transfers
Content-Type: application/json

{ "client_ref": "android-media-12345",      // istemcideki idempotency anahtarı
  "name": "IMG_20261201_093012.jpg",
  "size": 4823011,
  "mime": "image/jpeg",
  "sha256": "b64url...",                     // isteğe bağlı, varsa tamamlamada doğrulanır
  "category": "image",                       // image | video | audio | document | archive | other
  "captured_at": "2026-12-01T09:30:12+03:00",// EXIF/MediaStore tarihi, yoksa null
  "source": "camera" }                       // camera | gallery | downloads | share | other

201 Created
{ "transfer_id":"tr_01JDX...", "offset":0, "chunk_size":4194304,
  "expires_at":"2026-12-02T09:30:12Z" }
```

Aynı `client_ref` + `size` ile tekrar `POST` edilirse mevcut aktarım ve güncel `offset` döner (`200 OK`) — telefon yeniden başlasa bile kaldığı yerden devam eder.

### 6.2 Parça yükleme

```
PUT /v1/transfers/{id}
Upload-Offset: 8388608
Content-Type: application/octet-stream
Content-Length: 4194304
<bayt>

204 No Content
Upload-Offset: 12582912
```

- `Upload-Offset` sunucudakiyle eşleşmezse `409 conflict` + gövdede güncel `offset`.
- Önerilen parça 4 MiB (Wi-Fi), USB'de 8 MiB; en fazla 16 MiB.

### 6.3 Durum, tamamlama, iptal

| İstek | Yanıt |
|---|---|
| `HEAD /v1/transfers/{id}` | `Upload-Offset`, `Upload-Length` başlıkları |
| `POST /v1/transfers/{id}/complete` | `200 {final_path_display, saved_name, size}` · `422` özet uyuşmazlığı |
| `DELETE /v1/transfers/{id}` | `204` — kısmi dosya silinir |

WS üzerinden olaylar: `transfer.saved {transfer_id, saved_name, folder_label}` (PC'de bildirim de gösterilir).

### 6.4 Hedef klasör ve adlandırma (PC kuralları)

Varsayılan kurallar (PC panelinden değiştirilebilir):

| `category` | Hedef |
|---|---|
| `image` | `%USERPROFILE%\Pictures\CommandCenter\{yyyy}\{MM}` |
| `video` | `%USERPROFILE%\Videos\CommandCenter\{yyyy}\{MM}` |
| `audio` | `%USERPROFILE%\Music\CommandCenter` |
| `document`, `archive`, `other` | `%USERPROFILE%\Downloads\CommandCenter` |

Ad şablonu (varsayılan): `{date:yyyy-MM-dd_HHmmss}_{device}_{stem}{ext}`
- `date` = `captured_at`, yoksa alım zamanı.
- `device` = cihazın kısa adı (temizlenmiş).
- `stem` = temizlenmiş özgün ad. Çakışmada `_2`, `_3` … eklenir.
- `final_path_display` istemciye yalnızca bilgi amaçlı gösterilir; istemci yol belirleyemez.

## 7. Pano ve metin (Faz 4'te uygulandı)

> Faz 4 kesinleştirmeleri: `clipboard.get` türleri `text | url | image | files | empty` ve yanıtta `length` var; görüntü/dosya içeriği aktarılmaz.
> `clipboard.watch {enabled}` açıkken `clipboard.changed` en fazla 120 karakterlik önizleme taşır. `input.text` en fazla 4096 karakter ve isteğe bağlı `enter` alır.

| op | Gövde | Kapsam |
|---|---|---|
| `clipboard.get` | → `{kind:"text"\|"url"\|"image"\|"empty", text?, image_url?}` | `clipboard.rw` |
| `clipboard.set` | `{text}` (en fazla 256 KiB) | `clipboard.rw` |
| `input.text` | `{text, enter?:bool}` — odaktaki pencereye Unicode olarak yazar | `clipboard.rw` |
| `clipboard.changed` (evt) | `{kind, preview}` — yalnızca istemci `clipboard.watch` açtıysa | `clipboard.rw` |
| `input.pointer` (1.5.1) | `{action:"move"\|"scroll"\|"down"\|"up"\|"click", dx?, dy?, button?:"left"\|"right"}` → `{screen, screens, blocked?}` | `input.control` |

`input.pointer` (PC özelliği `pointer`): `move` fiziksel piksel, `scroll` tekerlek birimidir (120 = bir diş; `dy` artı = yukarı, `dx` artı = sağ).
- Hedefi PC hesaplar: imleç bütün monitörlerin masaüstünde ilerler. Ekranların boyu farklıysa kenarın karşısı boş olan bölümünde takılmaz, yandaki ekranın en yakın satırına geçer.
- Yanıttaki `screen` imlecin bulunduğu ekrandır (1'den başlar). `blocked: true` ise imlecin altındaki pencere yönetici yetkisiyle çalışıyordur; Windows tıklamayı ona iletmez.
- `down` ile basılan düğme `up` gelince, bağlantı kopunca ya da 3 sn boyunca hiç `input.pointer` gelmeyince bırakılır; telefon basılı tutarken saniyede bir `move` (0, 0) gönderir.
- PC kilitliyken ya da güvenli ekran (yönetici onayı) açıkken `unavailable` döner; `up` her zaman işlenir.

## 8. Ekran önizleme (Faz 4'te uygulandı)

> Faz 4 kesinleştirmeleri:
> - `screen.sources` → `sources[]: {source_id ("m:0" | "w:<hwnd>"), kind, title, width, height, primary}`.
> - `screen.capture` → `{image_url: "/v1/screen/<id>.jpg", width, height, format: "jpeg"}`. Görüntü 60 sn boyunca yalnızca isteyen cihaz tarafından HTTPS ile alınabilir.
> - `screen.stream.start` → `{stream_id (1–65535, tamsayı), fps, max_w}` (fps ≤ 10, max_w ≤ 1920).
> - Akış kendiliğinden biterse `screen.stream.ended {stream_id, reason: replaced | source_gone | capture_failed | no_ack}` olayı gelir.
> - Yalnızca JPEG kodlanır.

| op | Gövde | Kapsam |
|---|---|---|
| `screen.sources` | → `monitors[]`, `windows[]` (id, başlık, boyut) | `screen.view` |
| `screen.capture` | `{source_id, format:"webp"\|"jpeg", max_w}` → `{image_url}` (tek kare, HTTPS ile alınır) | `screen.view` |
| `screen.stream.start` | `{source_id, fps:1-10, max_w, quality:30-90}` → `{stream_id}` | `screen.view` |
| `screen.stream.stop` | `{stream_id}` | `screen.view` |

İkili WS çerçevesi biçimi (little-endian):

```
0   u8   magic = 0xCB
1   u8   tür   = 0x01 (ekran karesi)
2   u16  stream_id (oturum içi sayısal)
4   u32  seq
8   u64  ts_ms
16  u16  genişlik
18  u16  yükseklik
20  u8   format (1=jpeg, 2=webp)
21  u8[3] ayrılmış
24  ...  görüntü baytları
```

Akış kontrolü: istemci her kareyi `screen.ack {stream_id, seq}` ile onaylar; sunucu onaylanmamış kare sayısı 2'yi geçerse yeni kare üretmez (yavaş ağda birikme olmaz).

### 8.1 Telefonun ekranı PC'de

Yukarıdakinin tersi: telefon kendi ekranını aynı bağlantıdan PC'ye gönderir. PC isterse başlar; **izni her seferinde telefonda, Android'in kendi sorusu verir**, bu yüzden PC tarafında ayrı bir kapsam yoktur. Yalnızca görüntüdür: ses ve kontrol yoktur. Destekleyen telefon `auth.response` isteğindeki `caps` listesinde `phone.screen` bildirir; PC bunu bildirmeyen telefona istek göndermez.

| op | Yön | Gövde |
|---|---|---|
| `phone.screen.start` (evt) | PC → telefon | `{stream_id (1–65535), max_side, fps, bit_rate}`. Yeni istek süren paylaşımın yerine geçer. |
| `phone.screen.stop` (evt) | PC → telefon | `{stream_id}` |
| `phone.screen.ack` (evt) | PC → telefon | `{stream_id, seq}`: bu kareye kadar hepsi gösterildi |
| `phone.screen.state` (req) | telefon → PC | `{stream_id, state, reason?, message?}` → `{}` |

- `state: asking` → telefon kullanıcısına soruyor; `reason: app` (soru ekranda) ya da `notification` (uygulama arka planda, bildirime dokunulması gerekir).
- `state: live` → izin verildi, kareler geliyor.
- `state: ended` → `reason: denied` (izin verilmedi) | `stopped` (telefonda durduruldu; Android 15 ve üstü ekran kilitlenince de durdurur) | `hidden` (uygulama arka planda ve bildirim izni yok, soru gösterilemedi) | `failed` (`message` ile).
- Telefon `start` isteğini 10 saniye içinde hiç yanıtlamazsa PC vazgeçer. Soru göründükten sonra süre işlemez. Paylaşırken telefon 3 saniyede bir `ping` gönderir; PC 10 saniye mesaj almazsa ya da bağlantı koparsa paylaşım biter (sessizlikte PC bağlantıyı da kapatır).

İkili WS çerçevesi (telefon → PC, little-endian) §8 ile aynı 24 baytlık başlığı kullanır:

```
0   u8   magic = 0xCB
1   u8   tür   = 0x02 (telefon ekranı)
2   u16  stream_id
4   u32  seq (1'den başlar)
8   u64  pts_us (mikrosaniye)
16  u16  genişlik
18  u16  yükseklik
20  u8   format (3=h264)
21  u8   bayraklar (bit 0: anahtar kare)
22  u8[2] ayrılmış
24  ...  bir H.264 erişim birimi (Annex B; anahtar karede başında SPS/PPS)
```

Telefon dönünce genişlik ve yükseklik değişir; yeni boyutun ilk karesi her zaman anahtar karedir. Akış kontrolü: PC her kareyi onaylar. Onaysız kareler 8 taneye ya da 512 KB'a ulaşınca telefon kodlayıcıyı bekletir, Android de o arada kare üretmez. Böylece yavaş ağda görüntü seyrekleşir ama geride kalmaz.

## 9. Telefon düzeni (1.5.1)

Telefonun sayfaları ve widget'ları PC'de dizilir ve PC'de saklanır (`phone-layout.json`); bu PC'ye bağlanan bütün telefonlarda aynıdır. Destekleyen PC, `session.ready` yeteneklerinde `layout` bildirir.

| op | Gövde | Kapsam |
|---|---|---|
| `layout.get` | → `{layout: {version, pages: [{id, title, icon, widgets: [{id, type, portrait?, landscape?, options?}]}]}}` | yok (eşleşmiş cihaz) |
| `layout.changed` (evt) | gövdesiz; telefon düzeni `layout.get` ile yeniden ister | yok |

- Yerler ızgara hücresidir (`{x, y, w, h}`): dikey 6×12, yatay 12×6. Bir yönün yeri yoksa widget o yönde görünmez.
- Widget türleri, en küçük boyları, seçenekleri, sayfa ikonları ve hazır düzen `contracts/widgets-v1.json` dosyasındadır; PC ve telefon testleri kendi tanımlarını bu dosyayla karşılaştırır.
- Bir widget'ın görünümü `look` seçeneğidir (örn. saat: `digital`, `analog-rings`). Eski telefon bu seçeneği yok sayar ve hazır görünümü çizer.
- Telefon son düzeni saklar ve çevrimdışıyken onu gösterir. Tanımadığı bir türün yerinde "güncelleme gerekli" iletisi durur.
- Güç menüsü ve "Tümü" ekranı düzende yer almaz; telefonda her zaman bulunur.

## 10. İşlemler, Bluetooth, Discord, AI kotaları ve Zelora Tune

PC özellikleri: `processes`, `bluetooth`, `discord`, `quota`, `zelora`. Alanların tamamı `contracts/protocol-v1.schema.json` dosyasındadır.

| İşlem | Gövde → yanıt | Kapsam |
|---|---|---|
| `processes.list` | `{max?, sort?:"cpu"\|"mem"}` → `{processes, total}` (aynı adlı işlemler toplanır) | `telemetry.read` |
| `processes.end` | `{name, confirm:true}` → `{ended, failed}` | `pc.manage` |
| `bluetooth.get`, `bluetooth.set` | `{}` / `{on}` → `{available, on, devices, message?}` | `pc.manage` |
| `discord.get` | `{channels?, chat?}` → `{status, voice?, servers?, notes?, chat?, …}` | `discord.use` |
| `discord.act` | `{action:"mute"\|"deafen"\|"leave"\|"join"\|"chat"\|"clear", on?, channel?}` → `discord.get` yanıtı | `discord.use` |
| `quota.get` | `{provider?, refresh?}` → `{providers}` (PC'de Ayarlar → Hizmetler'deki sırayla) | `telemetry.read` |
| `zelora.status`, `zelora.boost` | `{}` → `{status, mode?, version?, message?}` | `zelora.control` |
| `zelora.mode` | `{mode:"game"\|"work", on}` → `zelora.status` yanıtı | `zelora.control` |

Zelora Tune'un `status` değeri: `ready`, `busy`, `not_running` (PC'de açık değil), `disabled` (Zelora'nın ayarlarında izin verilmemiş). `mode` (`none`, `game`, `work`) yalnızca ilk ikisinde vardır. Yapılamayan mod değişimi ve hızlandırma `unavailable` hatası döndürür. Yanıt 17 saniyeyi bulabilir; bu istekler ayrı yürür, sonraki isteklerin yanıtı önce gelebilir.

Kotalar yalnızca bir telefon ya da PC'nin Ayarlar sayfası sorduğunda okunur; yanıt 5 dakika saklanır, `refresh` en çok 30 saniyede bir yeniden okutur.

## 11. Sürümleme ve uyumluluk

- `proto` tamsayıdır. İstemci `auth.response.proto` ile kullanacağı sürümü seçer; `hello.proto` aralığı dışındaysa `4426`.
- Aynı sürüm içinde: **alan ekleme serbest**, bilinmeyen alanlar yok sayılır; alan silme/anlam değiştirme yeni sürüm gerektirir.
- Bilinmeyen `op` → `err: unsupported` (bağlantı kapanmaz).
