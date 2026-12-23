# Ekran yansıtma (telefon → PC) · tasarım notu

Telefonun canlı ekranını PC'de ayrı bir pencerede gösterir. İki yolu vardır:

| | Uygulamanın bağlantısı — **ana yol** | Kablo (adb + scrcpy) |
|---|---|---|
| Hazırlık | Yok: PC'ye eşleşmiş telefon yeter | USB hata ayıklama ve bir kez onay |
| Bağlantı | Wi-Fi, USB ya da VPN; uygulama nasıl bağlıysa | USB |
| İzin | Her seferinde telefonda sorulur | Bir kez |
| Görüntü | Var | Var |
| Fare, klavye, ses, pano | Yok | Var |
| Telefonda uygulama | Güncel CommandCenter | Gerekmez |

Widget/dizilim işinden bağımsızdır: `src/CommandCenter.Core/Layout`'a dokunmaz. Ana yol için Android uygulamasına (`share/` paketi) ve
`contracts/`'a yalnızca ekleme yapıldı; eski uygulamalar çalışmayı sürdürür ve sayfada "Güncelleme gerekli" görünür.

Kod: [`src/CommandCenter.PhoneMirror`](../../src/CommandCenter.PhoneMirror) (arayüzsüz) + `src/CommandCenter.Agent` içinde bir sayfa
(`Pages/MirrorPage`), bir pencere (`PhoneMirrorWindow`) ve açık pencereleri tutan `Services/PhoneMirrors`.

| Sayfa | Pencere |
|---|---|
| ![Ekran yansıtma sayfası](ekranlar/sayfa-canli.jpg) | ![Yatay yansıtma](ekranlar/pencere-yatay.jpg) |

## Uygulamanın bağlantısından (faz 3)

![İzin sorusu, bekleme, canlı görüntü, telefondaki bildirim, telefondan durdurma](ekranlar/uygulama-akisi.jpg)

PC'nin ekranını telefonda gösteren modülün tersi. Protokol: [`docs/faz1/04-protokol.md` §8.1](../faz1/04-protokol.md).

1. PC `phone.screen.start` gönderir. Uygulama açıksa Android'in "ekran paylaşılsın mı?" sorusu hemen çıkar. Uygulama arka planda yalnızca
   "Arka planda uyarı al" açıkken bağlı kalır; o zaman soru bildirimle gelir (Android arka plandan pencere açtırmaz). Yoksa başlatmak için uygulama açılmalıdır. PC penceresi ne yapılacağını yazar.
2. İzin verilince telefon ekranı kendi H.264 kodlayıcısıyla (`MediaProjection` + `MediaCodec`) sıkıştırıp aynı WebSocket'ten yollar. PC, kabloluyla aynı
   çözücü ve pencereyi kullanır (`Services/AppScreen`).
3. Yavaş ağda görüntü geride kalmaz: en çok 8 kare ya da 512 KB yoldayken kodlayıcı bekler.
4. Paylaşırken telefonda "Durdur" düğmeli bir bildirim durur, ekran kendiliğinden kapanmaz ve bağlantı uygulama arka plandayken de açık kalır.

Android izni saklamaya izin vermez; her başlatmada sorulur. Android 15 ve üstünde ekran kilitlenince paylaşım biter. Uzaktan dokunma ve yazma
erişilebilirlik hizmeti isterdi; bu yüzden kontrol kabloda kaldı. Bluetooth'un hızı canlı görüntüye yetmez.

Görüntü ayarı: USB'de 1920 px / 8 Mb/s, Wi-Fi'da 1280 px / 4 Mb/s, VPN'de 1024 px / 2 Mb/s.

## Kablolu yolda neden scrcpy sunucusu

| | scrcpy sunucusu (adb) — **kabloda seçilen** | Kendi uygulamamızda MediaProjection |
|---|---|---|
| Telefonda onay | Bir kez "USB hata ayıklamaya izin ver" | Her oturumda yeniden |
| Telefonda uygulama | Gerekmez, iz bırakmaz | Gerekir |
| Kontrol | Var (sunucuda hazır) | Erişilebilirlik hizmeti ister |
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

## Kablolu bağlantı

```
adb push scrcpy-server  /data/local/tmp/commandcenter-mirror-<scid>.jar
adb forward tcp:0       localabstract:scrcpy_<scid>          → boş bir yerel port (127.0.0.1)
adb shell CLASSPATH=… app_process / com.genymobile.scrcpy.Server 5.2 scid=… tunnel_forward=true audio=… control=… …
```

1. Yönlendirilen porta bağlanılır; ilk bayt gelene kadar yeniden denenir (telefonda sunucu birkaç saniyede açılır). Aynı porta sırayla
   **görüntü, ses, kontrol** soketleri açılır (ayarlarda kapalı olanlar hiç istenmez); hepsi bağlanmadan telefon görüntüye başlamaz.
2. 64 bayt cihaz adı, 4 bayt codec (`h264`), sonra 12 baytlık başlıklar: **oturum** (genişlik × yükseklik; her döndürmede yenisi gelir)
   ya da **kare** (PTS, yapılandırma/anahtar kare işaretleri, boyut).
3. Görüntü başlığı gelince yönlendirme silinir (daha önce silinirse son soket yitebilir). Durdurunca `adb shell` kapanır; sunucu kendi dosyasını telefondan siler.

**Var olan cihaz izleme yeniden kullanılır:** adb yolu ve cihaz listesi `AdbBridge`'den gelir (`adb track-devices`); ikinci bir izleyici açılmaz.
Bu yüzden Ayarlar → USB kapalıysa sayfa bunu söyler ve oraya götürür.

**Wi-Fi üzerinden adb** için ayrı bir eşleştirme arayüzü denendi ve bırakıldı: zaten bağlı olan telefonu ikinci kez eşleştirtiyordu.
Komut satırından (`adb pair`) eşleştirilmiş telefon listede yine görünür ve çalışır.

Görüntü ayarı bağlantı türünden seçilir: USB'de uzun kenar 1920 px / 8 Mb/s, Wi-Fi'da 1280 px / 4 Mb/s; en çok 60 kare/sn.

## Görüntünün çözülmesi (WinUI 3)

- H.264, Windows'un kendi **Media Foundation** çözücüsüyle çözülür; FFmpeg/SDL paketlenmez. Ekran kartı (D3D11) kullanılır,
  olmazsa aynı çözücü yazılımla çalışır. Düşük gecikme modu açıktır: her paket hemen bir kare verir, kare biriktirilmez.
- Kare, D3D11 video işlemcisiyle NV12 → BGRA çevrilip ölçeklenir ve `SwapChainPanel`'e basılır. `MediaPlayerElement` seçilmedi:
  tamponu gecikme ekler, telefon ekranı durağanken kare gelmediği için de "arabelleğe alınıyor"a düşer.
- Son kare saklanır; telefon ekranı durağanken pencere boyutlandırılınca görüntü yeniden çizilir.
- Win32 arayüzleri CsWin32 ile derleme sırasında üretilir; çalışma zamanına yeni DLL eklenmez.
- Windows'un **N** sürümlerinde "Medya Özellik Paketi" yoksa çözücü bulunmaz; uygulama bunu yazar.

## Telefonu yönetme (faz 2)

| Klavye ve pano | "Diğer" menüsü |
|---|---|
| ![Telefonda Türkçe yazı ve kopyalama bildirimi](ekranlar/pencere-klavye-pano.jpg) | ![Diğer menüsü](ekranlar/pencere-diger-menusu.jpg) |

**Fare.** Sol düğme parmaktır; Ctrl ile sürüklemek ortaya göre simetrik ikinci bir parmak ekler (yakınlaştırma). Sağ düğme geri gider ve kapalı ekranı
açar, orta düğme ana ekrana döner, tekerlek kaydırır. Dokunmatik ekranlı PC'de her parmak ayrı iletilir. Düğme pencere dışında bırakılsa, pencere
odağı yitirse ya da bağlantı kopsa da telefonda basılı parmak ya da tuş kalmaz. Yetişmeyen bağlantıda ara hareketler atlanır, basma ve bırakma atlanmaz.

**Klavye: sanal USB klavye (UHID).** İki yol denendi:

| | Metin gönderme | Sanal klavye — **seçilen** |
|---|---|---|
| ç ö ü | Çalışıyor | Çalışıyor |
| ğ ş ı İ € | **Yazılamıyor** (Android tuş karşılığı bulamıyor) | Çalışıyor |
| Kısayollar, oklar, oyun | Kısmen | Gerçek klavye gibi |
| Düzen | — | Telefonun seçtiği düzen |

PC tuşların **yerini** gönderir, hangi harf olacağına telefon karar verir. Dili Türkçe olan telefon Android 14 ve üstünde Türkçe Q'yu kendisi seçer;
seçmezse penceredeki "Diğer → Telefonda klavye düzenini seç" telefonun kendi ayarını açar ve seçim, klavyenin adı sabit olduğu için hatırlanır.
Panoyla yazmak da denendi: her harf telefonun panosunu değiştirdiği ve PC'ye geri yankılandığı için bırakıldı. Telefon sanal klavyeye izin vermiyorsa
(`/dev/uhid` yazılamıyor; önceden sorulur, çünkü denemek sunucuyu kapatır) pencere bunu söyler ve fare çalışmayı sürdürür.

PC'de kalan tuşlar: F11 (tam ekran), F6 (pencerenin düğmelerine geç; klavye odağı telefonda hapsolmasın), tam ekranda Esc, sol Alt'lı birleşimler
(Alt+F4; Alt+↑/↓ telefonun sesi), Windows tuşu, Print Screen ve medya tuşları. Caps Lock ve Num Lock PC'dekiyle eşitlenir. AltGr, Windows'ta
"Ctrl+Alt" görünür; telefona yalnızca AltGr gider.

**Ekran.** Kontrol açıkken telefonun ekranı yansıtma boyunca açık kalır (`keep_active`; telefonun ayarı değişmez). "Telefonun kendi ekranını kapat"
yalnızca paneli karartır, yansıtma sürer; durdurunca geri açılır.

## Ses (faz 2)

- Sıkıştırılmamış ses istenir (`audio_codec=raw`, 48 kHz stereo, 192 kB/s): USB'de ve Wi-Fi'da önemsiz bir yük, buna karşılık çözücü ve gecikme yok.
- NAudio/WASAPI ile Windows'un varsayılan aygıtından çalar; kulaklık takılınca kendiliğinden ona geçer. 60 ms (Wi-Fi'da 120 ms) biriktirilir, üç
  katını aşarsa eskisi atılır: gecikme büyümez.
- Ses alınırken **telefonun hoparlörü susar**; bildirim ve alarmlar da PC'den gelir. Bu yüzden ayarı ve pencerede ayrı bir ses düğmesi vardır.
- Android yansıtmaya giden sesin düzeyini ayrı tutar: yansıtırken Alt+↑/↓ ile değişen ses, telefonun hoparlör ayarını değiştirmez.
- Android 11+ gerekir (11'de telefonun kilidi açık olmalı). Ses alınamazsa görüntü sürer, pencere nedenini yazar.

## Pano (faz 2)

- **Telefon → PC:** telefonda kopyalanan metin PC panosuna yazılır ve pencere bunu söyler.
- **PC → telefon:** yalnızca pencerede **Ctrl+V**'ye basınca. PC'de kopyalanan parolalar vb. kendiliğinden telefona gitmez.
- Yalnızca metin, en çok 256 KB. Telefon yapıştırılan metni geri yankılar; bu, PC panosuna yeniden yazılmaz.

## Ayarlar

Üçü de `config.json` → `mirror` altındadır ve varsayılan olarak açıktır: `control`, `sound`, `clipboard`. Sayfadaki anahtarlar açık pencereleri yeni
ayarla kendiliğinden yeniden bağlar. Üçü de kapalıyken faz 1'deki gibi yalnızca görüntü istenir.

## İzinler, gizlilik, güvenlik

- Telefonda yalnızca **USB hata ayıklama** ve bu PC'ye verilen onay gerekir. PC'de yönetici yetkisi gerekmez.
- Telefona yalnızca ayarlarda açık olan istenir; "Fare ve klavyeyle yönet" kapalıyken telefona dokunma ve tuş gönderilmez. Telefonun hiçbir ayarı değiştirilmez.
- Telefondaki CommandCenter uygulamasının izinleri burada geçerli değildir: yetki, telefonun bu PC'ye verdiği USB hata ayıklama onayıdır.
- Görüntü ve ses PC'den çıkmaz, kaydedilmez. Yazılan tuşlar ve pano içeriği günlüğe yazılmaz. Yerel port yalnızca 127.0.0.1'dedir ve bağlantı kurulunca kapatılır.
- Bankacılık gibi korumalı ekranlar Android 12+ gereği **siyah** görünür. Telefonun ekranı kapalıyken görüntü de siyah kalır ya da hiç gelmez.
- Başlatma ve durdurma denetim günlüğüne yazılır (`mirror.start`, `mirror.stop`, `mirror.failed`).

| Durum | Kullanıcının gördüğü |
|---|---|
| adb yok | Uyarı + "ADB'yi indir ve kur" (var olan kurulum) |
| USB bağlantısı ayarlardan kapalı | Açıklama + "USB ayarlarını aç" |
| **USB hata ayıklama kapalı** ya da kablo yok | Telefon adb'de hiç görünmez; ikisi ayırt edilemez. "Kabloyla bağlı telefon yok" ve açılır üç adımlık yönerge |
| Onay verilmemiş | Telefon listede "İzin bekleniyor"; telefonda ne yapılacağı yazar, onaylanınca satır kendiliğinden "Hazır" olur |
| Bağlantı koptu | Pencere kapanmaz: "Bağlantı koptu" + "Yeniden bağlan" |

## Denemeler

Birim testleri (telefon gerekmez): `tests/CommandCenter.Tests/PhoneMirrorTests.cs` ve `PhoneMirrorControlTests.cs` — akış okuma, kontrol iletilerinin
baytları, tuş eşlemesi, AltGr ve kilitler, ses ara belleği, üç soketli oturum.

`CommandCenter.exe --snapshot <klasör> mirror`: sayfanın her durumunu örnek verilerle çizer, sonra açık bir Android **emülatöründe** gerçek yansıtmayı
dener (açılış, Türkçe yazma, iki yönde pano, dokunma ve kaydırma, telefon düğmeleri, ses, ayar değişimi, döndürme, boyutlandırma, F11/Esc, kopan bağlantı,
uykudaki telefon, yeniden bağlanma, durdurma) ve sonucu `mirror.txt`'ye yazar. PC'nin gerçek panosuna dokunmaz. Emülatörün dili Türkçe olmalı; ses için
`/sdcard/Music/quiet.wav` aranır. `… mirror-input` aynı pencereyi **gerçek fare ve klavye olaylarıyla** dener: PC 30 saniye boş kalmadan başlamaz,
kullanıcı fareyi oynatırsa bırakır, sonucu `girdi.txt`'ye yazar. Ekranı döndürdüğü için gerçek telefonlara dokunmaz. Kendi adb sunucusuyla çalıştırmak için `ANDROID_ADB_SERVER_PORT` ayarlanabilir.

Android 17 emülatöründe (23.12.2026): ilk kare 0,9–2 sn'de geldi, sürekli kaydırırken 34 kare/sn (emülatörün verdiği kadar), kare başına çözme ve çizme
ortanca 0,7 ms, gecikme birikmedi; renkler telefonun kendi ekran görüntüsünden 1–5/255 ayrıldı; durdurunca telefonda dosya ya da süreç kalmadı.
Faz 2, aynı emülatörde ve gerçek fare/klavye olaylarıyla: `ağüşiıöç@` doğru yazıldı, Ctrl+C ve Ctrl+V iki yönde `ğ ı İ € 👍` ile çalıştı, sürükleme, tekerlek,
tıklama, sağ tık, F11 ve Esc çalıştı; ses geldi, kısıldı, açıldı ve susturuldu; durdurunca telefonda klavye, dosya ya da süreç kalmadı.

`… mirror-app`: aynı emülatörde uygulamayı eşleştirip ana yolu dener, sonucu `mirror-app.txt`'ye yazar; pencereleri odağı almadan arkada açar. APK önceden kurulu olmalı.
24.12.2026: reddetme, izin verme, döndürme, 13 saniye durağan ekran (uygulama arka planda), bildirimden "Durdur", bildirimle gelen istek, ağın kesilmesi
(PC en geç 10 saniyede anlıyor), yeniden bağlanma ve pencereyi kapatma çalıştı; hem yerel hem Wi-Fi adresinden denendi. Kare hızı ve gecikme ölçülmedi.

**Henüz denenmedi:** gerçek telefon, ekran kilidi olan telefonda kilitlenme, VPN, Android 17 dışındaki sürümler, dokunmatik ekranlı PC, %100 dışında ekran ölçeği.

## Fazlar

- **Faz 1 (tamam):** yalnızca görüntü. Telefon seçme, başlatma, canlı ekran, döndürme, boyutlandırma, tam ekran, durdurma.
- **Faz 2 (tamam):** fare ve klavyeyle kontrol, ses, pano, ekranı açık tutma.
- **Faz 3 (tamam):** telefonun ekranı, eşleşmiş uygulamanın kendi bağlantısından; yalnızca görüntü.
