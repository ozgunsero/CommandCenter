# Faz 2 · Windows uygulaması çekirdeği

## Proje yapısı

| Proje | Hedef | İçerik |
|---|---|---|
| `src/CommandCenter.Core` | net10.0 | Protokol modelleri, kripto (pinning, imza, doğrulama kodu), eşleştirme, oturumlar, eşik motoru, aktarım yöneticisi, adres filtresi, makro çalıştırıcı |
| `src/CommandCenter.Sensors` | net10.0-windows | LibreHardwareMonitor okuyucu, RAM/disk/ağ ölçümleri, SensorHost pipe sözleşmesi |
| `src/CommandCenter.Agent.Host` | net10.0-windows | Kestrel (WSS + HTTPS), WebSocket oturumu, dosya uç noktaları, masaüstü eylemleri, uygulama kataloğu, mDNS, ADB köprüsü, `AgentRuntime` |
| `src/CommandCenter.Agent` | WinUI 3 (WinAppSDK 1.8), unpackaged | Panel + tepsi + bildirimler, `CommandCenter.exe` |
| `src/CommandCenter.SensorHost` | Windows Service | Yönetici yetkili, salt-okunur sensör yayını (`\\.\pipe\ccbridge-sensors`) |
| `tools/CommandCenter.IconGen` | araç | `assets/icons/icons.json` → SVG'ler, tema varyantları, `AppIcon.ico`, önizleme |
| `tests/CommandCenter.Tests` | xUnit | 40 test (birim + gerçek TLS istemcisiyle uçtan uca) |

## Çalıştırma

```powershell
dotnet build src/CommandCenter.Agent -p:Platform=x64
src\CommandCenter.Agent\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\CommandCenter.exe
```

```powershell
dotnet test tests/CommandCenter.Tests
```

- `--background` ile tepside başlar.
- `--snapshot <klasör>` ile tüm sayfaların açık ve koyu temadaki görüntülerini PNG olarak kaydedip çıkar. Bu mod geçici bir veri klasörü ve örnek verilerle, 47899 portunda çalışır; gerçek yapılandırmaya dokunmaz.
- Veriler: `%LocalAppData%\CommandCenter\` (`config.json`, `devices.json`, `tls.pfx` [DPAPI], `logs\audit-*.jsonl`, `partial\`).
- İkonları yeniden üretmek için:

```powershell
dotnet run --project tools/CommandCenter.IconGen -- .
```

## Kontrol listesi

- [x] TLS kimliği (ECDSA P-256, DPAPI ile saklı), SPKI parmak izi
- [x] WSS el sıkışması: `hello` → `pair.request` / `auth.response` → `session.ready`; el sıkışma zaman aşımı, boşta kalma zaman aşımı, kapanış kodları
- [x] QR eşleştirme: 120 sn tek kullanımlık token, imzalı istek, 6 haneli doğrulama kodu, PC'de onay diyaloğu ve kapsam seçimi, 5 hatalı denemede pencere kapanır
- [x] Kimlik doğrulama: kanal bağlamalı ECDSA imzası, saat farkı denetimi, IP başına hız sınırı, iptal edilen cihazın oturumu `4401` ile anında kapanır
- [x] Yetki kapsamları her istekte yeniden denetlenir (PC'de değiştirilen izin anında geçerli olur)
- [x] Telemetri: SensorHost servisi → süreç içi LibreHardwareMonitor → temel ölçümler zinciri; abonelik, aralık güncelleme, okunamayan değer `null`
- [x] Eşik motoru: süre şartı, histerezis, aktif uyarıların yeni bağlanan cihaza iletilmesi, Windows bildirimi
- [x] Uygulama kataloğu (sabitlenmiş uygulamalar + isteğe bağlı Başlat menüsü), simge uç noktası, argüman profilleri (telefon serbest argüman gönderemez)
- [x] Pencere listeleme/odaklama/küçültme/kapatma, medya tuşları, ses (Core Audio), güç (kilit, uyku, iptal edilebilir yeniden başlatma/kapatma)
- [x] Makro motoru ve düzenleyicisi; komut adımları varsayılan olarak kapalı
- [x] Dosya alımı: parçalı ve devam ettirilebilir yükleme, idempotent oluşturma, SHA-256 doğrulaması, dosya adı temizleme, kategori klasörleri, ad şablonu, çakışmada `_2`, Mark-of-the-Web
- [x] mDNS yayını (Windows DNS-SD), aday IP'lerden sanal bağdaştırıcıların elenmesi
- [x] USB: `adb track-devices` + otomatik `adb reverse`, durum ve yeniden deneme
- [x] WinUI 3 panel (ui-ux-pro-max tasarım sistemi): Genel bakış, Cihazlar, Uygulamalar ve makrolar, Dosya alımı, Eşik uyarıları, Ayarlar; açık/koyu tema, tepsi, tek örnek
- [x] Marka: kullanıcının paketinden yeniden çizilen 18 ikon, aynı stilde 15 yeni ikon, logo, `.ico`

## Faz 1 sözleşmesinden sapmalar

| Konu | Faz 1 | Uygulanan | Neden |
|---|---|---|---|
| TLS sürümü | Yalnızca 1.3 | 1.3 tercih edilir, 1.2 de açık | Windows 10 SChannel'da TLS 1.3 sunucu desteği yok. Güvenlik SPKI pinning ve imzalı el sıkışmaya dayandığı için 1.2 de yeterli. |
| Manuel kısa kod | QR'a alternatif 8 karakterlik kod | Faz 3'e ertelendi | Kod, sertifika parmak izini taşıyamaz; güvenli bir TOFU akışı Android tarafıyla birlikte tasarlanmalı. |
| Disk sıcaklığı | Bölüm başına | Tek fiziksel diskte tüm bölümlere yansıtılır, çok diskte `null` | Bölüm ile fiziksel disk eşlemesi Faz 4'e kaldı. |

## Doğrulanmayanlar

- Gerçek bir Android cihazla bağlantı kurulmadı (Android istemcisi Faz 3'te). Protokol, aynı akışı uygulayan bir test istemcisiyle uçtan uca test edildi.
- SensorHost servisi bu makinede kurulmadı, çünkü kurulum yönetici onayı istiyor. Bu yüzden CPU sıcaklığı uygulama içinden okunamadı; GPU ve diğer ölçümler çalışıyor.
- Panel snapshot moduyla görsel olarak kontrol edildi; tıklama, diyalog ve tepsi etkileşimleri elle denenmedi.
- Kurulum paketi, servis kaydı ve kod imzası Faz 4'te yapılacak.
