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

    private static string _lastTab = "general";

    public SettingsPage()
    {
        InitializeComponent();
        ApplyTabIcons();
        // SelectorBar seçimi ancak yüklendikten sonra kalıcı olur; gidiş parametresindeki sekme burada uygulanır.
        Loaded += (_, _) => SelectTab(_lastTab);
        ActualThemeChanged += (_, _) => ApplyTabIcons();
    }

    private void ApplyTabIcons()
    {
        foreach (var (item, icon) in new[] { (TabGeneral, "settings"), (TabNetwork, "network"), (TabUsb, "usb"), (TabSensors, "temperature"), (TabServices, "cat-services"), (TabUpdates, "restart"), (TabSecurity, "shield") })
            item.Icon = BrandIcon.Element(icon, ActualTheme);
    }

    private void SelectTab(string tag)
    {
        var item = Tabs.Items.FirstOrDefault(i => (string)i.Tag == tag) ?? TabGeneral;
        ShowPanel((string)item.Tag);
        if (Tabs.SelectedItem != item) Tabs.SelectedItem = item;
    }

    private void OnTabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string tag) ShowPanel(tag);
    }

    private void ShowPanel(string tag)
    {
        _lastTab = tag;
        foreach (var (panel, key) in new (FrameworkElement, string)[] { (PanelGeneral, "general"), (PanelNetwork, "network"), (PanelUsb, "usb"), (PanelSensors, "sensors"), (PanelServices, "services"), (PanelUpdates, "updates"), (PanelSecurity, "security") })
            panel.Visibility = key == tag ? Visibility.Visible : Visibility.Collapsed;
        WatchQuotas(tag == "services");
        Scroller.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void OnGoUpdates(object sender, RoutedEventArgs e) => SelectTab("updates");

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
        if (PaletteChoice.Items.Count == 0)
            foreach (var p in ThemePalettes.All) PaletteChoice.Items.Add(PaletteItem(p));
        PaletteChoice.SelectedIndex = Math.Max(0, ThemePalettes.All.ToList().FindIndex(p => p.Id == c.Palette));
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
        RemoteUnlock.IsOn = c.RemoteUnlock;
        BootUnlock.IsOn = c.BootUnlock;
        RenderUnlock();
        Identity.Text = $"pc_id {c.PcId}\nSPKI SHA-256 {App.Runtime.CertFingerprint}";
        AboutRow.Description = $"Sürüm {typeof(App).Assembly.GetName().Version?.ToString(3)} · protokol v{Core.Protocol.ProtocolInfo.Version} · veri klasörü: {App.Runtime.Paths.Root}";
        PortRow.Description = $"Şu an {c.Port} dinleniyor. Güvenlik duvarı sorarsa yalnızca 'Özel ağlar'a izin verin.";
        AutoUpdate.IsOn = c.AutoUpdateCheck;
        UpdateRepo.Text = c.UpdateRepo;
        _loading = false;
        RenderStatus();
        RenderUpdates();
        App.Runtime.Updates.Changed += OnUpdatesChanged;
        DiscordId.Text = App.Runtime.Discord.ClientId ?? "";
        RenderDiscord();
        App.Runtime.Discord.Changed += OnDiscordChanged;
        SelectTab(e.Parameter as string is { Length: > 0 } tab ? tab : _lastTab);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        App.Runtime.Updates.Changed -= OnUpdatesChanged;
        App.Runtime.Discord.Changed -= OnDiscordChanged;
        _quotaTimer?.Stop();
    }

    // ── Hizmetler ─────────────────────────────────────────────────────
    private DispatcherTimer? _quotaTimer;

    private void OnDiscordChanged() => DispatcherQueue.TryEnqueue(RenderDiscord);

    private void RenderDiscord()
    {
        var d = App.Runtime.Discord;
        var (role, text) = d.Status switch
        {
            "ready" => ("ok", $"Bağlı · {d.User}"),
            "waiting" => ("active", d.StatusMessage!),
            "refused" or "error" => ("warn", d.StatusMessage!),
            "not_running" => ("neutral", $"{d.StatusMessage} Açılınca kendiliğinden bağlanır."),
            _ => ("neutral", "Ayarlanmadı"),
        };
        DiscordBadge.Set(role, text);
        DiscordRetry.IsEnabled = d.Configured && d.Status is not ("ready" or "waiting");
        DiscordForget.IsEnabled = d.Configured;
    }

    private async void OnDiscordSave(object sender, RoutedEventArgs e)
    {
        var id = DiscordId.Text.Trim();
        var secret = DiscordSecret.Password.Trim();
        if (id.Length < 17 || !id.All(char.IsAsciiDigit)) { await Ui.InfoAsync(XamlRoot, "Client ID geçersiz", "Client ID yalnızca rakamlardan oluşur ve en az 17 hanelidir."); return; }
        if (secret.Length < 20) { await Ui.InfoAsync(XamlRoot, "Client Secret eksik", "Geliştirici Portalı'nda OAuth2 sayfasındaki Reset Secret ile alınan anahtarı yapıştırın."); return; }
        App.Runtime.Discord.Configure(id, secret);
        DiscordSecret.Password = "";
        RenderDiscord();
    }

    private void OnDiscordRetry(object sender, RoutedEventArgs e) => App.Runtime.Discord.Restart();

    private async void OnDiscordForget(object sender, RoutedEventArgs e)
    {
        if (!await Ui.ConfirmAsync(XamlRoot, "Discord bağlantısı kaldırılsın mı?", "Uygulama kaydı ve oturum bu PC'den silinir; telefondaki Discord widget'ları çalışmaz. Yeniden bağlanmak için Client Secret gerekir.", "Kaldır")) return;
        App.Runtime.Discord.Forget();
        DiscordId.Text = "";
        RenderDiscord();
    }

    /// <summary>Kotalar yalnızca bu sekme açıkken okunur.</summary>
    private void WatchQuotas(bool on)
    {
        _quotaTimer?.Stop();
        if (!on) return;
        if (_quotaTimer is null)
        {
            _quotaTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _quotaTimer.Tick += (_, _) => RenderQuotas();
        }
        if (_quotaMoves.Count == 0) AddQuotaMoves();
        RenderQuotas();
        _quotaTimer.Start();
    }

    private readonly Dictionary<string, (Button Up, Button Down)> _quotaMoves = [];

    private SettingRow QuotaRow(string id) => id switch { "claude" => ClaudeRow, "codex" => CodexRow, _ => AntigravityRow };

    private void AddQuotaMoves()
    {
        foreach (var (id, name, tools) in new[] { ("claude", "Claude", ClaudeTools), ("codex", "Codex", CodexTools), ("antigravity", "Antigravity", AntigravityTools) })
        {
            var up = Ui.IconButton("\uE74A", $"{name}: yukarı taşı", (_, _) => MoveQuota(id, -1));
            var down = Ui.IconButton("\uE74B", $"{name}: aşağı taşı", (_, _) => MoveQuota(id, 1));
            tools.Children.Add(up);
            tools.Children.Add(down);
            _quotaMoves[id] = (up, down);
        }
    }

    /// <summary>Son satırın "yukarı taşı" düğmesine basar ve listeyi görünür yapar (snapshot modu için).</summary>
    public void MoveQuotaForSnapshot()
    {
        var up = _quotaMoves.Values.First(x => x.Up.IsEnabled && !x.Down.IsEnabled).Up;
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(up)).Invoke();
        Scroller.UpdateLayout();
        Scroller.ChangeView(null, Scroller.ScrollableHeight, null, disableAnimation: true);
    }

    private void MoveQuota(string id, int by)
    {
        var ids = App.Runtime.Quotas.State(new Core.Protocol.QuotaGet()).Providers.Select(p => p.Id).ToList();
        var from = ids.IndexOf(id);
        var to = from + by;
        if (from < 0 || to < 0 || to >= ids.Count) return;
        (ids[from], ids[to]) = (ids[to], ids[from]);
        App.Runtime.ConfigStore.Update(c => c.QuotaOrder = ids);
        RenderQuotas();
        // Klavyeyle taşırken odak satırla birlikte gider.
        var (up, down) = _quotaMoves[id];
        var pressed = by < 0 ? up : down;
        QuotaRows.UpdateLayout();
        (pressed.IsEnabled ? pressed : by < 0 ? down : up).Focus(FocusState.Programmatic);
    }

    private void RenderQuotas()
    {
        var providers = App.Runtime.Quotas.State(new Core.Protocol.QuotaGet()).Providers;
        for (var i = 0; i < providers.Count; i++)
        {
            var row = QuotaRow(providers[i].Id);
            if (QuotaRows.Children.IndexOf(row) != i)
            {
                QuotaRows.Children.Remove(row);
                QuotaRows.Children.Insert(i, row);
            }
            var (up, down) = _quotaMoves[providers[i].Id];
            (up.IsEnabled, down.IsEnabled) = (i > 0, i < providers.Count - 1);
        }
        foreach (var p in providers)
        {
            var badge = p.Id switch { "claude" => ClaudeBadge, "codex" => CodexBadge, _ => AntigravityBadge };
            var (role, text) = p.Status switch
            {
                "ok" => ("ok", string.Join(" · ", p.Limits.Select(l => $"{l.Label} %{l.UsedPct:0}"))),
                "loading" => ("active", "Okunuyor…"),
                "missing" => ("neutral", p.Message!),
                _ => ("warn", p.Message ?? "Okunamadı."),
            };
            badge.Set(role, text);
        }
    }

    private async void OnClaudeLogin(object sender, RoutedEventArgs e)
    {
        if (Host.Services.QuotaService.ClaudeCli() is not { } exe) { await Ui.InfoAsync(XamlRoot, "Claude Code bulunamadı", "Claude Code'u kurduktan sonra yeniden deneyin."); return; }
        try
        {
            // Oturumu Claude Code'un kendi penceresi açar; CommandCenter hesabı ve anahtarı görmez.
            using var p = Process.Start(new ProcessStartInfo(exe, "auth login") { UseShellExecute = true });
            if (p is not null) await p.WaitForExitAsync();
            App.Runtime.Quotas.State(new Core.Protocol.QuotaGet("claude", Refresh: true));
        }
        catch (System.ComponentModel.Win32Exception ex) { await Ui.InfoAsync(XamlRoot, "Claude Code başlatılamadı", ex.Message); }
    }

    private void OnUpdatesChanged() => DispatcherQueue.TryEnqueue(RenderUpdates);

    private void RenderUpdates()
    {
        var u = App.Runtime.Updates;
        var latest = u.Latest?.Version.ToString();
        UpdateStatus.Text = u.State switch
        {
            Host.Updates.UpdateState.NoToken => "Güncelleme denetimi için GitHub token'ı gerekli",
            Host.Updates.UpdateState.Checking => "Denetleniyor…",
            Host.Updates.UpdateState.Downloading => $"{latest} indiriliyor…",
            Host.Updates.UpdateState.Ready => $"{latest} kurulmaya hazır",
            Host.Updates.UpdateState.Available => $"{latest} yayımlandı",
            Host.Updates.UpdateState.UpToDate => "Güncel",
            Host.Updates.UpdateState.Error => "Denetlenemedi",
            _ => "Henüz denetlenmedi",
        };
        var lines = new List<string> { $"Kurulu sürüm: {u.Current}" };
        if (latest is not null) lines.Add($"GitHub'daki son sürüm: {latest}");
        if (u.CheckedAt is { } at) lines.Add($"Son denetim: {at.ToLocalTime():d MMM HH:mm}");
        if (u.AndroidUpdate() is { } a) lines.Add($"Telefonlara sunulan APK: {a.Version}");
        if (u.Error is { } err) lines.Add($"Hata: {err}");
        UpdateDetail.Text = string.Join(" · ", lines);
        UpdateProgress.Visibility = u.State == Host.Updates.UpdateState.Downloading ? Visibility.Visible : Visibility.Collapsed;
        UpdateProgress.Value = u.DownloadProgress;
        InstallUpdate.Visibility = u.State == Host.Updates.UpdateState.Ready && u.Prepared?.MsiPath is not null ? Visibility.Visible : Visibility.Collapsed;
        CheckUpdates.IsEnabled = u.HasToken && u.State is not (Host.Updates.UpdateState.Checking or Host.Updates.UpdateState.Downloading);
        TokenRow.Description = u.HasToken ? "Kayıtlı · bu PC'de DPAPI ile şifreli" : "Kayıtlı değil · private depo için gerekli";
        ClearToken.IsEnabled = u.HasToken;
    }

    private async void OnCheckUpdates(object sender, RoutedEventArgs e) => await App.Runtime.Updates.CheckAsync(download: true);

    private async void OnInstallUpdate(object sender, RoutedEventArgs e)
    {
        var v = App.Runtime.Updates.Prepared?.Version.ToString();
        if (!await Ui.ConfirmAsync(XamlRoot, $"CommandCenter {v} kurulsun mu?",
                "Windows yönetici onayı isteyecek. Kurulum sırasında CommandCenter kapanır, bağlı telefonların bağlantısı kısa süre kesilir ve kurulum bitince uygulama yeniden açılır.", "Kur", destructive: false))
            return;
        if (App.Runtime.Updates.LaunchPcInstaller()) await App.Current!.ExitAsync();
        else await Ui.InfoAsync(XamlRoot, "Kurulum başlatılamadı", "İndirilen kurulum dosyası bulunamadı. 'Şimdi denetle' ile yeniden indirin.");
    }

    private void OnAutoUpdateToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Save(c => c.AutoUpdateCheck = AutoUpdate.IsOn);
    }

    private void OnRepoLostFocus(object sender, RoutedEventArgs e)
    {
        var repo = UpdateRepo.Text.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(repo, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")) { UpdateRepo.Text = App.Runtime.Config.UpdateRepo; return; }
        Save(c => c.UpdateRepo = repo);
    }

    private async void OnSaveToken(object sender, RoutedEventArgs e)
    {
        var token = TokenBox.Password.Trim();
        if (token.Length < 20) { await Ui.InfoAsync(XamlRoot, "Geçersiz token", "GitHub token'ı genellikle 'github_pat_' ile başlar ve 40 karakterden uzundur."); return; }
        App.Runtime.Updates.SetToken(token);
        TokenBox.Password = "";
        await App.Runtime.Updates.CheckAsync(download: true);
    }

    private void OnClearToken(object sender, RoutedEventArgs e)
    {
        App.Runtime.Updates.SetToken(null);
        RenderUpdates();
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

        var (usbRole, usbText) = adb is null ? ("neutral", "Kapalı")
            : adb.Status switch { "missing" => ("warn", "adb bulunamadı"), "error" => ("warn", "Hata"), _ => adb.Devices.Count > 0 ? ("ok", "Telefon bağlı") : ("active", "Hazır") };
        UsbBadge.Set(usbRole, usbText);

        InstallAdb.Visibility = Host.Network.AdbBridge.Locate(App.Runtime.Config.AdbPath) is null && Host.Network.AdbBridge.InstallScript() is not null
            ? Visibility.Visible : Visibility.Collapsed;

        var src = App.Runtime.Telemetry.Source;
        var (sRole, sBadge, sText) = src switch
        {
            "service" => ("ok", "Çalışıyor", "Sensör servisi çalışıyor; CPU, GPU ve disk sıcaklıkları okunuyor."),
            _ when App.Runtime.Telemetry.HasCpuTemp => ("active", "Uygulama içinden", "Sıcaklıklar uygulama içinden okunuyor."),
            _ => ("warn", "Sınırlı", "Sıcaklıklar okunamıyor. Yük, RAM, disk ve ağ değerleri çalışıyor; sıcaklıklar için aşağıdaki bileşenleri kurun."),
        };
        SensorBadge.Set(sRole, sBadge);
        SensorStatus.Text = sText;
        var exe = SensorHostPath();
        SensorCommands.Text = exe is null
            ? "SensorHost.exe bu klasörde bulunamadı (geliştirme derlemesi). Kurulum paketi Faz 4'te servisi birlikte getirecek."
            : SensorScript(exe);
        var svc = Host.Telemetry.SensorSetup.ServiceState();
        var pawn = Host.Telemetry.SensorSetup.PawnIoState();
        ServiceRow.Description = svc switch { "running" => "Çalışıyor · yalnızca sensör okur, komut kabul etmez", "stopped" => "Durmuş", _ => "Kurulu değil · kurulum yönetici onayı ister" };
        PawnRow.Description = pawn == "missing"
            ? "Yüklü değil · AMD/Intel CPU sıcaklıkları için gerekli"
            : "Yüklü";
        StartSensors.Visibility = svc == "stopped" ? Visibility.Visible : Visibility.Collapsed;
        InstallPawn.Visibility = pawn == "missing" ? Visibility.Visible : Visibility.Collapsed;
        InstallSensors.Visibility = svc == "missing" ? Visibility.Visible : Visibility.Collapsed;
        InstallSensors.IsEnabled = exe is not null && src != "service";
        if (svc != "missing")
            SensorCommands.Text = pawn == "missing" ? "winget install --id namazso.PawnIO -e\r\nsc.exe stop CommandCenterSensors\r\nsc.exe start CommandCenterSensors" : "sc.exe start CommandCenterSensors";
    }

    private void Save(Action<Core.Config.AgentConfig> f)
    {
        if (_loading) return;
        App.Runtime.ConfigStore.Update(f);
    }

    private void OnPaletteChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PaletteChoice.SelectedIndex < 0) return;
        var id = ThemePalettes.All[PaletteChoice.SelectedIndex].Id;
        Save(c => c.Palette = id);
        if (App.Current?.Window is { } w) ThemeService.Apply(w, App.Runtime.Config.Theme);
    }

    /// <summary>Seçicide tema adı ve o anki gündüz/gece çeşidinin iki rengi.</summary>
    private FrameworkElement PaletteItem(ThemePalettes.Palette p)
    {
        var dark = ActualTheme == ElementTheme.Dark;
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var dots = new Grid { Width = 26, Height = 18, VerticalAlignment = VerticalAlignment.Center };
        dots.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, Fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(dark ? p.DarkPrimary : p.LightPrimary) });
        dots.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 10, Height = 10, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(dark ? p.DarkAccent : p.LightAccent) });
        sp.Children.Add(dots);
        sp.Children.Add(new TextBlock { Text = p.Name, VerticalAlignment = VerticalAlignment.Center });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(sp, p.Name);
        return sp;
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

    private async void OnInstallAdb(object sender, RoutedEventArgs e)
    {
        if (!await AdbInstall.ConfirmAndRunAsync(XamlRoot)) return;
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

    private async void OnStartSensors(object sender, RoutedEventArgs e)
    {
        StartSensors.IsEnabled = false;
        var ok = await Host.Telemetry.SensorSetup.StartServiceAsync();
        StartSensors.IsEnabled = true;
        if (!ok) await Ui.InfoAsync(XamlRoot, "Servis başlatılamadı", "Yönetici onayı verilmedi ya da servis başlarken hata oluştu. Olay Görüntüleyicisi → Uygulama günlüğünde 'CommandCenter.SensorHost' kayıtlarına bakın.");
        await Task.Delay(1500);
        RenderStatus();
    }

    private async void OnInstallPawn(object sender, RoutedEventArgs e)
    {
        if (!await Ui.ConfirmAsync(XamlRoot, "PawnIO sürücüsü kurulsun mu?",
                (Host.Telemetry.SensorSetup.BundledSetup() is not null
                    ? "CPU sıcaklıklarını okumak için LibreHardwareMonitor'ün kullandığı imzalı PawnIO sürücüsü (2.2.0, namazso) kurulumla gelen resmi dosyadan kurulacak. Windows yönetici onayı isteyecek. "
                    : "CPU sıcaklıklarını okumak için PawnIO sürücüsü resmi winget paketinden (namazso.PawnIO) kurulacak. Windows yönetici onayı isteyecek; winget ilk kullanımda kaynak koşullarını kabul etmenizi isteyebilir. ") +
                "Kaldırmak için: winget uninstall namazso.PawnIO", "Kur", destructive: false))
            return;
        InstallPawn.IsEnabled = false;
        await Host.Telemetry.SensorSetup.InstallPawnIoAsync();
        InstallPawn.IsEnabled = true;
        await Task.Delay(2000);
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

    private void OnRemoteUnlockToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Save(c => c.RemoteUnlock = RemoteUnlock.IsOn);
        RenderUnlock();
    }

    private void OnBootUnlockToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Save(c => c.BootUnlock = BootUnlock.IsOn);
        RenderUnlock();
    }

    private void RenderUnlock()
    {
        var u = App.Runtime.Unlock;
        UnlockStatus.Text = !Host.Desktop.RemoteUnlock.ProviderInstalled
            ? "Kilit ekranı bileşeni bu kurulumda yok. CommandCenter'ı kurulum paketiyle (MSI) yeniden kurduğunuzda gelir."
            : !RemoteUnlock.IsOn ? "Kapalı. Açıldığında kilit ekranında yalnızca telefondan istek geldiğinde bir giriş seçeneği belirir; Windows'un kendi şifre ve PIN girişi aynen kalır."
            : u.ServerError ?? "Hazır. Şifre bu PC'de saklanmaz; yalnızca kilit açma anında kilit ekranına iletilir. Hatalı denemeler sınırlanır ve denetim günlüğüne yazılır.";

        BootUnlock.IsEnabled = RemoteUnlock.IsOn;
        var service = LogonServiceState();
        BootUnlockStatus.Text = !RemoteUnlock.IsOn ? "Önce 'Telefondan kilit açma'yı açın."
            : service is null ? "Oturum açma hizmeti bu kurulumda yok. CommandCenter'ı kurulum paketiyle (MSI) yeniden kurduğunuzda gelir."
            : !BootUnlock.IsOn ? "Kapalı. Bilgisayar açıldıktan sonraki ilk girişi PC'de kendiniz yaparsınız."
            : App.Runtime.LogonRegistrationError
              ?? (service == System.ServiceProcess.ServiceControllerStatus.Running
                  ? $"Hazır. Açılış ekranında hizmet {Host.Logon.LogonRegistry.PortFor(App.Runtime.Config.Port)} portunu yalnızca 'Kilit açma' izinli telefonlarınız için dinler; oturum açılınca kapanır. Uzaktan (Tailscale) giriş için Tailscale'de 'Run unattended' açık olmalı."
                  : $"Oturum açma hizmeti çalışmıyor ({service}). Hizmetler'den 'CommandCenter Logon'u başlatın ya da CommandCenter'ı yeniden kurun.");
    }

    /// <summary>CommandCenterLogon hizmetinin durumu; kurulu değilse null.</summary>
    private static System.ServiceProcess.ServiceControllerStatus? LogonServiceState()
    {
        try { using var sc = new System.ServiceProcess.ServiceController("CommandCenterLogon"); return sc.Status; }
        catch (InvalidOperationException) { return null; }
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
