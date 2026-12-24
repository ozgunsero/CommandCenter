# Android geçersiz kılmaları (MASTER.md'den önce gelir)

Kaynak: `ui-ux-pro-max` → `--stack jetpack-compose`, `--domain ux`, `references/pro-rules.md`.

## Platform
- Jetpack Compose + Material 3. **Dinamik renk (Material You) kapalı**: marka renkleri MASTER'daki tablodan `lightColorScheme` / `darkColorScheme` olarak gelir.
- Tema: sistem, açık, koyu (uygulama içi ayar). Koyu tema kontrastı ayrıca kontrol edilir; normal metin ≥ 4.5:1.
- Tipografi: Material 3 ölçeği. Sayılar `fontFeatureSettings = "tnum"` (sabit genişlik) ile gösterilir, metrik değerler `titleLarge`/`headlineSmall`.
- Simgeler: kullanıcının simge setinden kesilmiş resimler (`assets/icons/set`, liste `assets/icons/icons.json`, üretici `tools/CommandCenter.IconGen`). Yeniden çizilmez, vektöre çevrilmez; renkleri (camgöbeği, turuncu) renk temasıyla değişmez, açık temada koyulaşır. Çok ayrıntılı oldukları için widget başlığında 22 dp'den, gezinmede 28 dp'den küçük kullanılmaz. Setteki bir simge yoksa çizmek yerine kullanıcıdan istenir; emoji kullanılmaz. Genel UI glifleri (geri, kapat, ekle) için Material Symbols kullanılır.

## Yerleşim
- **Sayfalar widget'lardan oluşur** (`ui/widgets`). Izgara dikeyde 6×12, yatayda 12×6 hücredir; bir hücre telefonda iki yönde de yaklaşık 50×50 dp'dir. Sayfa kaydırılmaz, uzun listeler kendi widget'ının içinde kayar.
- Widget'lar arası boşluk 8 dp, iç boşluk 12 dp, köşe 12 dp, kenarlık 1 dp, gölge yok (`WidgetCard`). Widget boyuna göre sadeleşir: dar yerde önce açıklama, sonra ikincil bilgi düşer; birincil eylem ve değer hiçbir zaman düşmez.
- **Kabuk sabittir:** 48 dp tek satır üst bilgi (PC adı, bağlantı durumu, Güç) ve gezinme. Dikeyde altta çubuk, yatayda solda ray. Eni değil **boyu** kısa olan pencere (yatay telefon) da ray kullanır.
- **Gezinme yalnızca ikondur** (çubuk 56 dp, ray 64 dp): kazanılan yer widget'larındır. Bütün sayfalar çubukta durur ve çubuk parmakla kayar; sığmayan varsa son ikon yarım görünür ve kenar solar. Seçili sayfa kendiliğinden ortalanır, sayfa yana kaydırılınca da izler. Sayfa adı ikona basılı tutunca, "Tümü" ekranında ve ekran okuyucuda vardır.
- **"Tümü"** kaymaz, hep sondadır: PC seçimi, sayfa önizlemeleri ve ayarlar. O an görünmeyen sayfaların rozeti onda toplanır.
- **Widget'a bağlı olmayanlar:** güç, PC'yi açma, kilit açma, açılışta giriş, eşleştirme, PC listesi ve ayarlar. Bunlar düzen boşken ya da PC kapalıyken de ulaşılabilir kalır.
- **Görünümler:** Aynı bilgiyi başka biçimde gösteren her çizim, yeni widget değil `look` seçeneğidir; `contracts/widgets-v1.json`'da `group` ve `size` ile durur, PC listesinde küçük resmi `LookPreview.xaml`'e eklenir. Her görünüm en küçük boyda (2×2) da kesilmeden okunur.
- **Güç menüsü** alttan kayan penceredir: 2×4 kart (yatayda 4×2), çiftler yan yana (aç/kapat, giriş/oturumu kapat, kilidi aç/kilitle, uyku/yeniden başlat). Kartlar duruma göre yer değiştirmez ve kaybolmaz; kullanılamayan soluklaşır, dokununca nedeni yazar. Yalnızca o an en olası eylem dolu renktedir.
- Yazı yazılan widget odaklanınca sayfayı kaplar (`setExpanded`); yatayda klavye açıkken üst bilgi ve ray gizlenir.
- Döndürünce durum kaybolmaz: yazılan metin, seçim ve canlı yayın sürer.
- Edge-to-edge: sistem çubukları için `WindowInsets` uygulanır. İçerik çentik ve hareket alanının altında kalmaz.

## Etkileşim
- Dokunma hedefi ≥ 48dp ve hedefler arasında ≥ 8dp boşluk.
- Yıkıcı ya da geri alınamaz eylemler (kapat, yeniden başlat, oturumu kapat) onay ister; uzun basma tek başına tetikleyici olmaz.
- Her ağ eylemi geri bildirim verir: ilerleme göstergesi, hata için Snackbar ve yeniden dene.
- Bağlantı durumu her zaman görünür: üst çubukta renk, şekil ve metin (Bağlı · USB / Wi-Fi / VPN, Bağlanıyor, Çevrimdışı).
- Hareket 150–200 ms sürer ve yalnızca opaklık ile konum değişir. Sistemin "animasyonları kaldır" ayarına uyulur.

## Navigasyon
- Tipli rotalar (sealed/serializable); navigasyon olayları ViewModel'den gelir.
- Geri hareketi öngörülebilir: tarayıcı ve eşleştirme akışından geri, PC listesine döner.
- Derin bağlantı: `ccbridge://pair?...` ve `ccbridge://endpoint?...`. Telefonun kendi kamera uygulamasıyla taranan QR kod da bu uygulamayı açar.
