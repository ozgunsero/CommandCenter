# Ekran yansıtma (telefon → PC) · tasarım notu

Telefonun canlı ekranını PC'de ayrı bir pencerede gösteren, **yalnızca PC'ye ait** modül. Widget/dizilim işinden bağımsızdır: Android uygulamasına,
`contracts/` klasörüne ve `src/CommandCenter.Core/Layout`'a dokunmaz; eşleştirme ya da telefonda CommandCenter kurulu olması gerekmez.

Kod: [`src/CommandCenter.PhoneMirror`](../../src/CommandCenter.PhoneMirror) (arayüzsüz) + `src/CommandCenter.Agent` içinde bir sayfa
(`Pages/MirrorPage`), bir pencere (`PhoneMirrorWindow`) ve açık pencereleri tutan `Services/PhoneMirrors`.

| Sayfa | Pencere |
|---|---|
| ![Ekran yansıtma sayfası](ekranlar/sayfa-canli.jpg) | ![Yatay yansıtma](ekranlar/pencere-yatay.jpg) |

## Neden scrcpy sunucusu

| | scrcpy sunucusu (adb) — **seçilen** | Kendi uygulamamızda MediaProjection |
|---|---|---|
| Telefonda onay | Bir kez "USB hata ayıklamaya izin ver" | Her oturumda yeniden |
| Telefonda uygulama | Gerekmez, iz bırakmaz | Gerekir |
| Kontrol (faz 2) | Var (sunucuda hazır) | Erişilebilirlik hizmeti ister |
| Eksi yanı | USB hata ayıklama açık olmalı | — |

Kullanılan sürüm: **5.2** (22.12.2026, depodaki son sürüm). Lisans: **Apache-2.0**. Android 5.0 ve üstü.

## Sunucunun paketlenmesi

- Sürüm ve SHA-256 tek yerde sabittir: `CommandCenter.PhoneMirror.csproj` (`ScrcpyVersion`, `ScrcpyServerSha256`).
- İlk derlemede resmî GitHub sürümünden `artifacts/thirdparty/` altına iner; özeti **her derlemede** doğrulanır, uymazsa derleme durur.
  Depoya ikili dosya girmez (PawnIO'daki düzen).
- `packaging/build-release.ps1` yayım klasöründeki kopyayı bir kez daha doğrular; MSI onu öbür dosyalarla birlikte alır.
- Uygulama, dosyayı telefona göndermeden hemen önce aynı özetle karşılaştırır; bozuk ya da değiştirilmiş dosya telefona gitmez.
- Lisans metni dosyanın yanında kurulur (`scrcpy/LICENSE.txt`); bildirim `THIRD-PARTY-NOTICES.md` içindedir.
- Protokol sürümden sürüme değişebilir, istemci ve sunucu **birebir aynı** sürüm olmalıdır. Sürüm yükseltilirken `ScrcpyStream.cs`
  yeni etiketin `doc/develop.md` dosyası ve `demuxer.c` ile karşılaştırılmalıdır.

## Bağlantı

```
adb push scrcpy-server  /data/local/tmp/commandcenter-mirror-<scid>.jar
adb forward tcp:0       localabstract:scrcpy_<scid>          → boş bir yerel port (127.0.0.1)
adb shell CLASSPATH=… app_process / com.genymobile.scrcpy.Server 5.2 scid=… tunnel_forward=true audio=false control=false …
```

1. Yönlendirilen porta bağlanılır; ilk bayt gelene kadar yeniden denenir (telefonda sunucu birkaç saniyede açılır).
2. 64 bayt cihaz adı, 4 bayt codec (`h264`), sonra 12 baytlık başlıklar: **oturum** (genişlik × yükseklik; her döndürmede yenisi gelir)
   ya da **kare** (PTS, yapılandırma/anahtar kare işaretleri, boyut).
3. Bağlanır bağlanmaz yönlendirme silinir. Durdurunca `adb shell` kapanır; sunucu kendi dosyasını telefondan siler.

**Var olan cihaz izleme yeniden kullanılır:** adb yolu ve cihaz listesi `AdbBridge`'den gelir (`adb track-devices`); ikinci bir izleyici açılmaz.
Bu yüzden Ayarlar → USB kapalıysa sayfa bunu söyler ve oraya götürür.

**Wi-Fi üzerinden adb:** Android 11+ "Kablosuz hata ayıklama" ile bir kez eşleştirilmiş telefon (`adb pair`) aynı listede kendiliğinden görünür
(`192.168.1.5:41235` ya da `adb-…._adb-tls-connect._tcp`); `AdbBridge` ek koda gerek kalmadan onu da izler ve yansıtma aynen çalışır.
Eksik olan yalnızca eşleştirmenin arayüzüdür: şimdilik komut satırından yapılır, uygulama içi eşleştirme sonraki fazların konusudur.

Görüntü ayarı bağlantı türünden seçilir: USB'de uzun kenar 1920 px / 8 Mb/s, Wi-Fi'da 1280 px / 4 Mb/s; en çok 60 kare/sn.

## Görüntünün çözülmesi (WinUI 3)

- H.264, Windows'un kendi **Media Foundation** çözücüsüyle çözülür; FFmpeg/SDL paketlenmez. Ekran kartı (D3D11) kullanılır,
  olmazsa aynı çözücü yazılımla çalışır. Düşük gecikme modu açıktır: her paket hemen bir kare verir, kare biriktirilmez.
- Kare, D3D11 video işlemcisiyle NV12 → BGRA çevrilip ölçeklenir ve `SwapChainPanel`'e basılır. `MediaPlayerElement` seçilmedi:
  tamponu gecikme ekler, telefon ekranı durağanken kare gelmediği için de "arabelleğe alınıyor"a düşer.
- Son kare saklanır; telefon ekranı durağanken pencere boyutlandırılınca görüntü yeniden çizilir.
- Win32 arayüzleri CsWin32 ile derleme sırasında üretilir; çalışma zamanına yeni DLL eklenmez.
- Windows'un **N** sürümlerinde "Medya Özellik Paketi" yoksa çözücü bulunmaz; uygulama bunu yazar.

## İzinler, gizlilik, güvenlik

- Telefonda yalnızca **USB hata ayıklama** ve bu PC'ye verilen onay gerekir. PC'de yönetici yetkisi gerekmez.
- Bu fazda **yalnızca görüntü** alınır: kontrol ve ses kanalları açılmaz (`control=false audio=false`), telefona giriş gönderilemez,
  telefonun hiçbir ayarı değiştirilmez.
- Görüntü PC'den çıkmaz, kaydedilmez. Yerel port yalnızca 127.0.0.1'dedir ve bağlantı kurulunca kapatılır.
- Bankacılık gibi korumalı ekranlar Android 12+ gereği **siyah** görünür. Telefonun ekranı kapalıyken görüntü de siyah kalır ya da hiç gelmez.
- Başlatma ve durdurma denetim günlüğüne yazılır (`mirror.start`, `mirror.stop`, `mirror.failed`).

| Durum | Kullanıcının gördüğü |
|---|---|
| adb yok | Uyarı + "ADB'yi indir ve kur" (var olan kurulum) |
| USB bağlantısı ayarlardan kapalı | Açıklama + "USB ayarlarını aç" |
| **USB hata ayıklama kapalı** ya da kablo yok | Telefon adb'de hiç görünmez; ikisi ayırt edilemez. "Telefon bulunamadı" ve üç adımlık açma yönergesi |
| Onay verilmemiş | Telefon listede "İzin bekleniyor"; telefonda ne yapılacağı yazar, onaylanınca satır kendiliğinden "Hazır" olur |
| Bağlantı koptu | Pencere kapanmaz: "Bağlantı koptu" + "Yeniden bağlan" |

## Denemeler

`CommandCenter.exe --snapshot <klasör> mirror`: sayfanın her durumunu örnek verilerle çizer, sonra açık bir Android **emülatöründe** gerçek yansıtmayı
dener (açılış, döndürme, boyutlandırma, F11/Esc, kopan bağlantı, uykudaki telefon, yeniden bağlanma, durdurma) ve sonucu `mirror.txt`'ye yazar.
Ekranı döndürdüğü için gerçek telefonlara dokunmaz. Kendi adb sunucusuyla çalıştırmak için `ANDROID_ADB_SERVER_PORT` ayarlanabilir.

Android 17 emülatöründe (23.12.2026): ilk kare 0,9–2 sn'de geldi, sürekli kaydırırken 34 kare/sn (emülatörün verdiği kadar), kare başına çözme ve çizme
ortanca 0,7 ms, gecikme birikmedi; renkler telefonun kendi ekran görüntüsünden 1–5/255 ayrıldı; durdurunca telefonda dosya ya da süreç kalmadı.
**Henüz denenmedi:** gerçek telefon, Wi-Fi üzerinden adb, %100 dışında ekran ölçeği.

## Fazlar

- **Faz 1 (bu iş):** yalnızca görüntü. Telefon seçme, başlatma, canlı ekran, döndürme, boyutlandırma, tam ekran, durdurma.
- **Faz 2 ("devam" denince):** fare ve klavyeyle kontrol, ses, pano. Aday ekler: ekranı açık tutma (scrcpy bunu yalnızca kontrol açıkken destekler),
  uygulama içinden kablosuz eşleştirme.
