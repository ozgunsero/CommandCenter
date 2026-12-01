# Faz 3 · Android uygulaması (telefon ve tablet)

Proje: `android/`. Paket `com.seroteknoloji.commandcenter`; Kotlin ve Jetpack Compose (Material 3); AGP 9.5.2, Kotlin 2.4.21, Compose BOM 2026.11.01. minSdk 26, targetSdk 36, compileSdk 37.1.

Arayüz `ui-ux-pro-max` ile tasarlandı. Kurallar [design-system/commandcenter/pages/android.md](../../design-system/commandcenter/pages/android.md) dosyasında, marka renkleri MASTER'dan geliyor ve dinamik renk kapalı.

## Ekranlar

| Karşılama | Eşleştirildi | Panel (açık) | Kontrol (koyu) |
|---|---|---|---|
| ![](ekranlar/01-karsilama.png) | ![](ekranlar/02-eslestirildi.png) | ![](ekranlar/03-panel.png) | ![](ekranlar/04-kontrol-koyu.png) |

Tablet (gezinme rayı, 3 sütun): ![](ekranlar/05-tablet-koyu.png)

Görüntüler emülatörde, USB yolu (`adb reverse`) üzerinden bu PC'de çalışan DevAgent'a bağlıyken alındı. Görünen telemetri ve pencere listesi gerçek.

## Kod yapısı

```
protocol/   Protocol.kt          zarf, mesaj modelleri (snake_case, bilinmeyen alanlar yok sayılır)
security/   Crypto.kt            imza yükleri, doğrulama kodu, Keystore imzalayıcı (StrongBox varsa), SPKI pinning
net/        BridgeConnection.kt  WSS istemcisi (JVM'de de çalışır), uygulama düzeyinde ping
            PairingFlow.kt       QR → eşleştirme; doğrulama kodunu yerel olarak da hesaplar
            ConnectionManager.kt aday sırası USB → bilinen IP'ler → elle/VPN → mDNS; üstel geri çekilme
            Discovery.kt         NSD (_ccbridge._tcp), pc_id ile arama
            Uploader.kt          parçalı/devam ettirilebilir HTTPS yükleme
data/       Profiles.kt          PC profilleri (AES-GCM, Keystore anahtarı), QR/derin bağlantı ayrıştırıcı
transfer/   Transfers.kt         kalıcı kuyruk + WorkManager işçisi (ön plan bildirimiyle ilerleme)
notify/     Notifier.kt          uyarı kanalları, isteğe bağlı arka plan izleme servisi
ui/         theme, icons (marka ikonları ImageVector olarak), components, screens
```

## Kontrol listesi

- [x] **Eşleştirme:** CameraX + ML Kit ile QR tarama; QR yoksa kodu elle yapıştırma; derin bağlantı (`ccbridge://pair`, `ccbridge://endpoint`), böylece sistem kamerasıyla okunan QR da uygulamayı açar.
- [x] **Doğrulama kodu:** Telefon kodu kendisi de hesaplar. PC'den gelen kod farklıysa bağlantıyı keser (araya girme tespiti).
- [x] **Cihaz anahtarı:** Keystore'da üretilir ve telefondan çıkarılamaz. Profiller şifreli saklanır; yedeklemeye ve cihaz aktarımına dahil edilmez.
- [x] **Bağlantı sırası:** USB → bilinen IP'ler → elle/VPN adresi → mDNS (DHCP ile IP değişse de yeniden eşleştirme gerekmez). Ağ değişince hemen yeniden dener. PC cihazı kaldırırsa "yeniden eşleştirin" durumuna geçer.
- [x] **Panel:** Canlı CPU, GPU, RAM, ağ ve disk kartları; tabular rakamlar, çizgi grafikler, eşik çizgisi. Aktif uyarılar bant olarak gösterilir; sistem bilgisi ve veri güncelliği görünür.
- [x] **Kontrol:**
  - Medya tuşları ve ses (kaydırıcı, sessiz).
  - Makro kartları.
  - Uygulama ızgarası (simgeler PC'den oturum token'ıyla çekilir).
  - Açık pencereler: öne getir, küçült, kapat (kapatma onaylı).
  - Güç komutları: onaylı ve iptal süresi açıklamalı.
- [x] **Gönder:**
  - Fotoğraf/video seçici, dosya seçici, galeriden "Paylaş → PC'ye gönder".
  - Kalıcı kuyruk; ilerleme, iptal ve yeniden deneme.
  - Kesintide kaldığı yerden devam; uygulama kapansa da WorkManager sürdürür.
- [x] **PC'ler ve ayarlar:** Birden çok PC ve etkin PC seçimi; elle/VPN adresi; PC kaldırma; tema (sistem/açık/koyu); arka planda uyarı alma.
- [x] **Uyarlanabilir yerleşim:** Telefonda alt gezinme ve 2 sütun, orta genişlikte ray ve 3 sütun, genişte ray, 4 sütun ve PC'ler için iki bölme. Dokunma hedefleri ≥ 48dp, edge-to-edge.
- [x] **Erişilebilirlik:** İkonlar dekoratif; anlamı metin ve `contentDescription` taşır. Durumlar renk + şekil + metinle gösterilir; canlı bölgeler (eşleştirme adımları) işaretlidir.
- [x] **Başlatıcı ikonu:** Adaptive; temalı (monochrome) katman var. Bildirim ikonları marka setinden üretildi.

## Testler

| Paket | Sonuç |
|---|---|
| .NET (`dotnet test tests/CommandCenter.Tests`) | 43/43 (3 yeni diller arası vektör testi) |
| Android JVM (`gradlew :app:testDebugUnitTest`) | 10/10 |

`LiveAgentTest`, Android'in ağ kodunu gerçek C# sunucusuna karşı çalıştırır:
- eşleştirme
- imzalı kimlik doğrulama
- telemetri aboneliği
- uygulama listesi
- kapsam reddi
- 5 MB parçalı yükleme ve tarih adlı kayıt
- yanlış parmak izinin reddi

Çalıştırmak için önce DevAgent'ı başlatın:

```powershell
dotnet run --project tools/CommandCenter.DevAgent -- --port 47830 --uri-file $env:TEMP\cc-uri.txt
```

Sonra testleri çalıştırın (DevAgent yoksa canlı test atlanır):

```powershell
$env:CC_DEVAGENT_FILE="$env:TEMP\cc-uri.txt"; cd android; .\gradlew.bat :app:testDebugUnitTest
```

`CrossPlatformVectorsTest` (Kotlin) ve `CrossPlatformVectorTests` (C#) aynı sabit girdilerden aynı doğrulama kodunu ve imza baytlarını üretmek zorundadır.

## Derleme

```powershell
cd android; $env:JAVA_HOME="C:\Program Files\Android\Android Studio\jbr"; .\gradlew.bat :app:assembleDebug
```

APK: `android/app/build/outputs/apk/debug/app-debug.apk`. Debug sürümü yaklaşık 50 MB; ML Kit modeli ve tam ikon kütüphanesi küçültülmemiş halde dahil. Release (R8) Faz 4'te.

## Faz 1/2 sözleşmesinden sapmalar ve notlar

- **Tek modül:** Faz 1'de önerilen çok modüllü yapı yerine paketlere ayrılmış tek `app` modülü kullanıldı. Bu boyutta derleme süresi ve bakım için daha basit.
- **Yazı tipi:** MASTER'da Inter yazıyordu; sistem yazı tipi (Roboto) ve tabular rakamlar kullanıldı. Inter'i gömmek Faz 4'e kaldı (yazı tipi dosyası ve lisans dosyası eklenecek).
- **Örnek kimlik:** Faz 1 belgesindeki örnek `pc_id` geçersiz bir base32 karakteri (`9`) içeriyordu; testler bunu yakaladı ve belge düzeltildi.
- **Arka plan izleme:** `specialUse` türünde ön plan servisi kullanıyor. Play Store'a gönderimde gerekçe yazılması gerekir.

## Doğrulanmayanlar

- Gerçek bir telefonda kamera ile QR tarama ve Wi-Fi/mDNS yolu denenmedi; emülatörde yalnızca derin bağlantı ve USB yolu kullanıldı.
- Kalıcı bildirimler, arka plan servisi ve galeriden paylaşım cihazda elle denenmedi.
- PC paneli (WinUI) ile telefonun aynı anda kullanıldığı bir senaryo yalnızca DevAgent ile denendi; PC arayüzündeki onay penceresi telefonla birlikte elle denenmedi.
