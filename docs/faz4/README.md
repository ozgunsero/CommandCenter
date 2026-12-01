# Faz 4 · Pano, ekran önizleme, cila, testler ve paketleme

## Yeni özellikler

### Pano ve metin köprüsü (`clipboard.rw` izni, varsayılan olarak kapalı)
- **PC tarafı:** `ClipboardService` panoyu Win32 API'siyle okur ve yazar (yalnızca Unicode metin, en fazla 256 KB). Pano kısa süre başka bir uygulamada kilitliyse birkaç kez yeniden dener. Değişiklikleri pencere açmadan, sıra numarasını yoklayarak izler.
- **Telefonda Gönder → "Metin ve pano":**
  - "PC panosuna": metni PC'nin panosuna kopyalar.
  - "PC'de yaz": odaktaki pencereye klavyeyle yazar; isteğe bağlı olarak sonunda Enter'a basar.
  - "PC panosunu al": PC'deki metni gösterir, "Telefona kopyala" ile telefonun panosuna alınır.
  - "PC'de kopyalananları canlı göster": PC'de bir şey kopyalandıkça telefonda belirir.
- Denetim günlüğüne yalnızca işlem ve karakter sayısı yazılır, metnin kendisi yazılmaz.

### Ekran önizleme (`screen.view` izni, varsayılan olarak kapalı)
- **PC tarafı:** `ScreenCapture` monitörleri ve pencereleri GDI ile yakalar, JPEG olarak kodlar.
  - Tek kare 60 saniye boyunca yalnızca isteyen cihaza HTTPS ile verilir.
  - Canlı akış 1–10 kare/sn hızında ikili WebSocket çerçeveleriyle gider. Telefon iki kareyi onaylamadan PC yenisini üretmez, böylece yavaş ağda kareler birikmez; 15 saniye onay gelmezse akış kendiliğinden durur.
- **Gizlilik göstergeleri:** Ekran izlenirken PC'de üç işaret var:
  - tepsi ikonunda turuncu nokta (`AppIcon-live.ico`) ve izleyen cihazın adını gösteren ipucu,
  - başlık çubuğunda "Ekran izleniyor: …",
  - Windows bildirimi.
- **Telefonda yeni "Ekran" sekmesi:**
  - Kaynak seçimi (monitörler ve pencereler).
  - Tek kare ya da canlı izleme; 1, 2 veya 5 kare/sn.
  - İki parmakla yakınlaştırma, çift dokunuşla sıfırlama.
  - Sekmeden çıkınca akış durur.

### Eşik uyarıları cilası
- **Telefon Panel'i:** Kural listesi; aç/kapat, ekle, düzenle, sil (`config.alerts` izni). Ölçüm, koşul, sınır, kapanma değeri (histerezis), süre ve önem seçilebilir; değerler doğrulanır.

### Görsel ve hata cilası
- **Android:** Inter yazı tipi eklendi (değişken font, SIL OFL lisansı `assets/licenses/Inter-OFL.txt` içinde).
- **Android:** Ekran sekmesindeki durum satırı düzeltildi.
- **PC:** Etkinlik akışında pano ve ekran olayları da görünüyor.
- **SensorHost:** Manifest `asInvoker` oldu. Servis zaten LocalSystem olarak çalışıyor; elle çalıştırıldığında artık yönetici yetkisi (UAC) istemiyor.

## Testler

| Paket | Sonuç | Yeni |
|---|---|---|
| .NET | **46/46** | Pano gidiş-dönüşü (kullanıcının panosu sonra geri yüklenir), ekran kaynakları ve tek kare, akışta kare birikmemesi ve onay, **sözleşme testi** |
| Android JVM | **11/11** | `LiveAgentPhase4Test`: Kotlin'in ikili kare ayrıştırıcısı C#'ın kodladığı gerçek kareleri okuyor |

**Sözleşme testi:** Gerçek bir oturumda gönderilen ve alınan her metin mesajı [`contracts/protocol-v1.schema.json`](../../contracts/protocol-v1.schema.json) şemasına göre doğrulanıyor (JsonSchema.Net). Şema bu fazda pano ve ekran işlemleriyle genişletildi. Testte bilerek gönderilen geçersiz bir isteği de şema doğru şekilde reddetti.

Canlı Android testleri için DevAgent'ı tüm izinlerle başlatın (güç izni test sırasında PC kilitlenmesin diye hiçbir zaman verilmez):

```powershell
dotnet run --project tools/CommandCenter.DevAgent -- --port 47830 --uri-file $env:TEMP\cc-uri.txt --all-scopes
```

**Release APK emülatörde doğrulandı (R8 açık):** Derin bağlantıyla eşleştirme, panel, Ekran sekmesinde kaynak listesi ve 2 kare/sn canlı akış (bu PC'nin gerçek ekranı) ve Gönder sekmesindeki pano kartı çalıştı.

## Paketleme

```powershell
./packaging/build-release.ps1 -Version 0.4.0
```

| Çıktı (`artifacts/release/`) | Boyut | İçerik |
|---|---|---|
| `CommandCenter-0.4.0-x64.msi` | 84 MB | Makine geneli kurulum, Türkçe arayüz |
| `CommandCenter-0.4.0.apk` | 25 MB | R8 ile küçültülmüş release APK |
| `SHA256SUMS.txt` | | Özetler |

**MSI'ın yaptıkları** (`installer/Package.wxs`, WiX 6.0.2 SDK):
- Uygulamayı `C:\Program Files\CommandCenter` klasörüne kurar ve Başlat menüsüne kısayol ekler.
- Windows Güvenlik Duvarı'na **yalnızca Özel ağ profili** için kural ekler.
- `CommandCenterSensors` servisini LocalSystem olarak kurar ve başlatır (`INSTALLSENSORS=0` ile atlanabilir).
- Windows açılışında uygulamayı tepside başlatır (`AUTOSTART=0` ile kapatılabilir).
- Kurulum bitince uygulamayı açma seçeneği sunar.
- Kaldırma bunların hepsini geri alır. Yükseltmeler `MajorUpgrade` ile yapılır.

**Android imzası:** `android/keystore.properties` (git'e girmez) yoksa release APK debug anahtarıyla imzalanır ve **yalnızca deneme içindir**. Mağaza ya da kalıcı dağıtım için kendi anahtar deponuzu oluşturup bu dosyaya yazmanız gerekir (`storeFile`, `storePassword`, `keyAlias`, `keyPassword`; ya da `CC_STORE_*` ortam değişkenleri).

## Bilerek yapılmayanlar / kararlar

- **WiX 7.x kullanılmadı:** Lisans (EULA) kabulü gerektiriyor; bu karar size ait. 6.0.2 kabul gerektirmiyor.
- **MSI imzalanmadı:** Kod imzalama sertifikası yok. Bu yüzden SmartScreen "bilinmeyen yayımcı" uyarısı gösterecek. Sertifika alındığında `signtool` adımı betiğe eklenebilir.
- **MSI ve APK cihaza kurulmadı:** Kurulum sisteminizi değiştirir; MSI yalnızca derlendi ve içeriği WiX doğrulamasından (ICE) geçti. ICE03 bastırıldı: bazı üçüncü taraf DLL'lerin sürüm bilgisindeki dil kodu geçersiz, kurulumu etkilemiyor.
- **Ekran önizleme yalnızca JPEG:** WebP sunucuda kodlanmıyor. Belgedeki `format: webp` isteği JPEG'e düşer.
- **Kurulum boyutu:** Uygulama self-contained (.NET ve Windows App SDK içinde) olduğu için klasör 253 MB, MSI 84 MB. Framework-dependent seçenek, ayrıca .NET kurulumu gerektirdiği için tercih edilmedi.

## Doğrulanmayanlar

- MSI'ın gerçek bir makinede kurulup kaldırılması, servis kaydı ve Güvenlik Duvarı kuralı.
- Gerçek bir telefonda kamerayla QR tarama, Wi-Fi/mDNS yolu, arka plan uyarı servisi ve galeriden paylaşım.
- PC'de tepsi ikonunun turuncuya dönmesi ve bildirim. Kod derleniyor ve olaylar testte tetikleniyor, ama ekranda elle bakılmadı.
