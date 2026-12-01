using CommandCenter.Agent.Controls;
using CommandCenter.Agent.Host;
using CommandCenter.Agent.Services;
using CommandCenter.Core.Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace CommandCenter.Agent.Pages;

public sealed partial class OverviewPage : Page
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly MetricTile _cpu = new("cpu", "CPU");
    private readonly MetricTile _gpu = new("gpu", "GPU");
    private readonly MetricTile _ram = new("ram", "RAM");
    private readonly MetricTile _net = new("network", "Ağ");
    private readonly MetricTile _disk = new("disk", "Disk");
    private bool _paused;
    private int _tick;

    private static AgentRuntime Rt => App.Runtime;

    public OverviewPage()
    {
        InitializeComponent();
        foreach (var t in new[] { _cpu, _gpu, _ram, _net, _disk }) { t.Margin = new Thickness(0, 0, 12, 12); Tiles.Children.Add(t); }
        _net.Chart.Maximum = 1;
        _timer.Tick += (_, _) => Refresh();
        ActivityFeed.Changed += OnActivity;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _timer.Start();
        Rt.SessionsChanged += OnSessions;
        Refresh(full: true);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        // Görünmeyen sayfada iş yapılmaz.
        _timer.Stop();
        Rt.SessionsChanged -= OnSessions;
    }

    private void OnSessions() => DispatcherQueue.TryEnqueue(() => RenderConnections());
    private void OnActivity() => DispatcherQueue.TryEnqueue(RenderActivity);

    private void OnPauseClick(object sender, RoutedEventArgs e)
    {
        _paused = PauseButton.IsChecked == true;
        PauseGlyph.Glyph = _paused ? "" : "";
        PauseText.Text = _paused ? "Devam et" : "Duraklat";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PauseButton, _paused ? "Canlı güncellemeyi sürdür" : "Canlı güncellemeyi duraklat");
        Refresh();
    }

    private void Refresh(bool full = false)
    {
        Subtitle.Text = $"{Rt.Config.PcName} · sensör kaynağı: {SourceLabel(Rt.Telemetry.Source)}";
        if (!_paused) RenderTiles();
        RenderFreshness();
        if (full || ++_tick % 5 == 0) { RenderBanners(); RenderConnections(); RenderActivity(); }
    }

    private static string SourceLabel(string s) => s switch
    {
        "service" => "SensorHost servisi",
        "inproc" => "uygulama içi (sınırlı)",
        _ => "temel ölçümler",
    };

    private void RenderFreshness()
    {
        var at = Rt.Telemetry.LatestAt;
        if (at == default) { Freshness.Text = "Sensörler okunuyor…"; return; }
        var age = DateTimeOffset.UtcNow - at;
        Freshness.Text = _paused ? $"Duraklatıldı · son ölçüm {at.ToLocalTime():HH:mm:ss}"
            : age > TimeSpan.FromSeconds(5) ? $"Veri eski · son ölçüm {at.ToLocalTime():HH:mm:ss}"
            : $"Canlı · {at.ToLocalTime():HH:mm:ss}";
    }

    private void RenderTiles()
    {
        var f = Rt.Telemetry.Latest;
        var h = Rt.Telemetry.History;
        var rules = Rt.Alerts.Rules;
        var active = Rt.Alerts.Active.Select(a => a.Metric).ToHashSet();
        double? Thr(string metric) => rules.Where(r => r.Enabled && r.Metric == metric && r.Op.StartsWith('>')).Select(r => (double?)r.Value).DefaultIfEmpty(null).Min();
        (string Role, string Text) State(string metric, double? v, string okText)
        {
            if (active.Contains(metric)) return ("warn", "Eşik aşıldı");
            return v is null ? ("neutral", "Veri yok") : ("ok", okText);
        }

        // CPU
        var cpu = f.Cpu;
        var (cr, ct) = State("cpu.temp", cpu?.Temp ?? cpu?.Load, "Normal");
        _cpu.Update(Format.Pct(cpu?.Load).Replace(" %", ""), "%",
            $"Sıcaklık {Format.Temp(cpu?.Temp)} · {(cpu?.ClockMhz is { } mhz ? $"{mhz / 1000:0.00} GHz" : "— GHz")}", cr, ct);
        _cpu.Chart.Threshold = null;
        _cpu.Chart.SetValues(h.Select(x => x.Cpu?.Load).ToList());

        // GPU (ilk GPU)
        var g = f.Gpu?.FirstOrDefault();
        var (gr, gt) = State("gpu.temp", g?.Temp ?? g?.Load, "Normal");
        _gpu.Update(Format.Pct(g?.Load).Replace(" %", ""), "%",
            g is null ? "GPU algılanmadı" : $"{Format.Temp(g.Temp)} · VRAM {Format.Mb(g.VramUsedMb)} / {Format.Mb(g.VramTotalMb)}", gr, gt);
        _gpu.Chart.SetValues(h.Select(x => x.Gpu?.FirstOrDefault()?.Load).ToList());

        // RAM
        var ramPct = f.Ram is { UsedMb: { } u, TotalMb: > 0 } r ? u / r.TotalMb!.Value * 100 : (double?)null;
        var (rr, rtx) = State("ram.used_pct", ramPct, "Normal");
        _ram.Update(Format.Pct(ramPct).Replace(" %", ""), "%", $"{Format.Mb(f.Ram?.UsedMb)} / {Format.Mb(f.Ram?.TotalMb)}", rr, rtx);
        _ram.Chart.Threshold = Thr("ram.used_pct");
        _ram.Chart.SetValues(h.Select(x => x.Ram is { UsedMb: { } uu, TotalMb: > 0 } rx ? uu / rx.TotalMb!.Value * 100 : (double?)null).ToList());

        // Ağ (toplam)
        double? Sum(TelemetryFrame x, Func<NetMetrics, double?> sel) => x.Net is { Count: > 0 } n ? n.Sum(i => sel(i) ?? 0) : null;
        var rx = Sum(f, n => n.RxBps); var tx = Sum(f, n => n.TxBps);
        var rate = Format.Rate(rx).Split(' ');
        _net.Update(rate[0], rate.Length > 1 ? rate[1] + " indirme" : "", $"Yükleme {Format.Rate(tx)} · {f.Net?.Count ?? 0} arayüz", rx is null ? "neutral" : "active", rx is null ? "Ölçülüyor" : "Aktif");
        _net.Chart.SetValues(h.Select(x => Sum(x, n => n.RxBps)).ToList());

        // Disk (sistem sürücüsü)
        var sys = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:";
        var d = f.Disk?.FirstOrDefault(x => x.Id.Equals(sys, StringComparison.OrdinalIgnoreCase)) ?? f.Disk?.FirstOrDefault();
        var (dr, dt) = State("disk.temp", d?.UsedPct, d?.UsedPct > 90 ? "Dolmak üzere" : "Normal");
        if (d?.UsedPct > 90 && dr == "ok") dr = "warn";
        _disk.Update(Format.Pct(d?.UsedPct).Replace(" %", ""), $"% dolu · {d?.Id}",
            $"Okuma {Format.Rate(d?.ReadBps)} · Yazma {Format.Rate(d?.WriteBps)}", dr, dt);
        _disk.Chart.SetValues(h.Select(x => x.Disk?.FirstOrDefault(y => y.Id == d?.Id)?.WriteBps is { } w ? Math.Min(100, w / 1e6) : (double?)null).ToList());
    }

    private void RenderBanners()
    {
        Banners.Children.Clear();
        if (Rt.StartError is { } err)
            Banners.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Error, Title = "Sunucu başlatılamadı", Message = $"{err} Port {Rt.Config.Port} başka bir uygulama tarafından kullanılıyor olabilir; Ayarlar'dan değiştirin." });

        foreach (var a in Rt.Alerts.Active)
            Banners.Children.Add(new InfoBar
            {
                IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning,
                Title = a.Severity == "critical" ? "Kritik eşik" : "Eşik aşıldı",
                Message = $"{Format.MetricName(a.Metric)} {Format.Metric(a.Metric, a.Value)} (sınır {Format.Metric(a.Metric, a.Threshold)}) · {DateTimeOffset.FromUnixTimeMilliseconds(a.Since).ToLocalTime():HH:mm}'den beri",
            });

        if (Rt.Updates.State == Host.Updates.UpdateState.Ready && Rt.Updates.Prepared?.MsiPath is not null)
        {
            var bar = new InfoBar
            {
                IsOpen = true, IsClosable = true, Severity = InfoBarSeverity.Success,
                Title = $"CommandCenter {Rt.Updates.Prepared.Version} hazır",
                Message = "Yeni sürüm indirildi ve doğrulandı.",
            };
            var btn = new HyperlinkButton { Content = "Güncellemeye git" };
            btn.Click += (_, _) => Frame.Navigate(typeof(SettingsPage), "updates");
            bar.ActionButton = btn;
            Banners.Children.Add(bar);
        }

        if (Rt.Telemetry.LatestAt != default && !Rt.Telemetry.HasCpuTemp)
        {
            var bar = new InfoBar
            {
                IsOpen = true, IsClosable = true, Severity = InfoBarSeverity.Informational,
                Title = "CPU sıcaklığı okunamıyor",
                Message = (Host.Telemetry.SensorSetup.ServiceState(), Host.Telemetry.SensorSetup.PawnIoState()) switch
                {
                    ("missing", _) => "Sıcaklık sensörleri yönetici yetkisi ister. SensorHost servisini kurun.",
                    ("stopped", _) => "Sensör servisi durmuş. Ayarlar → Sıcaklık sensörleri'nden başlatın.",
                    (_, "missing") => "CPU sıcaklığı için PawnIO sürücüsü gerekli. Ayarlar → Sıcaklık sensörleri'nden kurabilirsiniz.",
                    _ => "Sensör servisi çalışıyor ama bu işlemcinin sıcaklık sensörü okunamadı.",
                },
            };
            var btn = new HyperlinkButton { Content = "Nasıl kurulur" };
            btn.Click += (_, _) => (App.Current as App)?.ShowMainWindow();
            btn.Click += (_, _) => Frame.Navigate(typeof(SettingsPage), "sensors");
            bar.ActionButton = btn;
            Banners.Children.Add(bar);
        }
    }

    private void RenderConnections()
    {
        Sessions.Children.Clear();
        var sessions = Rt.ConnectedSessions;
        if (sessions.Count == 0)
        {
            var empty = new StackPanel { Spacing = 8, Padding = new Thickness(0, 4, 0, 4) };
            empty.Children.Add(Ui.Body(Rt.Devices.All.Count == 0 ? "Henüz eşleşmiş cihaz yok." : "Şu an bağlı cihaz yok."));
            var pair = new Button { Content = "Cihaz eşleştir", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            pair.Click += (_, _) => Frame.Navigate(typeof(DevicesPage), "pair");
            empty.Children.Add(pair);
            Sessions.Children.Add(empty);
        }
        else
        {
            Sessions.Children.Add(Ui.List(sessions.Select(s =>
            {
                var badge = new StatusBadge();
                badge.Set(s.Transport == "usb" ? "active" : "ok", Format.Transport(s.Transport));
                return (UIElement)Ui.Row("phone", s.DeviceName, $"{s.Remote} · {Format.Ago(s.Since)} bağlandı", badge);
            })));
        }

        Endpoints.Children.Clear();
        var rows = new List<UIElement>();
        var lanBadge = new StatusBadge();
        lanBadge.Set(Rt.IsRunning ? "ok" : "critical", Rt.IsRunning ? "Dinliyor" : "Kapalı");
        var ips = Rt.Endpoints();
        rows.Add(Ui.Row("wifi-link", "Wi-Fi / LAN", ips.Count == 0 ? "Ağ bağlantısı yok" : string.Join(" · ", ips.Select(i => $"{i.Addr}:{Rt.Config.Port}")), lanBadge));

        var usbBadge = new StatusBadge();
        var adb = Rt.Adb;
        string usbSub;
        if (adb is null) { usbBadge.Set("neutral", "Kapalı"); usbSub = "USB modu ayarlardan kapatılmış"; }
        else if (adb.Status == "missing")
        {
            usbBadge.Set("warn", "adb yok");
            usbSub = "USB bağlantısı için Android Platform Tools gerekli";
            if (Host.Network.AdbBridge.InstallScript() is not null)
            {
                var install = new HyperlinkButton { Content = "ADB'yi indir ve kur" };
                install.Click += async (_, _) => { if (await AdbInstall.ConfirmAndRunAsync(XamlRoot)) { await Rt.RestartAsync(); RenderConnections(); } };
                var trailing = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                trailing.Children.Add(install); trailing.Children.Add(usbBadge);
                rows.Add(Ui.Row("usb", "USB (adb reverse)", usbSub, trailing));
                goto usbDone;
            }
        }
        else
        {
            var reversed = adb.Devices.Count(d => d.Reversed);
            usbBadge.Set(reversed > 0 ? "ok" : "neutral", reversed > 0 ? $"{reversed} cihaz" : "Bekliyor");
            usbSub = adb.Devices.Count == 0 ? "USB hata ayıklama açık bir cihaz takın" :
                string.Join(" · ", adb.Devices.Select(d => d.State == "unauthorized" ? $"{d.Serial}: telefonda izni onaylayın" : $"{d.Serial}: {(d.Reversed ? "yönlendirildi" : d.Error ?? d.State)}"));
        }
        rows.Add(Ui.Row("usb", "USB (adb reverse)", usbSub, usbBadge));
        usbDone:

        var mdnsBadge = new StatusBadge();
        mdnsBadge.Set(Rt.Config.MdnsEnabled ? (Rt.MdnsError is null ? "ok" : "warn") : "neutral", Rt.Config.MdnsEnabled ? (Rt.MdnsError is null ? "Yayında" : "Hata") : "Kapalı");
        rows.Add(Ui.Row("network", "Ağda bulunma (mDNS)", Rt.MdnsError ?? $"{ProtocolInfo.ServiceType} · {Rt.Config.PcName}", mdnsBadge));

        var remoteBadge = new StatusBadge();
        remoteBadge.Set(Rt.Config.AllowRemote ? "warn" : "neutral", Rt.Config.AllowRemote ? "Açık" : "Kapalı");
        rows.Add(Ui.Row("globe", "Uzak erişim (VPN)", Rt.Config.AllowRemote ? "Tailscale / CGNAT ve tanımlı ağlar kabul ediliyor" : "Yalnızca yerel ağ ve USB", remoteBadge));
        Endpoints.Children.Add(Ui.List(rows));
    }

    private void RenderActivity()
    {
        Activity.Children.Clear();
        var items = ActivityFeed.Items.Take(8).ToList();
        if (items.Count == 0) { Activity.Children.Add(Ui.Label("Henüz etkinlik yok.")); return; }
        Activity.Children.Add(Ui.List(items.Select(a =>
        {
            var time = new TextBlock { Text = a.At.ToString("HH:mm:ss"), Style = (Style)Application.Current.Resources["LabelStyle"] };
            return (UIElement)Ui.Row(ActivityFeed.Icon(a.Action), ActivityFeed.Describe(a), a.Detail, time);
        })));
    }
}
