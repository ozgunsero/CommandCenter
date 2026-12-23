using CommandCenter.Agent.Controls;
using CommandCenter.Agent.Host.Network;
using CommandCenter.Agent.Services;
using CommandCenter.PhoneMirror;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace CommandCenter.Agent.Pages;

/// <summary>
/// Telefon seçme ve yansıtmayı başlatma/durdurma. Önce uygulamayla eşleşmiş telefonlar (yalnızca görüntü), altında <see cref="AdbBridge"/>'in
/// bulduğu kablolu telefonlar (görüntü, kontrol, ses, pano).
/// </summary>
public sealed partial class MirrorPage : Page
{
    /// <summary>adb'nin o anki hâli. <paramref name="Status"/>: "off" (ayarlardan kapalı) ya da <see cref="AdbBridge.Status"/>.</summary>
    internal sealed record AdbView(string Status, string? Detail, IReadOnlyList<UsbDevice> Devices)
    {
        public static AdbView Now() => App.Runtime.Adb is { } a ? new(a.Status, a.StatusDetail, a.Devices) : new("off", null, []);
    }

    /// <summary>Eşleşmiş bir telefon. <paramref name="Transport"/> null: şu an bağlı değil.</summary>
    internal sealed record AppPhone(string DeviceId, string Name, string Model, string? OsVersion, string? Transport, bool SharesScreen)
    {
        public static IReadOnlyList<AppPhone> Now() => [.. App.Runtime.Devices.All.Select(d =>
        {
            var s = AppScreen.SessionOf(d.DeviceId);
            return new AppPhone(d.DeviceId, d.Name, d.Model, d.OsVersion, s?.Transport, s?.SharesScreen == true);
        }).OrderBy(p => p.Transport is null).ThenBy(p => p.Name, StringComparer.CurrentCulture)];
    }

    // Ayar değişince AdbBridge yenisiyle değiştiği için olayına abone olunmaz, saniyede bir bakılır.
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string _drawn = "";
    private readonly bool _ready;

    public MirrorPage()
    {
        InitializeComponent();
        var m = App.Runtime.Config.Mirror;
        (ControlSwitch.IsOn, SoundSwitch.IsOn, ClipboardSwitch.IsOn) = (m.Control, m.Sound, m.Clipboard);
        _ready = true;
        _timer.Tick += (_, _) => Refresh();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        PhoneMirrors.Changed += Refresh;
        _timer.Start();
        Refresh();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        PhoneMirrors.Changed -= Refresh;
        _timer.Stop();
    }

    /// <summary>Açık yansıtmalar yeni ayarla kendiliğinden yeniden bağlanır.</summary>
    private void OnSettingToggled(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Runtime.ConfigStore.Update(c => (c.Mirror.Control, c.Mirror.Sound, c.Mirror.Clipboard) = (ControlSwitch.IsOn, SoundSwitch.IsOn, ClipboardSwitch.IsOn));
        foreach (var w in PhoneMirrors.Windows.Where(w => !w.IsApp)) w.Reconnect();
    }

    private void Refresh() => Render(AppPhone.Now(), AdbView.Now());

    /// <summary>Örnek bir durumu çizer ve canlı yenilemeyi durdurur (snapshot modu için).</summary>
    internal void Preview(IReadOnlyList<AppPhone> apps, AdbView view) { _timer.Stop(); Render(apps, view); }

    private void Render(IReadOnlyList<AppPhone> apps, AdbView adb)
    {
        var appPhones = apps.Select(p => (Phone: p, Window: PhoneMirrors.Of(AppScreen.Key(p.DeviceId))?.State)).ToList();
        var phones = adb.Devices.OrderBy(d => Phones.Readiness(d.State)).ThenBy(d => d.Serial, StringComparer.Ordinal)
            .Select(d => (d.Serial, Ready: Phones.Readiness(d.State), Window: PhoneMirrors.Of(d.Serial)?.State,
                Details: Phones.Readiness(d.State) == PhoneReadiness.Ready ? PhoneMirrors.Details(d.Serial) : null)).ToList();
        // Değişmediyse dokunma: satırlar yeniden kurulursa klavye odağı kaybolur.
        var next = $"{adb.Status}|{adb.Detail}|{string.Join(';', phones)}|{string.Join(';', appPhones)}";
        if (next == _drawn) return;
        _drawn = next;

        (AppEmpty.Visibility, AppNote.Visibility) = apps.Count == 0 ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        AppRows.Children.Clear();
        foreach (var (phone, window) in appPhones) AppRows.Children.Add(Row(phone, window));

        var ok = adb.Status == "ok";
        PhonesPanel.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        Problem.IsOpen = !ok;
        Problem.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;   // kapalıyken kenar boşluğu da kalmasın
        (Problem.Severity, Problem.Title, Problem.Message, ProblemButton.Content) = adb.Status switch
        {
            "ok" => (InfoBarSeverity.Informational, "", "", ""),
            "off" => (InfoBarSeverity.Informational, "USB bağlantısı kapalı", "Kablolu telefonları bulmak için Ayarlar → USB'de \"USB bağlantısı\"nı açın.", "USB ayarlarını aç"),
            "missing" when AdbBridge.InstallScript() is not null =>
                (InfoBarSeverity.Informational, MirrorText.Describe(MirrorFailure.AdbMissing).Title, AdbMissing, "ADB'yi indir ve kur"),
            "missing" => (InfoBarSeverity.Informational, MirrorText.Describe(MirrorFailure.AdbMissing).Title, AdbMissing, "USB ayarlarını aç"),
            _ => (InfoBarSeverity.Error, "adb çalışmadı", $"{adb.Detail} 10 saniyede bir yeniden denenir.".TrimStart(), "USB ayarlarını aç"),
        };
        ProblemButton.Tag = adb.Status == "missing" && AdbBridge.InstallScript() is not null ? "install" : "settings";

        Empty.Visibility = phones.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PhoneRows.Children.Clear();
        foreach (var p in phones) PhoneRows.Children.Add(Row(p.Serial, p.Ready, p.Details, p.Window));
    }

    private const string AdbMissing = "Kabloyla yönetmek için Android Platform Tools (adb) gerekir.";

    private static SettingRow Row(AppPhone p, MirrorState? window)
    {
        var (role, status, text) = window switch
        {
            MirrorState.Live => ("ok", "Canlı", null),
            MirrorState.Failed => ("warn", "Gösterilmiyor", null),
            not null => ("active", "Bağlanıyor", null),
            _ when p.Transport is null => ("neutral", "Bağlı değil", "Telefonda CommandCenter'ı açın."),
            _ when !p.SharesScreen => ("neutral", "Güncelleme gerekli", "Telefondaki CommandCenter bu özellikten eski. Telefonda Tümü → Güncelleme'den yenileyin."),
            _ => ("ok", "Hazır", (string?)null),
        };
        var link = p.Transport is null ? "" : AppScreen.LinkText(p.Transport);
        return Row(AppScreen.Key(p.DeviceId), p.Name, role, status, text ?? Join(link, p.Model, p.OsVersion is { Length: > 0 } v ? $"Android {v}" : ""),
            window is not null, p.SharesScreen);
    }

    private static SettingRow Row(string serial, PhoneReadiness ready, PhoneDetails? details, MirrorState? window)
    {
        var link = PhoneMirrors.LinkText(serial);
        var (role, status, text) = (ready, window) switch
        {
            (_, MirrorState.Live) => ("ok", "Canlı", null),
            (_, MirrorState.Failed) => ("warn", "Bağlantı yok", null),
            (_, not null) => ("active", "Bağlanıyor", null),
            (PhoneReadiness.Ready, _) => ("ok", "Hazır", null),
            (PhoneReadiness.Unauthorized, _) => ("warn", "İzin bekleniyor", MirrorText.Describe(MirrorFailure.Unauthorized).Body),
            (PhoneReadiness.Connecting, _) => ("active", "Bağlanıyor", "Telefonun yanıtı bekleniyor."),
            (PhoneReadiness.NotAndroid, _) => ("neutral", "Hazır değil", "Telefon kurtarma ya da önyükleme kipinde. Android'i açın."),
            _ when Phones.Link(serial) == PhoneLink.Wifi => ("neutral", "Yanıt vermiyor", "Telefon aynı Wi-Fi ağında olmalı. Olmazsa kablosuz hata ayıklamayı kapatıp açın."),
            _ => ("neutral", "Yanıt vermiyor", MirrorText.Describe(MirrorFailure.Offline).Body),
        };
        var name = details?.Name ?? serial;
        return Row(serial, name, role, status, text ?? (details is null ? link
            : Join(link, details.Model == name ? "" : details.Model, details.AndroidVersion.Length > 0 ? $"Android {details.AndroidVersion}" : "")),
            window is not null, ready == PhoneReadiness.Ready);
    }

    private static string Join(params string[] parts) => string.Join(" · ", parts.Where(s => s.Length > 0));

    private static SettingRow Row(string serial, string name, string role, string status, string description, bool open, bool ready)
    {
        var badge = new StatusBadge { VerticalAlignment = VerticalAlignment.Center };
        badge.Set(role, status);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(badge);
        if (open)
        {
            actions.Children.Add(Action("Öne getir", $"{name}: pencereyi öne getir", () => PhoneMirrors.Show(serial)));
            actions.Children.Add(Action("Durdur", $"{name}: yansıtmayı durdur", () => PhoneMirrors.Of(serial)?.Close()));
        }
        else if (ready)
        {
            var show = Action("Ekranı göster", $"{name}: ekranı göster", () => PhoneMirrors.Show(serial));
            show.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            actions.Children.Add(show);
        }
        return new SettingRow { Icon = "phone", Header = name, Content = actions, Description = description };
    }

    private static Button Action(string text, string spoken, Action click)
    {
        var b = new Button { Content = text };
        AutomationProperties.SetName(b, spoken);
        b.Click += (_, _) => click();
        return b;
    }

    private void OnAddPhoneClick(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(DevicesPage), "pair");

    private async void OnProblemClick(object sender, RoutedEventArgs e)
    {
        if ((string)ProblemButton.Tag == "settings") { Frame.Navigate(typeof(SettingsPage), "usb"); return; }
        if (await AdbInstall.ConfirmAndRunAsync(XamlRoot)) await App.Runtime.RestartAsync();
    }
}
