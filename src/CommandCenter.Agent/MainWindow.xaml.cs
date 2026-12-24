using CommandCenter.Agent.Controls;
using CommandCenter.Agent.Pages;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;

namespace CommandCenter.Agent;

public sealed partial class MainWindow : Window
{
    private static readonly (string Tag, string Icon, string Label, Type Page, bool Footer)[] Sections =
    [
        ("overview", "dashboard", "Genel bakış", typeof(OverviewPage), false),
        ("devices", "devices", "Cihazlar", typeof(DevicesPage), false),
        ("phone", "phone-widgets", "Telefon ekranı", typeof(PhonePage), false),
        ("mirror", "monitor", "Ekran yansıtma", typeof(MirrorPage), false),
        ("apps", "apps", "Uygulamalar ve makrolar", typeof(AppsPage), false),
        ("transfers", "transfer", "Dosya alımı", typeof(TransfersPage), false),
        ("alerts", "alert", "Eşik uyarıları", typeof(AlertsPage), false),
        ("settings", "settings", "Ayarlar", typeof(SettingsPage), true),
    ];

    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1240, 820));
        if (AppWindow.Presenter is OverlappedPresenter op) { op.PreferredMinimumWidth = 560; op.PreferredMinimumHeight = 480; }

        BuildNav();
        Root.ActualThemeChanged += (_, _) => { BuildNav(keepSelection: true); UpdateStatus(); };

        // Kapatma düğmesi uygulamayı tepsiye gizler; çıkış tepsi menüsünden.
        AppWindow.Closing += (s, e) =>
        {
            if (App.Current?.IsExiting == true) return;
            e.Cancel = true;
            s.Hide();
        };

        _statusTimer.Tick += (_, _) => UpdateStatus();
        _statusTimer.Start();
        UpdateStatus();
        Navigate("overview");
    }

    private void BuildNav(bool keepSelection = false)
    {
        var selected = (Nav.SelectedItem as NavigationViewItem)?.Tag as string;
        Nav.MenuItems.Clear();
        Nav.FooterMenuItems.Clear();
        foreach (var s in Sections)
        {
            var item = new NavigationViewItem { Content = s.Label, Tag = s.Tag, Icon = BrandIcon.Element(s.Icon, Root.ActualTheme) };
            ToolTipService.SetToolTip(item, s.Label);
            (s.Footer ? Nav.FooterMenuItems : Nav.MenuItems).Add(item);
        }
        if (keepSelection && selected is not null) Select(selected);
    }

    private void Select(string tag)
    {
        var item = Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);
        if (item is not null && !ReferenceEquals(Nav.SelectedItem, item)) Nav.SelectedItem = item;
    }

    /// <summary>Şu an gösterilen sayfa (snapshot modu için).</summary>
    internal object? CurrentPage => ContentFrame.Content;

    public void Navigate(string tag, bool startPairing = false, string? param = null)
    {
        var s = Sections.First(x => x.Tag == tag);
        if (ContentFrame.CurrentSourcePageType != s.Page || startPairing || param is not null)
            ContentFrame.Navigate(s.Page, startPairing ? "pair" : param, new EntranceNavigationTransitionInfo());
        Select(tag);
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is string tag)
        {
            var s = Sections.First(x => x.Tag == tag);
            if (ContentFrame.CurrentSourcePageType != s.Page)
                ContentFrame.Navigate(s.Page, null, args.RecommendedNavigationTransitionInfo);
        }
    }

    private void OnBackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args)
    {
        if (ContentFrame.CanGoBack) ContentFrame.GoBack();
    }

    private void OnNavigated(object sender, NavigationEventArgs e)
    {
        Nav.IsBackEnabled = ContentFrame.CanGoBack;
        var s = Sections.FirstOrDefault(x => x.Page == e.SourcePageType);
        if (s.Tag is not null) Select(s.Tag);
    }

    private void UpdateStatus()
    {
        var rt = App.Runtime;
        if (rt is null) return;
        var sessions = rt.ConnectedSessions.Count;
        string role, text;
        if (!rt.IsRunning)
        {
            role = rt.StartError is null ? "neutral" : "critical";
            text = rt.StartError is null ? "Sunucu başlatılıyor…" : "Sunucu başlatılamadı";
        }
        else if (rt.ScreenViewers is { Count: > 0 } viewers) { role = "warn"; text = $"Ekran izleniyor: {string.Join(", ", viewers)}"; }
        else if (rt.Alerts.Active.Count > 0) { role = "warn"; text = $"{rt.Alerts.Active.Count} aktif uyarı · port {rt.Config.Port}"; }
        else if (sessions > 0) { role = "ok"; text = $"{sessions} cihaz bağlı · port {rt.Config.Port}"; }
        else { role = "active"; text = $"Hazır · port {rt.Config.Port}"; }
        ServerDot.Fill = ThemeBrushes.Status(Root, role);
        ServerText.Text = text;
    }
}
