# CommandCenter Bridge

Android telefon/tabletten Windows PC'ye Wi-Fi veya USB kablo üzerinden bağlanıp uygulama başlatma, telemetri izleme ve dosya aktarımı yapan iki parçalı sistem.

## Sürüm 1.5.9

- **Zelora Tune düğmeleri adını hep gösterir:** Zelora kapalıyken ya da izin yokken küçük düğmelerin üçü de aynı görünüyordu. Artık her biri kendi simgesini ve adını, altında da kısa nedeni gösterir; dokununca ne yapılacağı yazar.

Telefondan yönetmek için Zelora Tune 2.0.0.8 ya da sonrası gerekir: 2.0.0.7 yalnızca ilk isteği yanıtlıyor.

## Sürüm 1.5.8

- **Zelora Tune telefondan yönetilir:** Yeni "Zelora Tune" widget'ında üç büyük düğme var: Oyun modu, Çalışma modu ve Hızlandır. Açık olan mod renkli görünür; yeniden dokununca kapanır.
- **Zelora Tune düğmesi:** Bu üç işlevden yalnızca biri için küçük widget.
- **Ana ekrandan tek dokunuş:** Telefonun ana ekranına eklenen "PC oyun modu" widget'ı, uygulamayı açmadan oyun modunu açar ya da kapatır.
- **Üç yeni simge:** Oyun modu, Çalışma modu ve Hızlandır. Telefon sayfalarına da verilebilir; seçilebilen simge sayısı 94 oldu.
- **İki izin gerekir, ikisi de varsayılan olarak kapalı:** PC'de CommandCenter → Cihazlar → İzinler'den "Zelora Tune" ve Zelora Tune → Ayarlar'dan "CommandCenter'dan kontrole izin ver".

Zelora Tune 2.0.0.7 ya da sonrası gerekir ve PC'de açık olmalıdır. Hem PC hem telefon uygulaması 1.5.8 olmalıdır.

## Sürüm 1.5.7

- **Güncelleme indirilirken pencere kilitlenmez:** İndirme arka planda yürür, ekran yalnızca yüzde değişince yenilenir.
- **Discord izni bir kez sorulur:** Discord kaydı tam bağlantı kurulurken değiştirilirse izin penceresi ikinci kez açılabiliyordu.

## Sürüm 1.5.6

- **Discord widget'ları menülü:** Sunucu adları ☰ simgeli başlıklar oldu; dokununca altında metin ve ses kanalları açılır. Ses kanalına dokununca katılırsınız, metin kanalına dokununca son iletileri açılır. Bulunduğunuz kanal belirgin görünür. Kanaldakiler ve Bildirimler de aynı biçimde açılıp kapanır. Discord hızlı bakış'ta kanal ☰ menüsünden seçilir.
- **Sayfa simgeleri çoğaldı:** Telefon ekranı bölümünde bir sayfaya setteki 91 simgenin hepsi verilebilir (önceden 12).
- **AI kotalarının sırası:** PC'de Ayarlar → Hizmetler'de Claude, Codex ve Antigravity oklarla yukarı ya da aşağı taşınır. Telefondaki AI kotaları widget'ı da aynı sırayı kullanır.
- **Yeni logo her yerde:** Telefonun karşılama ekranında ve Windows kilit ekranındaki giriş kutucuğunda eski logo kalmıştı.
- **Eşleştirme bağlantısı kaybolmuyor:** Güncellendikten sonra hiç eşleşmemiş uygulamada dışarıdan açılan ilk eşleştirme bağlantısı yok sayılıyordu.

## Sürüm 1.5.5

- **Ekran yansıtma (PC, sol menü):** Android telefonun canlı ekranı PC'de ayrı bir pencerede açılır; telefonla birlikte döner, boyutlandırılır, F11 ile tam ekran olur. PC'ye eşleşmiş telefonun ekranı uygulamanın kendi bağlantısından (Wi-Fi, USB, VPN) gelir; ikinci bir eşleştirme gerekmez, telefon her seferinde izin sorar (telefon uygulamasının da güncel olması gerekir). USB hata ayıklaması açık telefon kabloyla takılırsa PC'nin fare ve klavyesiyle de yönetilir (Türkçe harfler dahil), sesi PC'den çalar (Android 11+), kopyalanan metin iki yönde taşınır; üçü de sayfadan ayrı ayrı kapatılabilir. (scrcpy sunucusu, Apache-2.0; bkz. [tasarım notu](docs/ekran-yansitma/tasarim.md) ve THIRD-PARTY-NOTICES.md.)
- **Dokuz yeni widget:** Metrik kutucuğu, En çok kaynak kullananlar, İşlemler, Bluetooth, Discord, Discord'da bulunduğunuz kanal, Discord hızlı bakış, Discord bildirim şeridi ve AI kotaları (Claude, Codex, Antigravity). (Discord ve kota okuma PhoneBox'tan uyarlandı, MIT; bkz. THIRD-PARTY-NOTICES.md.)
- **Yeni simgeler:** Yeni widget'ların, AI uygulamalarının ve Hizmetler kategorisinin kendi simgeleri var.
- **İki yeni izin, ikisi de varsayılan olarak kapalı:** "İşlem sonlandırma ve Bluetooth" ile "Discord". PC'de Cihazlar → İzinler'den verilir.
- **Ayarlar → Hizmetler (PC):** Discord bağlantısı, Claude Code oturumu ve kotaların durumu. Discord için kendi Discord uygulama kaydınız gerekir; adımlar aynı sayfadadır.
- **Hava durumu ayrıntıları:** Telefonda hava durumu widget'ına dokununca alttan ayrıntılı bir pencere açılır ve hava o anda yenilenir: hissedilen sıcaklık, rüzgâr yönü ve hamlesi, nem ve çiy noktası, yağış, UV, görüş, bulut, basınç, 24 saatlik ve 7 günlük tahmin, gün doğumu ve batımı.

Yeni widget'lar ve kablosuz ekran yansıtma için hem PC hem telefon uygulaması 1.5.5 olmalıdır.

## Sürüm 1.5.2

- **Yeni simge seti:** PC ve telefon uygulamasındaki bütün simgeler, exe ve apk simgesi, ana ekran widget'ları ve tepsi simgesi yeni setten gelir. Simgeler yeniden çizilmedi; setin resimleri kullanılıyor. Açık temada renkleri okunaklı kalsın diye biraz koyulaşır; renk temasıyla değişmez.
- **Hava durumu widget'ı:** Dört görünümü var: Sade, Ayrıntılı, Saatlik ve Günlük. Şehir PC'de, widget'ın ayarlarında aranıp seçilir. Veriyi telefon internetten kendisi alır; PC kapalıyken de çalışır, internet yokken son bilinen havayı gösterir. (Veri: Open-Meteo.com, CC BY 4.0.)
- **Widget listesinde kategori simgeleri** (PC, Telefon ekranı): Donanım, Saat ve hava, Medya ve ses, Kontrol, Ekran, Pano ve dosya.
- **Kapat ile Güç'ün simgesi ayrıldı;** oynat ve duraklat, simgenin kendi halkasıyla daha büyük bir düğme oldu.
- **Touchpad'de düğme yok:** Sol tık ve sağ tık düğmeleri kalktı, pad widget'ın bütün alanını kaplıyor; yatayda belirgin biçimde büyüdü. Dokunma sol tık, iki parmakla dokunma sağ tık, basılı tutup sürükleme taşıma, iki parmakla sürükleme kaydırmadır.
- **Büyütme düğmesi** pad'in sağ üst köşesinde ve artık küçük touchpad'lerde de var.
- **Ekran okuyucu:** Sol ve sağ tık, touchpad'in eylemleri olarak sunulur.
- **USB:** Arka planda biriken `adb track-devices` süreçleri düzeldi; uygulama kapanınca ya da çökünce izleyici de kapanır.

## Sürüm 1.5.1

Telefonun sayfaları artık PC'den diziliyor.

- **Telefon ekranı (PC, sol menü):** Widget'lar listeden tıklanarak ya da sürüklenerek eklenir, telefon önizlemesinde taşınır ve kenarından boyutlandırılır. Dikey ve yatay ayrı dizilir. Sayfa eklenir, adlandırılır, sıralanır ve silinir; her değişiklik geri alınabilir ve bağlı telefonda hemen görünür. Klavyeyle de kullanılır (oklar, Shift+ok, Delete, Ctrl+Z).
- **Görünümler:** Birden çok görünümü olan widget listede açılır; görünümler gruplu ve küçük resimlidir. İlk örnek saat: Dijital (Sade, Saniyeli, Üst üste, Kartlı) ve Analog (Klasik, Yalın, Rakamlı, Halka). Görünüm sonradan sağdaki ayarlardan da değişir.
- **Touchpad widget'ı:** Fareyi telefondan yönetir; imleç bütün ekranlarda ve ekranlar arasında gider. Varsayılan olarak kapalıdır: PC'de Cihazlar → İzinler'den telefona izin verilir. Yönetici olarak çalışan bir pencere, Windows gereği telefondan gelen tıklamayı almaz; telefon bunu yazar. (PhoneBox'tan uyarlandı, MIT; bkz. THIRD-PARTY-NOTICES.md.)
- **"Tümü" ekranı:** PC seçimi, bütün sayfaların önizlemesi ve ayarlar tek yerdedir.
- **Sekmeler yalnızca simge:** Bütün sayfalar çubukta durur. Sığmayanlara çubuk (yatayda soldaki şerit) kaydırılarak ulaşılır; sayfalar yana kaydırarak da değişir. Simgeye basılı tutunca sayfanın adı görünür.
- **Ses adımı 2:** Ekrandaki − / + düğmeleri ve telefonun ses tuşları PC sesini 5 yerine 2'şer değiştirir.

Yeni dizilim ve touchpad için hem PC hem telefon uygulaması 1.5.1 olmalıdır.

## Sürüm 1.5.0

Telefon uygulaması baştan düzenlendi: bütün sayfalar widget'lardan oluşuyor ve uygulama yatayda da rahat kullanılıyor.

- **Widget'lı sayfalar:** Panel, Kontrol, Ekran ve Gönder sayfaları kaydırmadan ekrana sığan bir ızgaradır. Dikey ve yatayın kendi yerleşimi vardır; döndürünce yazılan metin, canlı önizleme ve süren makro kaybolmaz.
- **Güç menüsü:** Her sayfanın üstündeki **Güç** düğmesi alttan kayarak açılan sekiz kartlı bir menü açar: PC'yi aç, kapat, giriş yap, oturumu kapat, kilidi aç, kilitle, uyku ve yeniden başlat. Kartların yeri hiç değişmez; o an kullanılamayan soluk görünür ve dokununca nedenini yazar.
- **Yatay kullanım:** Sekmeler yatayda yana geçer, göstergeler tek sırada görünür. Yazarken metin alanı klavyenin üstündeki bütün yeri kaplar.
- **Ekran önizleme** tam sayfa büyütülebilir; iki parmakla yakınlaştırılır, çift dokunarak sıfırlanır.
- **Makrolar** çalışırken adımını gösterir ("Adım 3/6"); bağlantı koparsa sonucun alınamadığını söyler.
- **Uygulamalar** basılı tutup sürükleyerek ya da oklarla sıralanır.
- **Düzeltmeler:** PC yanıt vermezse ekran donuk kalmaz, hata görünür ve denemeye devam edilir. Canlı pano izlerken uzun metnin yalnızca başı kopyalanmıyor. Ses ve kural kaydetme hataları artık görünüyor. Güncellemeden sonra uygulama eski eşleştirme kodunu, paylaşımı ya da widget isteğini kendiliğinden yinelemiyor.

## Sürüm 1.0.2

- Bildirim panelindeki PC oynatıcısını kapatmak artık PC'de çalan videoyu/müziği durdurmuyor; yalnızca oynatıcı gizlenir ve yeni parça başlayınca geri gelir.
- PC'de çalan bir şey yokken büyük medya kartı görünmez; bağlantı için yalnızca küçük, sessiz bir bildirim kalır.

## Sürüm 1.0.1

- Ana ekran widget'ları sıvı cam görünümünde (MagicOS Dinamik Sıvı Cam'a uygun): yuvarlak köşeler, duvar kâğıdını gösteren hafif koyu tonlu cam ve kenardan içe sönen ışık (üstte parlak, altta orta, yanlarda sönük). Arka plan `tools/widget-glass/glass9.py` ile üretilen 9-patch görseldir. Yazılar beyaz ve hafif gölgeli; önceki/sonraki düğmeleri yalnızca simgedir.

## Sürüm 1.0.0

Telefon uygulamasını açmadan PC'yi ana ekrandan yönetmek için:

- **Ana ekran widget'ları:**
  - *PC medya* (4×1): şu an çalan ve oynatıcı düğmeleri; panel denetimi açıkken canlı güncellenir.
  - *PC kısayolları* (4×1): PC'yi aç, Kilitle, Kilit aç, Giriş yap.
  - Ayrı 1×1'ler: *PC'yi aç*, *PC'yi kilitle*, *PC kilidini aç*, *PC'de giriş yap*.
  - *PC makrosu* (1×1, büyütülebilir): eklerken PC'deki makrolardan biri seçilir, rengi PC'deki makro rengidir; dokununca uygulama açılmadan çalışır. Uzun basıp makro değiştirilebilir.
  - Kilitle, medya ve makro arka planda çalışır; PC'yi aç, Kilit aç ve Giriş yap parmak izi için uygulamayı açıp işlemi başlatır.
- **Düzeltme:** Uygulama kapalıyken kutucuğa ya da widget'a dokunulduğunda, arka plan hizmetleri açıksa oluşan çökme giderildi.

## Faz durumu

| Faz | Kapsam | Durum |
|---|---|---|
| **1** | Mimari, protokol, Wi-Fi + QR eşleştirme, USB modeli, güvenlik, sözleşmeler | ✅ Tamamlandı |
| **2** | Windows uygulaması çekirdeği, telemetri, uygulama/makro motoru, dosya alımı | ✅ Tamamlandı — [özet](docs/faz2/README.md) |
| **3** | Android uygulaması (telefon + tablet), QR tarayıcı, ekranlar, aktarım kuyruğu | ✅ Tamamlandı — [özet](docs/faz3/README.md) |
| **4** | Pano/metin köprüsü, ekran önizleme, eşik uyarıları cilası, testler, paketleme | ✅ Tamamlandı — [özet](docs/faz4/README.md) |

> Kural: Kullanıcı açıkça **"devam"** demeden bir sonraki faza geçilmez.

> Arayüz kuralı: PC (WinUI 3) ve Android (Jetpack Compose) arayüzleri **`ui-ux-pro-max` skill'i** ile tasarlanır ve yazılır. Tasarım sistemi: [design-system/commandcenter/MASTER.md](design-system/commandcenter/MASTER.md).

Marka ve ikonlar: [assets/icons/preview.html](assets/icons/preview.html) (kaynak: `assets/icons/icons.json`, simge setleri: `design-system/commandcenter/brand/icon-set-*.webp`).

## Faz 1 belgeleri

1. [Mimari](docs/faz1/01-mimari.md) — bileşenler, teknoloji seçimleri, süreç modeli, tasarım kuralları
2. [Bağlantı ve eşleştirme](docs/faz1/02-baglanti-eslestirme.md) — Wi-Fi/mDNS, QR akışı, IP değişimi, USB (ADB reverse), VPN
3. [Güvenlik](docs/faz1/03-guvenlik.md) — tehdit modeli, anahtarlar, oturum açma, kapsamlar, dosya güvenliği
4. [Protokol](docs/faz1/04-protokol.md) — zarf, mesaj kataloğu, telemetri, dosya HTTP API, ikili kareler
5. [JSON şeması](contracts/protocol-v1.schema.json) — WS mesajları için doğrulanabilir sözleşme

## Faz 1 kontrol listesi

- [x] Teknoloji yığını: .NET 10 + WinUI 3 + Kestrel (PC), Kotlin + Compose Adaptive (Android)
- [x] PC süreç ayrımı: kullanıcı oturumunda Agent + yönetici yetkili salt-okunur SensorHost servisi
- [x] Tek port (47820), tek TLS uç noktası: WSS kontrol kanalı + HTTPS dosya kanalı
- [x] mDNS keşfi (`_ccbridge._tcp`) ve bağlantı önceliği: USB → LAN → mDNS → manuel/VPN
- [x] QR URI biçimi (`ccbridge://pair`), 120 sn tek kullanımlık token, PC'de fiziksel onay + 6 haneli doğrulama kodu
- [x] IP değişiminde yeniden eşleştirmesiz güncelleme (kimlik = `pc_id` + sertifika parmak izi)
- [x] USB: `adb reverse` otomasyonu, yedek olarak USB tethering; USB'de de aynı TLS + kimlik doğrulama
- [x] Kimlik: Android Keystore cihaz anahtarı + challenge/response, kanal bağlama, 15 dk oturum token'ı
- [x] Yetki kapsamları (9 adet), riskli olanlar (güç, ekran, pano) varsayılan kapalı
- [x] Keyfi komut yok: yalnızca PC'de tanımlı uygulama/makro kimlikleri
- [x] Telemetri abonelik + kare biçimi, PC tarafında histerezisli eşik kuralları
- [x] Devam ettirilebilir dosya yükleme API'si, hedef klasör ve adlandırma kuralları, Mark-of-the-Web
- [x] Faz 4 sözleşmeleri (pano, ekran önizleme ikili çerçeve) şimdiden sabitlendi
- [x] Açık/koyu tema renk rolleri (yeşil/mavi/turuncu/gri) ve "AI slop" yasakları

## Faz 2 öncesi açık noktalar

- **adb dağıtımı:** Platform Tools paketle gelmiyor; kullanıcının kurulu adb'si aranacak. Paketlenmesi istenirse lisans ayrıca incelenmeli.
- **Sensör sürücüsü:** LibreHardwareMonitor'ün PawnIO sürücüsü servis kurulumunda yönetici onayı ister; kurulmazsa sınırlı mod (CPU sıcaklığı yok).
- **Kod imzalama:** Servis + sürücü içeren bir kurulum için Authenticode sertifikası SmartScreen uyarılarını azaltır (Faz 4 paketlemede).

## Lisans

[Apache License 2.0](LICENSE). Üçüncü taraf bileşenlerin lisansları için [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) dosyasına bakın.
