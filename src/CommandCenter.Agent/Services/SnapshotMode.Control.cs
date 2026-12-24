using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using CommandCenter.Core.Protocol;
using CommandCenter.PhoneMirror;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NAudio.CoreAudioApi;
using Windows.Graphics;

namespace CommandCenter.Agent.Services;

// Yansıtmada telefonu yönetme, ses ve pano denemeleri (açık bir Android emülatörüyle, telefonun dili Türkçe).
public static partial class SnapshotMode
{
    private const string Search = "am force-stop com.google.android.settings.intelligence; am start -a android.settings.APP_SEARCH_SETTINGS";
    private static string? _clipboard;
    private static int _copies;

    /// <summary>Kullanıcının gerçek panosu değişmesin.</summary>
    private static void FakeClipboard() => PhoneMirrorWindow.PcClipboard = (() => _clipboard, t => { _clipboard = t; _copies++; });

    /// <summary>Gerçek fareye, klavyeye ve panoya dokunmadan: düğmeler, tuş ve dokunma iletileri, pano, ses, ayarlar.</summary>
    private static async Task ExerciseControlAsync(PhoneMirrorWindow mirror, Func<string, Task<(int Code, string Output)>> shell, Action<string> note, Func<string, Task> shot, string outDir)
    {
        async Task Check(string what, Func<Task<bool>> done)
        {
            for (var i = 0; i < 12; i++)
            {
                if (await done()) { note($"{what}: çalıştı"); return; }
                await Task.Delay(400);
            }
            note($"{what}: ÇALIŞMADI");
        }
        async Task<string> Focus() => (await shell("dumpsys window | grep mCurrentFocus")).Output;
        async Task<bool> FieldIs(string text) => await FieldAsync(shell) == text;
        void Tap(params (int Scan, bool Extended)[] keys)
        {
            foreach (var (s, x) in keys) mirror.Phone!.KeyDown(s, x, false, false);
            foreach (var (s, x) in keys.Reverse()) mirror.Phone!.KeyUp(s, x);
        }

        note($"klavye: {(mirror.Phone!.HasKeyboard ? "var" : "YOK")}");
        await shell(Search);
        await Task.Delay(2500);
        foreach (var scan in new[] { 0x1E, 0x1A, 0x1B, 0x27, 0x28, 0x17, 0x33, 0x34 }) Tap((scan, false));
        Tap((0x38, true), (0x10, false));
        await Check("Türkçe Q ile yazma", () => FieldIs("ağüşiıöç@"));
        await shot("20-klavye");
        Tap((0x1D, false), (0x1E, false));
        Tap((0x1D, false), (0x2E, false));
        await Check("telefondan kopyalama", () => Task.FromResult(_clipboard == "ağüşiıöç@"));
        await shot("21-kopyalandi");
        (_clipboard, _copies) = ("PC: İğne ıslak, €5 👍", 0);
        mirror.Paste(mirror.Phone!);
        await Check("telefona yapıştırma", () => FieldIs("PC: İğne ıslak, €5 👍"));
        await Task.Delay(500);
        note($"yapıştırılan metin PC panosuna geri yazıldı mı: {(_copies == 0 ? "hayır" : "EVET")}");

        await shell("am force-stop com.android.settings; am start -a android.settings.SETTINGS");
        await Task.Delay(2000);
        var top = await TextsAsync(shell);
        mirror.Phone!.Touch(TouchPhase.Down, mirror.PointOf(0.5, 0.8));
        for (var i = 1; i <= 20; i++) { await Task.Delay(15); mirror.Phone.Touch(TouchPhase.Move, mirror.PointOf(0.5, 0.8 - i * 0.03)); }
        mirror.Phone.Touch(TouchPhase.Up, mirror.PointOf(0.5, 0.2));
        await Check("sürükleyerek kaydırma", async () => await TextsAsync(shell) != top);
        await Task.Delay(800);
        for (var i = 0; i < 15; i++) { mirror.Phone.Scroll(mirror.PointOf(0.5, 0.5), 0, 1); await Task.Delay(30); }
        await Check("tekerlekle başa dönme", async () => await TextsAsync(shell) == top);

        var root = (FrameworkElement)mirror.Content;
        Click(root, "Ana ekran");
        await Check("ana ekran düğmesi", async () => (await Focus()).Contains("launcher", StringComparison.OrdinalIgnoreCase));
        await shell("am start -a android.settings.SETTINGS; am start -a android.settings.WIFI_SETTINGS");
        await Task.Delay(1500);
        var before = await Focus();
        Click(root, "Geri");
        await Check("geri düğmesi", async () => await Focus() is var f && f != before);
        await Task.Delay(2000);   // Android, "geri"nin hemen ardından gelen bu tuşu yok sayar
        Click(root, "Son uygulamalar");
        await Check("son uygulamalar düğmesi", async () => (await Focus()).Contains("launcher", StringComparison.OrdinalIgnoreCase));
        await Task.Delay(800);
        await shot("22-son-uygulamalar");
        Click(root, "Diğer");
        await Task.Delay(500);
        var menu = VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot).Select(p => p.Child).OfType<FrameworkElement>().First();
        await SaveAsync(menu, Path.Combine(outDir, "pencere-23-diger-menusu.png"));
        Click(menu, "Bildirimleri aç");
        await Check("bildirim paneli", async () => (await Focus()).Contains("NotificationShade"));
        await shot("24-bildirimler");
        mirror.Phone.Back();
        await Task.Delay(700);
        mirror.Phone.SetScreenPower(false);
        await Task.Delay(1000);
        note($"telefonun ekranı kapalı, yansıtma: {mirror.State}, uyanık: {(await shell("dumpsys power | grep mWakefulness=")).Output.Trim()}");
        mirror.Phone.SetScreenPower(true);

        // Ses: neredeyse duyulmayan bir dosya; ölçü bu sürecin Windows'taki ses oturumundan.
        var id = Regex.Match((await shell("content query --uri content://media/external/audio/media --projection _id:_data")).Output, @"_id=(\d+), _data=\S*quiet\.wav").Groups[1].Value;
        if (id.Length == 0) note("ses dosyası yok; ses denenmedi");
        else
        {
            await shell($"am start -a android.intent.action.VIEW -t audio/x-wav -d content://media/external/audio/media/{id}");
            await Check("ses geliyor", () => Task.FromResult(Peak() > 0));
            for (var i = 0; i < 6; i++) mirror.Phone.Press(PhoneKey.VolumeUp);
            await Task.Delay(1000);
            var loud = Peak();
            for (var i = 0; i < 6; i++) mirror.Phone.Press(PhoneKey.VolumeDown);
            await Check($"telefonun sesini azaltma ({loud:0.00000})", () => Task.FromResult(Peak() is > 0 and var p && p < loud / 1.5));
            var quiet = Peak();
            for (var i = 0; i < 6; i++) mirror.Phone.Press(PhoneKey.VolumeUp);
            await Check($"telefonun sesini yükseltme ({quiet:0.00000})", () => Task.FromResult(Peak() > quiet * 1.5));
            Click(root, "Sesi kapat");
            await Task.Delay(700);
            note($"susturunca: {Peak():0.00000}");
            await shot("25-ses-kapali");
            Click(root, "Sesi aç");
            await Check("sesi geri açma", () => Task.FromResult(Peak() > 0));
        }

        // Ayar değişince açık pencere kendiliğinden yeni ayarla bağlanır.
        async Task Apply(bool control, bool sound)
        {
            App.Runtime.ConfigStore.Update(c => (c.Mirror.Control, c.Mirror.Sound) = (control, sound));
            mirror.Reconnect();
            for (var i = 0; i < 100 && mirror.HasPicture; i++) await Task.Delay(50);
            for (var i = 0; i < 300 && !mirror.HasPicture; i++) await Task.Delay(50);
        }
        await Apply(false, true);
        note($"yalnızca ses: {mirror.State}, kontrol {(mirror.Phone is null ? "kapalı" : "AÇIK")}");
        await shot("26-yalnizca-ses");
        await Apply(false, false);
        note($"yalnızca görüntü: {mirror.State}");
        await shot("27-yalnizca-goruntu");
        await Apply(true, true);
        note($"hepsi yeniden: {mirror.State}, klavye {(mirror.Phone?.HasKeyboard == true ? "var" : "YOK")}");
        await shell("am force-stop com.google.android.apps.youtube.music");
    }

    /// <summary>
    /// Pencereye gerçek fare ve klavye olayları. Kullanıcı bilgisayarı kullanıyorsa başlamaz (30 saniye boş kalmasını bekler), fareyi oynatırsa bırakır;
    /// olaylar yalnızca pencere öndeyken ve imleç onun üzerindeyken gönderilir.
    /// </summary>
    public static async Task TryMirrorInputAsync(string outDir)
    {
        var log = new List<string>();
        void Note(string line) { log.Add(line); File.WriteAllLines(Path.Combine(outDir, "girdi.txt"), log); }
        FakeClipboard();
        App.Current!.Window!.AppWindow.Hide();   // beklerken ortada durmasın
        string? serial = null;
        for (var i = 0; i < 200 && serial is null; i++)
        {
            serial = App.Runtime.Adb?.Devices.FirstOrDefault(d => d.State == "device" && Phones.Link(d.Serial) == PhoneLink.Emulator)?.Serial;
            await Task.Delay(100);
        }
        if (serial is null) { Note("emülatör yok"); return; }
        var adb = new MirrorAdb(App.Runtime.Adb!.AdbPath!);
        Task<(int Code, string Output)> Shell(string command) => adb.RunAsync(serial, new[] { "shell", command }, CancellationToken.None);
        for (var i = 0; i < 9000 && Idle() < 30_000; i++) await Task.Delay(100);
        if (Idle() < 30_000) { Note("bilgisayar kullanımda; denenmedi"); return; }

        await Shell(Search);
        var mirror = PhoneMirrors.Show(serial);
        for (var i = 0; i < 300 && !mirror.HasPicture; i++) await Task.Delay(50);
        await Task.Delay(800);
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(mirror);
        GetCursorPos(out var start);
        var last = start;
        var owner = new object();
        bool Ready() => WindowHelper.IsInFront(mirror) && GetCursorPos(out var p) && p.X == last.X && p.Y == last.Y;
        void Move(double x, double y)
        {
            var to = mirror.OnScreen(x, y);
            GetCursorPos(out var from);
            App.Runtime.Pointer.Handle(new PointerInput("move", to.X - from.X, to.Y - from.Y), owner);
            GetCursorPos(out last);
            if (GetAncestor(WindowFromPoint(last), 2) != hwnd) throw new InvalidOperationException("imleç pencerenin üzerinde değil");
        }
        void Mouse(string action, int dy = 0, string button = "left")
        {
            if (!Ready()) throw new InvalidOperationException("kullanıcı geri döndü ya da pencere önde değil");
            App.Runtime.Pointer.Handle(new PointerInput(action, 0, dy, button), owner);
        }
        async Task Key(params (byte Scan, bool Extended)[] keys)
        {
            if (!Ready()) throw new InvalidOperationException("kullanıcı geri döndü ya da pencere önde değil");
            foreach (var (s, x) in keys) keybd_event(0, s, x ? 9u : 8u, 0);           // KEYEVENTF_SCANCODE (| EXTENDEDKEY)
            foreach (var (s, x) in keys.Reverse()) keybd_event(0, s, x ? 11u : 10u, 0);
            await Task.Delay(40);
        }
        try
        {
            WindowHelper.BringToFront(mirror);
            await Task.Delay(400);
            foreach (var scan in new byte[] { 0x1E, 0x1A, 0x27, 0x17, 0x28 }) await Key((scan, false));
            await Key((0x2A, false), (0x33, false));                                  // Shift+Ö
            await Key((0x38, true), (0x10, false));                                   // AltGr+Q
            await App.Runtime.Desktop.SendKeysAsync("a", CancellationToken.None);     // yer kodu olmadan üretilen tuş
            await Task.Delay(500);
            Note($"yazılan: '{await FieldAsync(Shell)}' (beklenen 'ağşıiÖ@a')");
            await Key((0x1D, false), (0x1E, false));
            await Key((0x1D, false), (0x2E, false));
            await Task.Delay(700);
            Note($"Ctrl+C: '{_clipboard}'");
            _clipboard = "PC'den ğıİ €";
            await Key((0x1D, false), (0x2F, false));
            await Task.Delay(700);
            Note($"Ctrl+V: '{await FieldAsync(Shell)}' (beklenen '{_clipboard}')");
            await Key((0x57, false));
            await Task.Delay(600);
            Note($"F11: {(mirror.IsFullScreen ? "tam ekran" : "ÇALIŞMADI")}");
            await Key((0x01, false));
            await Task.Delay(600);
            Note($"Esc: {(mirror.IsFullScreen ? "ÇALIŞMADI" : "pencere")}, alan '{await FieldAsync(Shell)}' (telefona gitmemeli)");

            await Shell("am force-stop com.android.settings; am start -a android.settings.SETTINGS");
            await Task.Delay(1500);
            var top = await TextsAsync(Shell);
            Move(0.5, 0.8);
            Mouse("down");
            for (var i = 1; i <= 15; i++) { Move(0.5, 0.8 - i * 0.04); await Task.Delay(15); }
            Mouse("up");
            await Task.Delay(1200);
            Note($"sürükleme: {(await TextsAsync(Shell) != top ? "kaydı" : "KAYMADI")}");
            for (var i = 0; i < 20; i++) { Mouse("scroll", 120); await Task.Delay(30); }
            await Task.Delay(1200);
            Note($"tekerlek: {(await TextsAsync(Shell) == top ? "başa döndü" : "DÖNMEDİ")}");
            async Task<string> Focus() => (await Shell("dumpsys window | grep mCurrentFocus")).Output;
            var list = await Focus();
            Move(0.5, 0.5);
            Mouse("click");
            await Task.Delay(1500);
            Note($"tıklama: {(await Focus() != list ? "açıldı" : "AÇILMADI")}");
            Mouse("click", button: "right");
            await Task.Delay(1500);
            Note($"sağ tık: {(await Focus() == list ? "geri döndü" : "DÖNMEDİ")}");
        }
        catch (InvalidOperationException ex) { Note($"yarıda bırakıldı: {ex.Message}"); }
        finally
        {
            App.Runtime.Pointer.ReleaseAll(owner);
            if (GetCursorPos(out var now) && now.X == last.X && now.Y == last.Y)
                App.Runtime.Pointer.Handle(new PointerInput("move", start.X - now.X, start.Y - now.Y), owner);
        }
    }

    private static async Task<string> UiAsync(Func<string, Task<(int Code, string Output)>> shell) =>
        (await shell("uiautomator dump /data/local/tmp/cc-ui.xml >/dev/null; cat /data/local/tmp/cc-ui.xml; rm -f /data/local/tmp/cc-ui.xml")).Output;

    private static async Task<string> FieldAsync(Func<string, Task<(int Code, string Output)>> shell) =>
        WebUtility.HtmlDecode(Regex.Match(await UiAsync(shell), "<node [^>]*?text=\"([^\"]*)\"[^>]*class=\"android.widget.EditText\"").Groups[1].Value);

    private static async Task<string> TextsAsync(Func<string, Task<(int Code, string Output)>> shell) =>
        string.Join('|', Regex.Matches(await UiAsync(shell), " text=\"([^\"]+)\"").Select(m => m.Groups[1].Value));

    /// <summary>Düğmeyi ya da menü öğesini ekran okuyucunun gördüğü adıyla bulup çalıştırır.</summary>
    private static void Click(DependencyObject root, string name)
    {
        for (var todo = new Stack<DependencyObject>([root]); todo.TryPop(out var e);)
        {
            if (e is Button b && AutomationProperties.GetName(b) == name) { new ButtonAutomationPeer(b).Invoke(); return; }
            if (e is MenuFlyoutItem m && m.Text == name) { new MenuFlyoutItemAutomationPeer(m).Invoke(); return; }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(e); i++) todo.Push(VisualTreeHelper.GetChild(e, i));
        }
        throw new InvalidOperationException($"düğme yok: {name}");
    }

    /// <summary>Bu sürecin çaldığı sesin anlık tepe değeri (0–1).</summary>
    private static float Peak()
    {
        using var en = new MMDeviceEnumerator();
        using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var sessions = dev.AudioSessionManager.Sessions;
        var peak = 0f;
        for (var i = 0; i < sessions.Count; i++)
            if (sessions[i].GetProcessID == Environment.ProcessId) peak = Math.Max(peak, sessions[i].AudioMeterInformation.MasterPeakValue);
        return peak;
    }

    private static long Idle()
    {
        var i = new LastInput { Size = 8 };
        return GetLastInputInfo(ref i) ? (uint)Environment.TickCount - i.Time : 0;
    }

    private struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput i);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out PointInt32 p);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(PointInt32 p);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint kind);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
}
