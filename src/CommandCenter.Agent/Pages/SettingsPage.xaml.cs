using System.Diagnostics;
using CommandCenter.Agent.Controls;
using CommandCenter.Agent.Host.Network;
using CommandCenter.Agent.Services;
using CommandCenter.Core.Net;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace CommandCenter.Agent.Pages;

public sealed partial class SettingsPage : Page
{
    private bool _loading;

    public SettingsPage() => InitializeComponent();

    private static string? SensorHostPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "CommandCenter.SensorHost.exe"),
            Path.Combine(AppContext.BaseDirectory, "SensorHost", "CommandCenter.SensorHost.exe"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string SensorScript(string exe) =>
        $"sc.exe create CommandCenterSensors binPath= \"\\\"{exe}\\\"\" start= auto DisplayName= \"CommandCenter Sensors\"\r\n" +
        "sc.exe description CommandCenterSensors \"CommandCenter için salt-okunur donanım sensörü servisi\"\r\n" +
        "sc.exe start CommandCenterSensors";

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _loading = true;
        var c = App.Runtime.Config;
        ThemeChoice.SelectedIndex = c.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
        StartMinimized.IsOn = c.StartMinimized;
        PcName.Text = c.PcName;
        Port.Value = c.Port;
        Mdns.IsOn = c.MdnsEnabled;
        AllowRemote.IsOn = c.AllowRemote;
        RemoteWarning.IsOpen = c.AllowRemote;
        ExtraCidrs.Text = string.Join(", ", c.ExtraCidrs);
        UsbEnabled.IsOn = c.UsbEnabled;
        AdbPath.Text = c.AdbPath ?? "";
        CommandSteps.IsOn = c.AllowCommandSteps;
        Identity.Text = $"pc_id {c.PcId}\nSPKI SHA-256 {App.Runtime.CertFingerprint}";
        Version.Text = $"CommandCenter {typeof(App).Assembly.GetName().Version} · protokol v{Core.Protocol.ProtocolInfo.Version} · veri: {App.Runtime.Paths.Root}";
        FirewallHint.Text = $"Windows Güvenlik Duvarı ilk çalıştırmada izin isteyebilir; yalnızca 'Özel ağlar' için izin verin. Şu an dinlenen: 0.0.0.0:{c.Port} ve [::]:{c.Port}.";
        _loading = false;
        RenderStatus();
        if (e.Parameter as string == "sensors") SensorsHeader.StartBringIntoView();
    }

    private void RenderStatus()
    {
        var adb = App.Runtime.Adb;
        AdbStatus.Text = adb is null ? "USB modu kapalı."
            : adb.Status switch
            {
                "missing" => "adb bulunamadı. Platform Tools'u indirip klasörünü seçin.",
                "error" => $"adb hatası: {adb.StatusDetail}",
                _ => $"adb: {adb.AdbPath} · {adb.Devices.Count} cihaz",
            };

        var src = App.Runtime.Telemetry.Source;
        SensorStatus.Text = src switch
        {
            "service" => "SensorHost servisi çalışıyor: tüm sıcaklıklar okunuyor.",
            _ when App.Runtime.Telemetry.HasCpuTemp => "Sıcaklıklar uygulama içinden okunuyor.",
            _ => "Servis kurulu değil: CPU sıcaklığı okunamıyor (yük, RAM, disk, ağ çalışıyor).",
        };
        var exe = SensorHostPath();
        SensorCommands.Text = exe is null
            ? "SensorHost.exe bu klasörde bulunamadı (geliştirme derlemesi). Kurulum paketi Faz 4'te servisi birlikte getirecek."
            : SensorScript(exe);
        InstallSensors.IsEnabled = exe is not null && src != "service";
    }

    private void Save(Action<Core.Config.AgentConfig> f)
    {
        if (_loading) return;
        App.Runtime.ConfigStore.Update(f);
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var theme = ThemeChoice.SelectedIndex switch { 1 => "light", 2 => "dark", _ => "system" };
        Save(c => c.Theme = theme);
        if (App.Current?.Window is { } w) ThemeService.Apply(w, theme);
    }

    private void OnGeneralToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var restartNeeded = (ReferenceEquals(sender, Mdns) && Mdns.IsOn != App.Runtime.Config.MdnsEnabled) || (ReferenceEquals(sender, UsbEnabled) && UsbEnabled.IsOn != App.Runtime.Config.UsbEnabled);
        Save(c =>
        {
            c.StartMinimized = StartMinimized.IsOn;
            c.MdnsEnabled = Mdns.IsOn;
            c.AllowRemote = AllowRemote.IsOn;
            c.UsbEnabled = UsbEnabled.IsOn;
        });
        RemoteWarning.IsOpen = AllowRemote.IsOn;
        if (restartNeeded) _ = RestartAsync();
    }

    private void OnPcNameLostFocus(object sender, RoutedEventArgs e)
    {
        var name = PcName.Text.Trim();
        if (name.Length == 0 || name == App.Runtime.Config.PcName) { PcName.Text = App.Runtime.Config.PcName; return; }
        Save(c => c.PcName = name);
        _ = RestartAsync(); // mDNS yayınındaki ad güncellenir
    }

    private async void OnCidrsLostFocus(object sender, RoutedEventArgs e)
    {
        var items = ExtraCidrs.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var bad = items.Where(i => !AddressFilter.TryParseCidr(i, out _)).ToList();
        if (bad.Count > 0) { await Ui.InfoAsync(XamlRoot, "Geçersiz ağ", $"Şunlar CIDR biçiminde değil: {string.Join(", ", bad)}"); return; }
        Save(c => c.ExtraCidrs = items);
    }

    private async void OnApplyPort(object sender, RoutedEventArgs e)
    {
        var port = (int)Port.Value;
        if (port == App.Runtime.Config.Port) return;
        if (!await Ui.ConfirmAsync(XamlRoot, "Port değiştirilsin mi?", "Bağlı cihazların bağlantısı kopar. Eşleşmiş cihazlar yeni portu mDNS ile ya da 'adres güncelleme' QR'ı ile öğrenir.", "Değiştir", destructive: false)) { Port.Value = App.Runtime.Config.Port; return; }
        Save(c => c.Port = port);
        await RestartAsync();
    }

    private async Task RestartAsync()
    {
        await App.Runtime.RestartAsync();
        RenderStatus();
        if (App.Runtime.StartError is { } err) await Ui.InfoAsync(XamlRoot, "Sunucu başlatılamadı", err);
    }

    private void OnAdbLostFocus(object sender, RoutedEventArgs e)
    {
        var p = AdbPath.Text.Trim();
        Save(c => c.AdbPath = p.Length == 0 ? null : p);
    }

    private async void OnBrowseAdb(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".exe");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current!.MainHwnd);
        if (await picker.PickSingleFileAsync() is not { } f) return;
        AdbPath.Text = f.Path;
        Save(c => c.AdbPath = f.Path);
        await RestartAsync();
    }

    private async void OnAdbRetry(object sender, RoutedEventArgs e)
    {
        if (App.Runtime.Adb is { } adb) await adb.RetryAsync();
        RenderStatus();
    }

    private async void OnInstallSensors(object sender, RoutedEventArgs e)
    {
        var exe = SensorHostPath();
        if (exe is null) return;
        if (!await Ui.ConfirmAsync(XamlRoot, "SensorHost servisi kurulsun mu?",
                "Windows yönetici onayı isteyecek. Servis yalnızca sensör okur, ağa açılmaz ve komut kabul etmez. Kaldırmak için: sc.exe delete CommandCenterSensors", "Kur", destructive: false))
            return;
        var script = SensorScript(exe).Replace("\r\n", "; ");
        try
        {
            using var p = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -Command \"{script.Replace("\"", "\\\"")}\"") { UseShellExecute = true, Verb = "runas" });
            if (p is not null) await p.WaitForExitAsync();
        }
        catch (System.ComponentModel.Win32Exception) { /* kullanıcı UAC'yi reddetti */ }
        await Task.Delay(3000);
        RenderStatus();
    }

    private void OnCopySensorCommands(object sender, RoutedEventArgs e)
    {
        var pkg = new DataPackage();
        pkg.SetText(SensorCommands.Text);
        Clipboard.SetContent(pkg);
    }

    private void OnCommandStepsToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Save(c => c.AllowCommandSteps = CommandSteps.IsOn);
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(App.Runtime.Paths.Logs);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{App.Runtime.Paths.Logs}\"") { UseShellExecute = true })?.Dispose();
    }

    private async void OnResetIdentity(object sender, RoutedEventArgs e)
    {
        if (!await Ui.ConfirmAsync(XamlRoot, "PC kimliği sıfırlansın mı?",
                "Yeni bir TLS sertifikası oluşturulur ve eşleşmiş tüm cihazların erişimi kaldırılır. Her cihazı yeniden QR ile eşleştirmeniz gerekir. Bu işlem geri alınamaz.", "Sıfırla"))
            return;
        await App.Runtime.ResetIdentityAsync();
        Identity.Text = $"pc_id {App.Runtime.Config.PcId}\nSPKI SHA-256 {App.Runtime.CertFingerprint}";
    }
}
