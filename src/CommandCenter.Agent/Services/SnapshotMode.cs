using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using CommandCenter.Agent.Host;
using CommandCenter.Agent.Host.Network;
using CommandCenter.Core.Config;
using CommandCenter.Core.Devices;
using CommandCenter.Core.Protocol;
using CommandCenter.PhoneMirror;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace CommandCenter.Agent.Services;

/// <summary>
/// Geliştirici modu: <c>CommandCenter.exe --snapshot &lt;klasör&gt;</c>. Geçici veri klasörü ve örnek verilerle
/// her sayfayı açık/koyu temada PNG olarak kaydeder ve çıkar. Gerçek yapılandırmaya dokunmaz.
/// Üçüncü değer <c>phone</c> ise yalnızca telefon düzeni sayfası, <c>mirror</c> ise ekran yansıtma (açık bir Android emülatörüyle) denenir;
/// <c>mirror-input</c> onu bir de gerçek fare ve klavye olaylarıyla, <c>mirror-app</c> uygulamanın kendi bağlantısından dener.
/// </summary>
public static partial class SnapshotMode
{
    public static AgentRuntime CreateRuntime(string outDir, bool usb = false)
    {
        var root = Path.Combine(Path.GetTempPath(), "cc-snapshot-" + Environment.ProcessId);
        Directory.CreateDirectory(root);
        CommandCenter.Agent.Host.Logon.LogonRegistry.Dir = Path.Combine(root, "logon");   // gerçek "telefondan giriş" kaydı silinmesin
        var cfg = new AgentConfig
        {
            PcName = "OZGUN-WS", Port = usb ? 47897 : 47899,   // yansıtma denemesi, aynı anda çalışan başka bir snapshot'la çakışmasın
            MdnsEnabled = false, UsbEnabled = usb, IncludeStartMenu = false,
            Apps =
            [
                new AppEntry { Id = "notepad", Name = "Not Defteri", Kind = "exe", Target = @"C:\Windows\System32\notepad.exe" },
                new AppEntry { Id = "calc", Name = "Hesap Makinesi", Kind = "exe", Target = @"C:\Windows\System32\calc.exe" },
                new AppEntry { Id = "web-docs", Name = "Proje dokümanları", Kind = "url", Target = "https://learn.microsoft.com" },
            ],
            Macros =
            [
                new MacroDef { Id = "meeting", Name = "Toplantı modu", ColorRole = "active", Steps =
                    [new MacroStep { Type = "open_url", Url = "https://www.disneyplus.com/tr-tr/play/0123456789abcdef" }, new MacroStep { Type = "keys", Keys = "f" }, new MacroStep { Type = "audio", Volume = 30 }, new MacroStep { Type = "launch", AppId = "notepad" }, new MacroStep { Type = "keys", Keys = "win+up" }] },
                new MacroDef { Id = "focus", Name = "Odak", ColorRole = "warn", Steps = [new MacroStep { Type = "media", Key = "play_pause" }, new MacroStep { Type = "wait", Ms = 500 }] },
                new MacroDef { Id = "game", Name = "Oyun", ColorRole = "purple", Steps = [new MacroStep { Type = "keys", Keys = "win+g" }] },
                new MacroDef { Id = "stop", Name = "Hepsini kapat", ColorRole = "critical", Steps = [new MacroStep { Type = "media", Key = "stop" }] },
                new MacroDef { Id = "plain", Name = "Nötr örnek", ColorRole = "neutral", Steps = [new MacroStep { Type = "wait", Ms = 100 }] },
            ],
        };
        File.WriteAllText(Path.Combine(root, "config.json"), JsonSerializer.Serialize(cfg, ProtocolJson.Pretty));
        var rt = new AgentRuntime(new AgentPaths(root));
        rt.Devices.Add(new DeviceRecord
        {
            DeviceId = "d_DEMO", Name = "Pixel 9 Pro", Model = "Google Pixel 9 Pro", OsVersion = "16", PublicKey = "",
            Scopes = Scopes.Defaults, PairedAt = DateTimeOffset.UtcNow.AddDays(-3), LastSeenAt = DateTimeOffset.UtcNow.AddMinutes(-12), LastTransport = "lan",
        });
        rt.Devices.Add(new DeviceRecord
        {
            DeviceId = "d_DEMO2", Name = "Galaxy Tab S9", Model = "Samsung SM-X710", OsVersion = "15", PublicKey = "",
            Scopes = [.. Scopes.Defaults, Scopes.PowerControl], PairedAt = DateTimeOffset.UtcNow.AddDays(-10), LastSeenAt = DateTimeOffset.UtcNow.AddDays(-1), LastTransport = "usb",
        });
        Directory.CreateDirectory(outDir);
        return rt;
    }

    private static void Paint(FrameworkElement root, ElementTheme theme)
    {
        root.RequestedTheme = theme;
        // RenderTargetBitmap Mica arka planını yakalamaz; snapshot için düz zemin.
        if (root is Microsoft.UI.Xaml.Controls.Panel panel)
            panel.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(theme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 0x20, 0x20, 0x20) : Windows.UI.Color.FromArgb(255, 0xF3, 0xF3, 0xF3));
    }

    /// <summary>Telefon düzeni sayfası: her genişlikte ve yönde görünüş, gerçek sürükleme koduyla taşıma, boyutlandırma ve ekleme.</summary>
    public static async Task CapturePhoneAsync(MainWindow window, string outDir)
    {
        await Task.Delay(1500);
        var root = (FrameworkElement)window.Content;
        var shots = 0;
        async Task Shot(string name) { await Task.Delay(450); await SaveAsync(root, Path.Combine(outDir, $"phone-{++shots:00}-{name}.png")); }
        Paint(root, ElementTheme.Light);
        window.Navigate("phone");
        await Task.Delay(1200);
        if (window.CurrentPage is not Pages.PhonePage page) return;
        await Shot("dikey");
        await page.ExerciseAsync(Shot);
        page.OpenGrid(CommandCenter.Core.Layout.PageGrid.Landscape);
        await Shot("yatay");
        Paint(root, ElementTheme.Dark);
        await Shot("yatay-koyu");
        page.OpenGrid(CommandCenter.Core.Layout.PageGrid.Portrait);
        await Shot("dikey-koyu");
        foreach (var (w, h) in new[] { (1900, 1000), (1000, 720), (760, 700), (560, 700) })
        {
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32(w, h));
            await Shot($"{w}-dikey");
            page.OpenGrid(CommandCenter.Core.Layout.PageGrid.Landscape);
            await Shot($"{w}-yatay");
            page.OpenGrid(CommandCenter.Core.Layout.PageGrid.Portrait);
        }
    }

    /// <summary>
    /// Ekran yansıtma: sayfanın her durumu örnek verilerle, sonra emülatörde gerçek yansıtma — açılış, döndürme, boyutlandırma, tam ekran,
    /// kopan bağlantı, yeniden bağlanma, durdurma. Döndürme telefonun ayarını değiştirdiği için gerçek telefonlara dokunmaz.
    /// </summary>
    public static async Task CaptureMirrorAsync(MainWindow window, string outDir)
    {
        var root = (FrameworkElement)window.Content;
        var log = new List<string>();
        void Note(string line) { log.Add(line); File.WriteAllLines(Path.Combine(outDir, "mirror.txt"), log); }
        static async Task<bool> Until(Func<bool> done, int seconds)
        {
            for (var i = 0; i < seconds * 20 && !done(); i++) await Task.Delay(50);
            return done();
        }

        FakeClipboard();
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1240, 820));
        window.Navigate("mirror");
        await Task.Delay(1500);
        var page = (Pages.MirrorPage)window.CurrentPage!;
        var none = Array.Empty<UsbDevice>();
        (string Name, Pages.MirrorPage.AdbView View)[] samples =
        [
            ("adb-yok", new("missing", null, none)),
            ("usb-kapali", new("off", null, none)),
            ("adb-hata", new("error", "adb başlatılamadı.", none)),
            ("telefon-yok", new("ok", null, none)),
            ("izin-bekliyor", new("ok", null, new UsbDevice[] { new("R5CT20ABCDE", "unauthorized", false, null), new("192.168.1.24:41235", "offline", false, null), new("1A2B3C4D", "recovery", false, null) })),
        ];
        foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
        {
            Paint(root, theme);
            foreach (var (name, view) in samples)
            {
                page.Preview(Pages.MirrorPage.AppPhone.Now(), view);
                await Task.Delay(500);
                await SaveAsync(root, Path.Combine(outDir, $"sayfa-{name}-{(theme == ElementTheme.Light ? "acik" : "koyu")}.png"));
            }
        }
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(560, 760));
        await Task.Delay(500);
        await SaveAsync(root, Path.Combine(outDir, "sayfa-dar.png"));
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1240, 820));
        window.Navigate("overview");
        window.Navigate("mirror");
        page = (Pages.MirrorPage)window.CurrentPage!;

        string? serial = null;
        if (!await Until(() => (serial = App.Runtime.Adb?.Devices.FirstOrDefault(d => d.State == "device" && Phones.Link(d.Serial) == PhoneLink.Emulator)?.Serial) is not null, 20))
        {
            Note($"emülatör yok; yansıtma denenmedi {App.Runtime.StartError}");
            return;
        }
        var adb = new MirrorAdb(App.Runtime.Adb!.AdbPath!);
        Task<(int Code, string Output)> Shell(string command) => adb.RunAsync(serial!, new[] { "shell", command }, CancellationToken.None);
        await Shell("settings put system accelerometer_rotation 0; settings put system user_rotation 0; am start -a android.settings.SETTINGS");
        await Until(() => PhoneMirrors.Details(serial!) is not null, 10);
        await Task.Delay(1500);
        await SaveAsync(root, Path.Combine(outDir, "sayfa-hazir.png"));

        var started = Environment.TickCount64;
        var mirror = PhoneMirrors.Show(serial!);
        async Task Shot(string name)
        {
            await Task.Delay(700);
            Note($"{name}: {mirror.Measure()}");
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(mirror);
            try { await File.WriteAllBytesAsync(Path.Combine(outDir, $"pencere-{name}.jpg"), App.Runtime.Screen.Capture($"w:{hwnd}", 3840, 90).Jpeg); }
            catch (ProtocolException ex) { Note($"{name}: pencere yakalanamadı: {ex.Message}"); }
            mirror.SavePicture(Path.Combine(outDir, $"goruntu-{name}.png"));
        }
        // Gerçek tuş, yalnızca pencere öndeyse: başka bir pencereye tuş gitmesin.
        async Task Key(string key, bool fullScreen)
        {
            WindowHelper.BringToFront(mirror);
            await Task.Delay(300);
            var sent = WindowHelper.IsInFront(mirror);
            if (sent) await App.Runtime.Desktop.SendKeysAsync(key, CancellationToken.None);
            Note($"{key}: {(!sent ? "pencere önde değil, tuş gönderilmedi" : await Until(() => mirror.IsFullScreen == fullScreen, 2) ? "çalıştı" : "ÇALIŞMADI")}");
            mirror.SetFullScreen(fullScreen);
        }
        await Shot("01-baglaniyor");
        Note(await Until(() => mirror.HasPicture, 30) ? $"ilk kare: {Environment.TickCount64 - started} ms" : "ilk kare 30 saniyede gelmedi");
        await Shot("02-canli");
        await SaveAsync(root, Path.Combine(outDir, "sayfa-canli.png"));
        await ExerciseControlAsync(mirror, c => Shell(c), Note, Shot, outDir);
        await Shell("am start -a android.settings.SETTINGS");
        await Shell("settings put system user_rotation 1");
        Note(await Until(() => mirror.IsLandscape, 10) ? "yatay: döndü" : "yatay: DÖNMEDİ");
        await Shot("03-yatay");
        mirror.AppWindow.Resize(new Windows.Graphics.SizeInt32(900, 700));
        await Shot("04-boyutlandi");
        await Key("f11", true);
        await Shot("05-tam-ekran");
        await Task.Delay(3000);
        await Shot("06-tam-ekran-cubuksuz");
        await Shell("settings put system user_rotation 0");
        await Until(() => !mirror.IsLandscape, 10);
        await Shot("07-tam-ekran-dikey");
        await Key("esc", false);
        await Shot("08-tam-ekrandan-donus");
        await adb.RunAsync(serial!, new[] { "reconnect" }, CancellationToken.None);
        Note(await Until(() => mirror.State == MirrorState.Failed, 15) ? "kopma: görüldü" : "kopma: GÖRÜLMEDİ");
        await Shot("09-koptu");
        await SaveAsync(root, Path.Combine(outDir, "sayfa-koptu.png"));
        await Until(() => App.Runtime.Adb!.Devices.Any(d => d.Serial == serial && d.State == "device"), 20);
        await Shell("input keyevent KEYCODE_SLEEP");
        mirror.Retry();
        await Until(() => mirror.HasPicture, 9);
        await Shot("10-telefon-uykuda");
        await Shell("input keyevent KEYCODE_WAKEUP; wm dismiss-keyguard");
        Note(await Until(() => mirror.HasPicture, 30) ? "yeniden bağlandı" : "YENİDEN BAĞLANAMADI");
        ThemePalettes.Apply(mirror, "brand", "light");
        await Shot("11-yeniden-acik-tema");
        mirror.Close();
        await Task.WhenAny(mirror.Running, Task.Delay(5000));
        Note($"durdurma: {(mirror.Running.IsCompletedSuccessfully ? "bitti" : "BİTMEDİ")}, açık pencere {PhoneMirrors.Windows.Count}");
        await Task.Delay(1200);
        Note($"telefonda kalan: {(await Shell("ls /data/local/tmp; ps -A | grep -c app_process")).Output.ReplaceLineEndings(" ")}");
        Note($"kalan yönlendirme: '{(await adb.RunAsync(serial!, new[] { "forward", "--list" }, CancellationToken.None)).Output.Trim()}'");
        foreach (var e in ActivityFeed.Items.Reverse()) Note($"günlük: {e.Action} · {ActivityFeed.Describe(e)} · {e.Detail}");
        // Pencere açıkken çıkış: ExitAsync yansıtmayı kapatıp telefonu temiz bırakmalı.
        mirror = PhoneMirrors.Show(serial!);
        Note(await Until(() => mirror.HasPicture, 30) ? "çıkışta açık bırakıldı" : "SON AÇILIŞ OLMADI");
    }

    public static async Task CaptureAsync(MainWindow window, string outDir)
    {
        await Task.Delay(3500); // telemetri geçmişi birikirken
        var root = (FrameworkElement)window.Content;
        foreach (var theme in new[] { ElementTheme.Dark, ElementTheme.Light })
        {
            Paint(root, theme);
            foreach (var page in new[] { "overview", "devices", "phone", "mirror", "apps", "transfers", "alerts", "settings" })
            {
                window.Navigate(page, startPairing: page == "devices");
                await Task.Delay(page == "overview" ? 2500 : 1200);
                await SaveAsync(root, Path.Combine(outDir, $"{page}-{(theme == ElementTheme.Dark ? "dark" : "light")}.png"));
            }
            foreach (var tab in new[] { "network", "usb", "sensors", "services", "updates", "security", "general" })
            {
                window.Navigate("settings", param: tab);
                await Task.Delay(900);
                await SaveAsync(root, Path.Combine(outDir, $"settings-{tab}-{(theme == ElementTheme.Dark ? "dark" : "light")}.png"));
            }
            // AI kotalarının sırası: düğmelere basılınca satırlar yer değiştirir.
            window.Navigate("settings", param: "services");
            await Task.Delay(900);
            if (window.CurrentPage is Pages.SettingsPage services)
            {
                services.MoveQuotaForSnapshot();
                await Task.Delay(400);
                await SaveAsync(root, Path.Combine(outDir, $"settings-quota-order-{(theme == ElementTheme.Dark ? "dark" : "light")}.png"));
            }
            // Makro düzenleme penceresi (ContentDialog açılır katmanda olduğu için ayrıca yakalanır).
            window.Navigate("apps");
            await Task.Delay(1200);
            if (window.CurrentPage is Pages.AppsPage apps)
            {
                apps.OpenFirstMacroEditorForSnapshot();
                await Task.Delay(1200);
                foreach (var popup in Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot))
                {
                    if (popup.Child is Microsoft.UI.Xaml.Controls.ContentDialog dlg)
                    {
                        await SaveAsync(dlg, Path.Combine(outDir, $"macro-editor-{(theme == ElementTheme.Dark ? "dark" : "light")}.png"));
                        dlg.Hide();
                    }
                }
                await Task.Delay(600);
            }
        }
        // Renk temaları: her biri gece ve gündüz.
        foreach (var pal in ThemePalettes.All)
        {
            foreach (var mode in new[] { "dark", "light" })
            {
                ThemePalettes.Apply(window, pal.Id, mode);
                if (root is Microsoft.UI.Xaml.Controls.Panel bg)
                    bg.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(mode == "dark" ? Windows.UI.Color.FromArgb(255, 0x20, 0x20, 0x20) : Windows.UI.Color.FromArgb(255, 0xF3, 0xF3, 0xF3));
                foreach (var page in new[] { "overview", "apps" })
                {
                    window.Navigate(page);
                    await Task.Delay(page == "overview" ? 1500 : 900);
                    await SaveAsync(root, Path.Combine(outDir, $"palette-{pal.Id}-{page}-{mode}.png"));
                }
            }
        }
        ThemePalettes.Apply(window, "brand", "dark");

        // Geniş pencere: içerik menünün yanında kalmalı, sağa kayıp kırpılmamalı.
        root.RequestedTheme = ElementTheme.Dark;
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1900, 1000));
        foreach (var page in new[] { "apps", "overview", "settings" })
        {
            window.Navigate(page);
            await Task.Delay(1500);
            await SaveAsync(root, Path.Combine(outDir, $"wide-{page}.png"));
        }
    }

    private static async Task SaveAsync(UIElement element, string path)
    {
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(element);
        var pixels = await rtb.GetPixelsAsync();
        using var stream = new InMemoryRandomAccessStream();
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96, 96, pixels.ToArray());
        await enc.FlushAsync();
        stream.Seek(0);
        var bytes = new byte[stream.Size];
        await stream.ReadAsync(bytes.AsBuffer(), (uint)stream.Size, InputStreamOptions.None);
        await File.WriteAllBytesAsync(path, bytes);
    }
}
