using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using CommandCenter.Agent.Host;
using CommandCenter.Core.Config;
using CommandCenter.Core.Devices;
using CommandCenter.Core.Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace CommandCenter.Agent.Services;

/// <summary>
/// Geliştirici modu: <c>CommandCenter.exe --snapshot &lt;klasör&gt;</c>. Geçici veri klasörü ve örnek verilerle
/// her sayfayı açık/koyu temada PNG olarak kaydeder ve çıkar. Gerçek yapılandırmaya dokunmaz.
/// Üçüncü değer <c>phone</c> ise yalnızca telefon düzeni sayfası denenir.
/// </summary>
public static class SnapshotMode
{
    public static AgentRuntime CreateRuntime(string outDir)
    {
        var root = Path.Combine(Path.GetTempPath(), "cc-snapshot-" + Environment.ProcessId);
        Directory.CreateDirectory(root);
        CommandCenter.Agent.Host.Logon.LogonRegistry.Dir = Path.Combine(root, "logon");   // gerçek "telefondan giriş" kaydı silinmesin
        var cfg = new AgentConfig
        {
            PcName = "OZGUN-WS", Port = 47899, MdnsEnabled = false, UsbEnabled = false, IncludeStartMenu = false,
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

    public static async Task CaptureAsync(MainWindow window, string outDir)
    {
        await Task.Delay(3500); // telemetri geçmişi birikirken
        var root = (FrameworkElement)window.Content;
        foreach (var theme in new[] { ElementTheme.Dark, ElementTheme.Light })
        {
            Paint(root, theme);
            foreach (var page in new[] { "overview", "devices", "phone", "apps", "transfers", "alerts", "settings" })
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
