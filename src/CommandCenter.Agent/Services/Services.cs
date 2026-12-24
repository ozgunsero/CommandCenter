using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Transfers;
using H.NotifyIcon;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using QRCoder;
using Windows.Storage.Streams;

namespace CommandCenter.Agent.Services;

public static class ThemeService
{
    /// <summary>Gündüz/gece seçimi ve renk teması birlikte uygulanır.</summary>
    public static void Apply(Window window, string theme)
    {
        ThemePalettes.Apply(window, App.Runtime.Config.Palette, theme);
        foreach (var w in PhoneMirrors.Windows) ThemePalettes.Apply(w, App.Runtime.Config.Palette, theme);
    }
}

public static partial class WindowHelper
{
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();

    public static bool IsInFront(Window w) => GetForegroundWindow() == WinRT.Interop.WindowNative.GetWindowHandle(w);

    /// <summary>Snapshot: pencereler odağı almadan en arkada açılır, bu sırada PC kullanılabilir.</summary>
    public static bool Quiet { get; set; }

    public static void Show(Window w)
    {
        if (!Quiet) { w.Activate(); return; }
        w.AppWindow.Show(activateWindow: false);
        w.AppWindow.MoveInZOrderAtBottom();
    }

    public static void BringToFront(Window w) => SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(w));
}

/// <summary>Bildirim alanı simgesi ve menüsü.</summary>
public sealed class TrayService : IDisposable
{
    private readonly TaskbarIcon _icon;

    public TrayService(Action show, Action pair, Func<Task> exit)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Item("CommandCenter'ı aç", show));
        menu.Items.Add(Item("Yeni cihaz eşleştir", pair));
        menu.Items.Add(Item("Güncellemeler…", () => { show(); App.Current?.Window?.Navigate("settings", param: "updates"); }));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Çıkış", () => _ = exit()));

        _icon = new TaskbarIcon
        {
            ToolTipText = "CommandCenter",
            ContextMenuMode = ContextMenuMode.SecondWindow,
            ContextFlyout = menu,
            NoLeftClickDelay = true,
            LeftClickCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(show),
            Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico")),
        };
        _icon.ForceCreate();
    }

    private bool _live;

    /// <summary>Bir cihaz ekranı izlerken ikon turuncu noktalı olur ve ipucu izleyenleri gösterir.</summary>
    public void SetLive(IReadOnlyList<string> viewers)
    {
        var live = viewers.Count > 0;
        _icon.ToolTipText = live ? $"CommandCenter · ekran izleniyor: {string.Join(", ", viewers)}" : "CommandCenter";
        if (live == _live) return;
        _live = live;
        _icon.Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", live ? "AppIcon-live.ico" : "AppIcon.ico"));
    }

    private static MenuFlyoutItem Item(string text, Action a)
    {
        var i = new MenuFlyoutItem { Text = text };
        i.Click += (_, _) => a();
        return i;
    }

    public void Dispose() => _icon.Dispose();
}

/// <summary>Windows bildirimleri (pencere gizliyken önemli olaylar).</summary>
public static class Notifications
{
    private static bool _ready;

    public static void Initialize(Action onInvoked)
    {
        try
        {
            AppNotificationManager.Default.NotificationInvoked += (_, _) => onInvoked();
            AppNotificationManager.Default.Register();
            _ready = true;
        }
        catch (Exception) { _ready = false; }
    }

    public static void Shutdown()
    {
        if (_ready) try { AppNotificationManager.Default.Unregister(); } catch (Exception) { }
    }

    private static void Show(string title, string body)
    {
        if (!_ready) return;
        try { AppNotificationManager.Default.Show(new AppNotificationBuilder().AddText(title).AddText(body).BuildNotification()); }
        catch (Exception) { }
    }

    public static void PairingRequested(string device, string code) => Show("Eşleştirme isteği", $"{device} bağlanmak istiyor. Kod: {Format.Code(code)}");
    public static void Alert(AlertRaised a) => Show(a.Severity == "critical" ? "Kritik eşik aşıldı" : "Eşik aşıldı", $"{Format.MetricName(a.Metric)}: {Format.Metric(a.Metric, a.Value)} (sınır {Format.Metric(a.Metric, a.Threshold)})");
    public static void TransferSaved(SavedFile s) => Show("Dosya alındı", $"{s.SavedName} · {s.DeviceName} → {s.FolderLabel}");
    public static void UpdateReady(string version) => Show("Güncelleme hazır", $"CommandCenter {version} indirildi ve doğrulandı. Ayarlar → Güncellemeler'den kurabilirsiniz; bağlı telefonlar da yeni sürümü buradan alabilir.");
    public static void Screen(string device, string what) => Show(
        what == "start" ? "Ekran önizleme başladı" : "Ekran görüntüsü alındı",
        what == "start" ? $"{device} ekranınızı izliyor. Tepsi ikonundaki turuncu nokta izleme sürdükçe görünür." : $"{device} tek bir ekran görüntüsü aldı.");
    public static void Power(string device, string action) => Show("Güç komutu", $"{device}: {Format.PowerAction(action)}. Yeniden başlatma/kapatma 'shutdown /a' ile iptal edilebilir.");
}

public static class QrService
{
    public static async Task<BitmapImage> RenderAsync(string text, int pixelsPerModule = 6)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(pixelsPerModule, [0x16, 0x18, 0x1C], [0xFF, 0xFF, 0xFF], drawQuietZones: true);
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.AsBuffer());
        stream.Seek(0);
        var img = new BitmapImage();
        await img.SetSourceAsync(stream);
        return img;
    }
}

public static class Format
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static string Pct(double? v) => v is null ? "—" : $"{v.Value.ToString("0", Tr)} %";
    public static string Temp(double? v) => v is null ? "—" : $"{v.Value.ToString("0", Tr)} °C";
    public static string Mb(double? mb) => mb is null ? "—" : mb >= 1024 ? $"{(mb.Value / 1024).ToString("0.0", Tr)} GB" : $"{mb.Value.ToString("0", Tr)} MB";
    public static string Rate(double? bps)
    {
        if (bps is null) return "—";
        var v = bps.Value * 8;
        return v >= 1e9 ? $"{(v / 1e9).ToString("0.0", Tr)} Gb/s" : v >= 1e6 ? $"{(v / 1e6).ToString("0.0", Tr)} Mb/s" : $"{(v / 1e3).ToString("0", Tr)} kb/s";
    }
    public static string Bytes(long b) => b >= 1L << 30 ? $"{(b / (double)(1L << 30)).ToString("0.0", Tr)} GB" : b >= 1 << 20 ? $"{(b / (double)(1 << 20)).ToString("0.0", Tr)} MB" : $"{(b / 1024.0).ToString("0", Tr)} KB";
    public static string Code(string c) => c.Length == 6 ? $"{c[..3]} {c[3..]}" : c;
    public static string Ago(DateTimeOffset? t)
    {
        if (t is null) return "hiç";
        var d = DateTimeOffset.UtcNow - t.Value;
        return d.TotalSeconds < 60 ? "az önce" : d.TotalMinutes < 60 ? $"{(int)d.TotalMinutes} dk önce" : d.TotalHours < 24 ? $"{(int)d.TotalHours} sa önce" : t.Value.ToLocalTime().ToString("d MMM HH:mm", Tr);
    }
    public static string Transport(string? t) => t switch { "usb" => "USB", "lan" => "Wi-Fi / LAN", "vpn" => "VPN", null => "—", _ => t };
    public static string PowerAction(string a) => a switch { "lock" => "kilitle", "sleep" => "uyku", "restart" => "yeniden başlat", "shutdown" => "kapat", "signout" => "oturumu kapat", _ => a };

    public static string MetricName(string m) => m switch
    {
        "cpu.temp" => "CPU sıcaklığı", "cpu.load" => "CPU yükü", "gpu.temp" => "GPU sıcaklığı", "gpu.load" => "GPU yükü",
        "gpu.vram_used_pct" => "VRAM kullanımı", "ram.used_pct" => "RAM kullanımı", "disk.temp" => "Disk sıcaklığı",
        _ => m,
    };

    public static string Metric(string metric, double v) =>
        metric.EndsWith(".temp") ? Temp(v) : metric.EndsWith("_pct") || metric.EndsWith(".load") ? Pct(v) : v.ToString("0.#", Tr);

    public static readonly (string Path, string Label)[] AlertMetrics =
    [
        ("cpu.temp", "CPU sıcaklığı"), ("cpu.load", "CPU yükü"), ("gpu.temp", "GPU sıcaklığı"), ("gpu.load", "GPU yükü"),
        ("gpu.vram_used_pct", "VRAM kullanımı"), ("ram.used_pct", "RAM kullanımı"), ("disk.temp", "Disk sıcaklığı"),
    ];

    public static string ScopeLabel(string s) => s switch
    {
        Scopes.TelemetryRead => "Telemetri ve uyarılar",
        Scopes.AppsLaunch => "Uygulama başlatma ve pencereler",
        Scopes.MacrosRun => "Makro çalıştırma",
        Scopes.MediaControl => "Medya ve ses",
        Scopes.PowerControl => "Güç (kilitle, uyku, kapat)",
        Scopes.FilesWrite => "PC'ye dosya gönderme",
        Scopes.ClipboardRw => "Pano ve metin girişi",
        Scopes.ScreenView => "Ekran önizleme",
        Scopes.ConfigAlerts => "Eşik kurallarını düzenleme",
        Scopes.Unlock => "Kilit açma (Windows şifresiyle)",
        Scopes.InputControl => "Touchpad (fareyi yönetme)",
        Scopes.PcManage => "İşlem sonlandırma ve Bluetooth",
        Scopes.DiscordUse => "Discord (ses, bildirim ve iletiler)",
        Scopes.ZeloraControl => "Zelora Tune (oyun ve çalışma modu)",
        _ => s,
    };

    public static bool IsSensitive(string s) => s is Scopes.PowerControl or Scopes.ScreenView or Scopes.ClipboardRw or Scopes.Unlock or Scopes.InputControl or Scopes.PcManage or Scopes.DiscordUse;
}
