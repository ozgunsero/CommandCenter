using System.Net;
using System.Text.RegularExpressions;
using CommandCenter.Core.Protocol;
using CommandCenter.PhoneMirror;
using Microsoft.UI.Xaml;

namespace CommandCenter.Agent.Services;

// Telefon ekranını uygulamanın kendi bağlantısından gösterme denemesi (açık, Türkçe bir emülatör; APK önceden kurulu olmalı).
public static partial class SnapshotMode
{
    private const string AppPackage = "com.seroteknoloji.commandcenter";

    /// <summary>Eşleştirme, izin verme ve reddetme, döndürme, durağan ekran, telefondan durdurma, arka plandan bildirim, kilit, kopan ağ.</summary>
    public static async Task CaptureAppMirrorAsync(MainWindow window, string outDir)
    {
        var root = (FrameworkElement)window.Content;
        var began = Environment.TickCount64;
        var log = new List<string>();
        void Note(string line) { log.Add($"{(Environment.TickCount64 - began) / 1000,4} sn  {line}"); File.WriteAllLines(Path.Combine(outDir, "mirror-app.txt"), log); }
        static async Task<bool> Until(Func<bool> done, int seconds)
        {
            for (var i = 0; i < seconds * 20 && !done(); i++) await Task.Delay(50);
            return done();
        }

        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1240, 900));
        string? serial = null;
        if (!await Until(() => (serial = App.Runtime.Adb?.Devices.FirstOrDefault(d => d.State == "device" && Phones.Link(d.Serial) == PhoneLink.Emulator)?.Serial) is not null, 20))
        {
            Note($"emülatör yok; denenmedi {App.Runtime.StartError}");
            return;
        }
        var adb = new MirrorAdb(App.Runtime.Adb!.AdbPath!);
        Task<(int Code, string Output)> Shell(string command) => adb.RunAsync(serial!, new[] { "shell", command }, CancellationToken.None);
        // Ekrandaki yazıya dokunur; ekranda yoksa bir süre bekler.
        async Task<bool> Touch(string pattern, int tries = 4)
        {
            var ui = "";
            for (var i = 0; i < tries; i++)
            {
                ui = await UiAsync(Shell);
                foreach (Match node in Regex.Matches(ui, "<node [^>]*>"))
                {
                    var text = Regex.Match(node.Value, " text=\"([^\"]*)\"").Groups[1].Value + "|" + Regex.Match(node.Value, "content-desc=\"([^\"]*)\"").Groups[1].Value;
                    if (!Regex.IsMatch(WebUtility.HtmlDecode(text), pattern, RegexOptions.IgnoreCase)) continue;
                    var b = Regex.Match(node.Value, @"bounds=""\[(\d+),(\d+)\]\[(\d+),(\d+)\]""");
                    int At(int g) => int.Parse(b.Groups[g].Value);
                    await Shell($"input tap {(At(1) + At(3)) / 2} {(At(2) + At(4)) / 2}");
                    return true;
                }
                await Task.Delay(500);
            }
            Note($"telefonda '{pattern}' yok: {string.Join('|', Regex.Matches(ui, " text=\"([^\"]+)\"").Select(m => m.Groups[1].Value))}");
            return false;
        }
        const string Allow = "^(Ekranı paylaş|Paylaş|Şimdi başlat|Başlat|Share screen)";

        await Shell($"input keyevent KEYCODE_WAKEUP; wm dismiss-keyguard; pm clear {AppPackage}; pm grant {AppPackage} android.permission.POST_NOTIFICATIONS; settings put system accelerometer_rotation 0; settings put system user_rotation 0");
        var rt = App.Runtime;
        rt.Pairing.ApprovalRequested += p => rt.Pairing.Approve(p.Id, Scopes.Defaults);
        var before = rt.Devices.All.Select(d => d.DeviceId).ToHashSet();
        var ticket = rt.Pairing.Open(rt.Config.PcId, rt.Config.PcName, ["10.0.2.2"], rt.Config.Port, rt.CertFingerprint);
        // "Arka planda uyarı al" açık: uygulama yalnızca böyle arka planda da bağlı kalır, istek bildirimle gelir.
        await Shell($"run-as {AppPackage} sh -c 'mkdir -p files/datastore; printf \"\\012\\015\\012\\007monitor\\022\\002\\010\\001\" > files/datastore/settings.preferences_pb'; am force-stop {AppPackage}");
        await Shell($"am start -W -n $(cmd package resolve-activity --brief {AppPackage} | tail -1)");   // soğuk açılışta gelen bağlantı kaybolabiliyor
        await Task.Delay(4000);
        await Shell($"am start -a android.intent.action.VIEW -d '{ticket.Uri}' {AppPackage}");
        string? id = null;
        var paired = await Until(() => (id = rt.Devices.All.FirstOrDefault(d => !before.Contains(d.DeviceId))?.DeviceId) is not null && AppScreen.SessionOf(id)?.SharesScreen == true, 30);
        Note(paired ? $"eşleşti, bağlandı ({AppScreen.SessionOf(id!)!.Transport})" : $"EŞLEŞMEDİ: {await TextsAsync(Shell)}");
        if (!paired) return;

        window.Navigate("mirror");
        foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
        {
            Paint(root, theme);
            await Task.Delay(1200);
            await SaveAsync(root, Path.Combine(outDir, $"sayfa-hazir-{(theme == ElementTheme.Light ? "acik" : "koyu")}.png"));
        }

        var mirror = PhoneMirrors.Show(AppScreen.Key(id!));
        async Task Shot(string name)
        {
            await Task.Delay(500);
            Note($"{name}: {mirror.State} {mirror.Measure()}");
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(mirror);
            try { await File.WriteAllBytesAsync(Path.Combine(outDir, $"pencere-{name}.jpg"), App.Runtime.Screen.Capture($"w:{hwnd}", 3840, 90).Jpeg); }
            catch (ProtocolException ex) { Note($"{name}: pencere yakalanamadı: {ex.Message}"); }
        }
        async Task Phone(string name)
        {
            var png = await Shell("screencap -p | base64");
            await File.WriteAllBytesAsync(Path.Combine(outDir, $"telefon-{name}.png"), Convert.FromBase64String(png.Output.ReplaceLineEndings("")));
        }
        async Task Ended(string what, int seconds = 10)
        {
            Note($"{what}: {(await Until(() => mirror.State == MirrorState.Failed, seconds) ? "görüldü" : "GÖRÜLMEDİ")}");
            await Shot(what);
        }

        // Reddetme, sonra izin verme
        await Task.Delay(1500);
        await Shot("01-izin-bekliyor");
        await Phone("izin");
        await Touch("^[^|]*(İptal|Vazgeç|Cancel)");
        await Ended("02-reddedildi");
        mirror.Retry();
        var asked = Environment.TickCount64;
        await Touch(Allow);
        Note(await Until(() => mirror.HasPicture, 15) ? $"görüntü geldi: soru dahil {Environment.TickCount64 - asked} ms" : "GÖRÜNTÜ GELMEDİ");
        await Shell("am start -a android.settings.SETTINGS");
        await Task.Delay(1500);
        await Shot("03-canli");
        await SaveAsync(root, Path.Combine(outDir, "sayfa-canli.png"));
        mirror.SavePicture(Path.Combine(outDir, "goruntu-canli.png"));
        await Phone("canli");

        await Shell("settings put system user_rotation 1");
        Note(await Until(() => mirror.IsLandscape, 10) ? "yatay: döndü" : "yatay: DÖNMEDİ");
        await Task.Delay(1000);
        await Shot("04-yatay");
        await Shell("settings put system user_rotation 0");
        Note(await Until(() => !mirror.IsLandscape, 10) ? "dikey: döndü" : "dikey: DÖNMEDİ");
        // Uygulama arka planda ve ekran durağan: bağlantı ve görüntü sürmeli.
        await Task.Delay(13_000);
        Note($"13 sn durağan: {(mirror.State == MirrorState.Live ? "sürüyor" : "KOPTU")}");

        await Shell("cmd statusbar expand-notifications");
        await Task.Delay(1000);
        await Phone("bildirim");
        if (!await Touch("^Durdur", 1)) { await Touch(@"\|(Expand|Genişlet)$", 3); await Touch("^Durdur", 3); }
        await Ended("05-telefondan-durduruldu");
        await Shell("cmd statusbar collapse; input keyevent KEYCODE_HOME");

        // Arka plandan: uygulamanın bağlantısı kısa süre açık kalır, soru bildirimle gelir.
        await Shell($"am start -n $(cmd package resolve-activity --brief {AppPackage} | tail -1)");
        await Until(() => AppScreen.SessionOf(id!) is not null, 15);
        await Task.Delay(2000);
        await Shell("input keyevent KEYCODE_HOME");
        await Task.Delay(1000);
        Note($"arka planda bağlı: {AppScreen.SessionOf(id!) is not null}");
        mirror.Retry();
        await Task.Delay(1500);
        await Shot("06-bildirim-bekliyor");
        await Shell("cmd statusbar expand-notifications");
        await Task.Delay(1000);
        await Phone("istek-bildirimi");
        await Touch("görmek istiyor");
        await Touch(Allow);
        Note(await Until(() => mirror.HasPicture, 15) ? "arka plandan: görüntü geldi" : "arka plandan: GÖRÜNTÜ GELMEDİ");

        await Shell("input keyevent KEYCODE_SLEEP");
        await Task.Delay(3000);
        Note($"ekran kapalıyken: {mirror.State}");
        await Shell("input keyevent KEYCODE_WAKEUP; wm dismiss-keyguard");
        if (mirror.State != MirrorState.Live)
        {
            await Shell($"am start -n $(cmd package resolve-activity --brief {AppPackage} | tail -1)");
            await Until(() => AppScreen.SessionOf(id!) is not null, 15);
            mirror.Retry();
            await Touch(Allow);
            await Until(() => mirror.HasPicture, 15);
        }
        await Shell("cmd connectivity airplane-mode enable");
        await Ended("07-ag-kesildi", 16);
        await Shell("cmd connectivity airplane-mode disable");

        await Shell($"am start -n $(cmd package resolve-activity --brief {AppPackage} | tail -1)");
        Note(await Until(() => AppScreen.SessionOf(id!) is not null, 25) ? "yeniden bağlandı" : "YENİDEN BAĞLANMADI");
        mirror.Retry();
        await Touch(Allow);
        Note(await Until(() => mirror.HasPicture, 15) ? "son görüntü geldi" : "SON GÖRÜNTÜ GELMEDİ");
        mirror.Close();
        await Task.WhenAny(mirror.Running, Task.Delay(5000));
        await Task.Delay(1000);
        Note($"pencere kapandı: {mirror.Running.IsCompletedSuccessfully}; telefonda süren hizmet: {(await Shell($"dumpsys activity services {AppPackage} | grep -c ScreenShareService")).Output.Trim()}");
        foreach (var e in ActivityFeed.Items.Reverse()) Note($"günlük: {e.Action} · {ActivityFeed.Describe(e)} · {e.Detail}");
    }
}
