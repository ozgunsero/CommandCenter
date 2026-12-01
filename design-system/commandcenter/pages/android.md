# Android geçersiz kılmaları (MASTER.md'den önce gelir)

Kaynak: `ui-ux-pro-max` → `--stack jetpack-compose`, `--domain ux`, `references/pro-rules.md`.

## Platform
- Jetpack Compose + Material 3. **Dinamik renk (Material You) kapalı**: marka renkleri MASTER'daki tablodan `lightColorScheme` / `darkColorScheme` olarak gelir.
- Tema: sistem, açık, koyu (uygulama içi ayar). Koyu tema kontrastı ayrıca kontrol edilir; normal metin ≥ 4.5:1.
- Tipografi: Material 3 ölçeği. Sayılar `fontFeatureSettings = "tnum"` (sabit genişlik) ile gösterilir, metrik değerler `titleLarge`/`headlineSmall`.
- İkonlar: `assets/icons/icons.json` kaynağından üretilen `BrandIcons` (ImageVector). Mavi ana renk ve turuncu vurgu tema renklerinden gelir. Emoji ya da raster ikon kullanılmaz. Genel UI glifleri (geri, kapat, ekle) için Material Symbols kullanılır.

## Yerleşim
- Pencere boyut sınıfı: **compact** telefonda alt gezinme çubuğu (≤ 5 hedef). **medium** genişlikte gezinme rayı (rail). **expanded** tablette rail ve iki bölmeli liste-detay.
- Telemetri ızgarası: compact'ta 2, medium'da 3, expanded'da 4 sütun.
- Tek el kullanımı: birincil eylemler alt yarıda (FAB veya alt çubuk); ekran üstünde yalnızca başlık ve durum yer alır.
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
