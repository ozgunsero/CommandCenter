# 01 · Mimari

> Faz 1 çıktısı. Bu belge bileşenleri, teknoloji seçimlerini ve süreç modelini tanımlar. Kod Faz 2'de yazılacak.

## 1. Sistem görünümü

```mermaid
flowchart LR
  subgraph Android["Android istemci (telefon / tablet)"]
    UI[Compose UI<br/>adaptive layout]
    CONN[ConnectionManager<br/>USB > LAN > mDNS > manuel]
    XFER[TransferWorker<br/>WorkManager + FGS]
    KS[(Android Keystore<br/>cihaz anahtarı)]
  end

  subgraph PC["Windows PC"]
    subgraph Agent["CommandCenter.Agent (kullanıcı oturumu, tepsi)"]
      SRV[Kestrel sunucu<br/>WSS + HTTPS :47820]
      PAIR[Eşleştirme + QR]
      APPS[Uygulama / makro motoru]
      FILES[Dosya alım servisi]
      ALERT[Eşik değerlendirici]
      ADB[ADB köprüsü<br/>adb reverse]
      TRAY[WinUI 3 panel + tepsi]
    end
    SENS["CommandCenter.SensorHost<br/>(Windows Service, LocalSystem)"]
    STORE[(%ProgramData% / %LocalAppData%<br/>config, cihazlar, sertifika)]
  end

  CONN -- "wss:// (TLS 1.3, pinned)" --> SRV
  XFER -- "https:// PUT parçaları" --> SRV
  SENS -- "Named pipe (ACL'li)" --> Agent
  ADB -. "USB: tcp:47820 → 127.0.0.1" .-> CONN
```

## 2. Teknoloji seçimleri

| Alan | Seçim | Gerekçe |
|---|---|---|
| PC dili/çatı | **.NET 10 (LTS) + C#** | LibreHardwareMonitorLib, Kestrel, Windows API erişimi aynı runtime'da. Native AOT ile hızlı açılış ve düşük bellek. |
| PC arayüzü | **WinUI 3 (Windows App SDK)** + H.NotifyIcon (tepsi) | Native Fluent kontroller, sistem açık/koyu tema takibi, Mica. WPF'ye göre güncel. |
| PC sunucu | **Kestrel (ASP.NET Core minimal API)**, tek port | WebSocket + HTTP aynı TLS uç noktasında; dosya yükleme için akış (streaming) desteği hazır. |
| Sensörler | **LibreHardwareMonitorLib** (PawnIO sürücülü sürüm) + PDH sayaçları + NVML/ADLX | CPU/GPU sıcaklığı için düşük seviye erişim şart; yük/RAM/disk/ağ için PDH yeterli. |
| Ekran yakalama (Faz 4) | **Windows.Graphics.Capture** + Media Foundation JPEG/WebP kodlama | Pencere veya monitör bazında, GPU hızlandırmalı. |
| Android | **Kotlin + Jetpack Compose + Material 3 Adaptive** | `ListDetailPaneScaffold` ve window size class ile telefon/tablet aynı kod tabanı. |
| Android ağ | **OkHttp** (WebSocket + HTTP), kotlinx.serialization | Sertifika pinning, HTTP/2, WS tek kütüphanede. |
| QR tarama | **CameraX + ML Kit Barcode (bundled)** | Google Play Services'a bağımlı olmadan çevrimdışı tarama. |
| Arka plan aktarım | **WorkManager** + kısa süreli Foreground Service (`dataSync`) | Kesinti sonrası devam, sistem kısıtlarına uyum. |
| Keşif | **mDNS / DNS-SD** (`_ccbridge._tcp`) | Windows 10+ yerleşik mDNS yanıtlayıcı; Android `NsdManager`. |

### Reddedilen alternatifler (kısa)
- **gRPC:** Android'de ek ağırlık, tarayıcı/araçla hata ayıklaması zor, ikili ekran kareleri için yine ayrı kanal gerekirdi. WebSocket + JSON yeterli gecikme sağlıyor (LAN'da < 5 ms).
- **Electron / Tauri:** "native, hafif" şartıyla çelişiyor; sensör erişimi yine .NET/C++ köprüsü istiyor.
- **Android Open Accessory (AOA):** USB için en düşük seviye ama iki tarafta da özel sürücü/kod; ADB reverse aynı işi daha az kodla yapıyor.

## 3. PC süreç modeli

İki süreç var, çünkü **sensör okumak yönetici yetkisi**, **uygulama başlatmak ise kullanıcı oturumu** istiyor. Tek bir servis (Session 0) masaüstüne pencere açamaz; tek bir yükseltilmiş (elevated) uygulama ise başlattığı her programı da yönetici yetkisiyle çalıştırır. İkisi de kabul edilemez.

| Süreç | Yetki | Görev |
|---|---|---|
| `CommandCenter.Agent.exe` | Normal kullanıcı, oturum açılışında başlar | Ağ sunucusu, eşleştirme, uygulama/makro, dosya alımı, pano, ekran yakalama, ADB köprüsü, arayüz |
| `CommandCenter.SensorHost` | Windows Service, LocalSystem | Yalnızca sensör okur; `\\.\pipe\ccbridge-sensors` üzerinden salt-okunur veri yayınlar |

- Named pipe ACL'i: yalnızca etkileşimli oturumdaki kullanıcı SID'i + SYSTEM okuyabilir. Pipe üzerinden **komut alınmaz** (yalnızca `subscribe(intervalMs)` ve `snapshot`).
- SensorHost kurulu değilse Agent "sınırlı mod"a geçer: yük, RAM, disk, ağ ve GPU (NVML/ADLX kullanıcı modunda) çalışır; CPU sıcaklığı `null` döner ve istemciye `capabilities` içinde bildirilir.

### Agent iç modülleri

```
CommandCenter.Agent
├─ Host/            Kestrel, TLS, yönlendirme, oturum yönetimi
├─ Protocol/        Zarf (envelope), mesaj tipleri, sürüm uzlaşması, şema doğrulama
├─ Pairing/         QR üretimi, pairing_token, onay diyaloğu, cihaz kaydı
├─ Security/        Sertifika, cihaz anahtarları, challenge/response, yetki kapsamları
├─ Telemetry/       SensorHost istemcisi + PDH, örnekleme, abonelik çoğullama
├─ Alerts/          Eşik kuralları, histerezis, olay üretimi
├─ Launcher/        Uygulama kataloğu, pencere odaklama, medya/ses/güç, makrolar
├─ Transfers/       Parçalı yükleme, devam etme, hedef klasör kuralları, adlandırma
├─ Clipboard/       Pano okuma/yazma, uzaktan metin girişi (Faz 4)
├─ Capture/         Ekran önizleme (Faz 4)
├─ Usb/             adb keşfi, track-devices, reverse yönetimi
└─ Ui/              WinUI 3 panel, tepsi menüsü
```

## 4. Android modül yapısı

```
app/                     Navigasyon, tema (açık/koyu), adaptive iskelet
core/protocol            Paylaşılan mesaj modelleri (kotlinx.serialization)
core/net                 ConnectionManager, OkHttp, pinning, yeniden bağlanma
core/security            Keystore anahtarı, imzalama, şifreli profil deposu
feature/pairing          QR tarama, onay, profil yönetimi
feature/dashboard        Telemetri, eşik uyarıları
feature/control          Uygulamalar, makro kartları, medya/güç
feature/transfer         Dosya seçimi, kuyruk, WorkManager işleri
feature/clipboard        Pano / metin (Faz 4)
```

## 5. Veri ve yapılandırma konumları (PC)

| Veri | Konum | Koruma |
|---|---|---|
| TLS sertifikası + özel anahtar | `%LocalAppData%\CommandCenter\tls.pfx` | DPAPI (CurrentUser) ile şifreli |
| Eşleşmiş cihazlar | `%LocalAppData%\CommandCenter\devices.json` | Açık anahtarlar + kapsamlar; gizli veri yok |
| Uygulama kataloğu, makrolar, eşikler | `%LocalAppData%\CommandCenter\config.json` | Yalnızca PC arayüzünden düzenlenir |
| Yarım aktarımlar | `<hedef kök>\.ccbridge-partial\` | 24 saat sonra temizlenir |
| Günlük | `%LocalAppData%\CommandCenter\logs\` | Token/anahtar asla yazılmaz |

## 6. Varsayılanlar

- Port: **47820** (TCP, ayarlanabilir). Tek port üzerinde WSS + HTTPS.
- Telemetri varsayılan aralığı 1000 ms, en az 250 ms.
- Protokol sürümü: **1**.
- Hedef: Windows 10 22H2+ / Windows 11; Android 8.0 (API 26)+, hedef SDK güncel.

## 7. Tasarım kuralları (iki platform için bağlayıcı)

- Mor/pembe degrade, neon parıltı, abartılı 3D, devasa yuvarlak kartlar ve süs ikonları yok.
- Sayısal değerler tabular rakam (`font-feature-settings: "tnum"` / WinUI `Typography.NumeralAlignment=Tabular`, Compose `fontFeatureSettings = "tnum"`).
- Renk rolleri:

| Rol | Kullanım | Açık tema | Koyu tema |
|---|---|---|---|
| `ok` (yeşil) | Normal, bağlı, tamamlandı | `#1E8E3E` | `#4CC26B` |
| `active` (mavi) | Etkin bağlantı, seçili sekme, ilerleme | `#1A66D2` | `#5B9BFF` |
| `warn` (turuncu) | Eşik aşımı, dikkat isteyen aksiyon | `#D9650B` | `#FF9A3D` |
| `critical` | Kritik eşik (turuncunun koyu tonu, kırmızıya kaçmadan) | `#B54708` | `#FFB066` |
| `surface` / `border` / `text` | Nötr yüzeyler | `#FFFFFF` / `#D9DCE1` / `#1B1D21` | `#16181C` / `#2C3036` / `#E8EAED` |

- Kenar yarıçapı en fazla 6–8 px; kartlar ince çizgiyle ayrılır, gölge minimum.
- Grafikler: tek çizgi + ince ızgara, alan dolgusu en fazla %10 opaklık, eşik çizgisi turuncu kesikli.
