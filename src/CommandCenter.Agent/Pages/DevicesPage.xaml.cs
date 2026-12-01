using CommandCenter.Agent.Controls;
using CommandCenter.Agent.Services;
using CommandCenter.Core.Devices;
using CommandCenter.Core.Pairing;
using CommandCenter.Core.Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace CommandCenter.Agent.Pages;

public sealed partial class DevicesPage : Page
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private PairingTicket? _ticket;
    private bool _endpointMode;

    public DevicesPage()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Tick();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        App.Runtime.Devices.Changed += OnDevicesChanged;
        App.Runtime.SessionsChanged += OnDevicesChanged;
        App.Runtime.Pairing.TicketChanged += OnTicketChanged;
        RenderDevices();
        if (e.Parameter as string == "pair") _ = OpenPairingAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        App.Runtime.Devices.Changed -= OnDevicesChanged;
        App.Runtime.SessionsChanged -= OnDevicesChanged;
        App.Runtime.Pairing.TicketChanged -= OnTicketChanged;
        _timer.Stop();
        // Sayfadan çıkınca eşleştirme penceresi kapanır (QR görünmüyorsa geçerli olmamalı).
        if (_ticket is not null) App.Runtime.Pairing.Close();
    }

    private void OnDevicesChanged() => DispatcherQueue.TryEnqueue(RenderDevices);

    private void OnTicketChanged(PairingTicket? t) => DispatcherQueue.TryEnqueue(() =>
    {
        if (t is null && _ticket is not null && !_endpointMode)
        {
            // Token kullanıldı (onay bekleniyor) veya süresi doldu.
            _ticket = null;
            QrImage.Source = null;
            PairTitle.Text = "Kod kullanıldı — onay penceresini kontrol edin";
            ExpiryText.Text = "Yeni bir cihaz için 'Yeni kod'a basın.";
            ExpiryBar.Value = 0;
            _timer.Stop();
        }
    });

    private async void OnPairClick(object sender, RoutedEventArgs e) => await OpenPairingAsync();
    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await OpenPairingAsync();

    private async Task OpenPairingAsync()
    {
        if (!App.Runtime.IsRunning)
        {
            await Ui.InfoAsync(XamlRoot, "Sunucu çalışmıyor", App.Runtime.StartError ?? "Sunucu henüz başlamadı.");
            return;
        }
        _endpointMode = false;
        _ticket = App.Runtime.OpenPairing();
        PairPanel.Visibility = Visibility.Visible;
        PairTitle.Text = "Telefonla tarayın";
        EndpointButton.Content = "Yalnızca adres güncelleme QR'ı";
        HostsText.Text = $"{string.Join("  ", _ticket.Hosts.Select(h => $"{h}:{_ticket.Port}"))}\nPC: {App.Runtime.Config.PcName} · parmak izi {App.Runtime.CertFingerprint[..12]}…";
        QrImage.Source = await QrService.RenderAsync(_ticket.Uri);
        _timer.Start();
        Tick();
        QrImage.Focus(FocusState.Programmatic);
    }

    private async void OnEndpointClick(object sender, RoutedEventArgs e)
    {
        if (_endpointMode) { await OpenPairingAsync(); return; }
        App.Runtime.Pairing.Close();
        _ticket = null;
        _endpointMode = true;
        _timer.Stop();
        PairTitle.Text = "Adres güncelleme";
        ExpiryText.Text = "Bu kod eşleştirme yapmaz; zaten eşleşmiş bir telefonun PC adresini günceller (mDNS çalışmayan ağlar için).";
        ExpiryBar.Value = 0;
        EndpointButton.Content = "Eşleştirme QR'ına dön";
        QrImage.Source = await QrService.RenderAsync(App.Runtime.EndpointUri());
    }

    private void OnClosePairClick(object sender, RoutedEventArgs e)
    {
        App.Runtime.Pairing.Close();
        _ticket = null;
        _timer.Stop();
        PairPanel.Visibility = Visibility.Collapsed;
        PairButton.Focus(FocusState.Programmatic);
    }

    private void Tick()
    {
        if (_ticket is null) return;
        var left = _ticket.ExpiresAt - DateTimeOffset.UtcNow;
        if (left <= TimeSpan.Zero)
        {
            _ = OpenPairingAsync(); // süresi dolan kod otomatik yenilenir
            return;
        }
        ExpiryBar.Value = left.TotalSeconds;
        ExpiryText.Text = $"Kalan süre: {(int)left.TotalMinutes}:{left.Seconds:00}";
    }

    private void RenderDevices()
    {
        DeviceList.Children.Clear();
        var devices = App.Runtime.Devices.All;
        var online = App.Runtime.ConnectedSessions.Select(s => s.DeviceId).ToHashSet();
        if (devices.Count == 0)
        {
            DeviceList.Children.Add(Ui.Label("Henüz eşleşmiş cihaz yok. 'Yeni cihaz eşleştir' ile başlayın."));
            return;
        }
        DeviceList.Children.Add(Ui.List(devices.Select(d => (UIElement)DeviceRow(d, online.Contains(d.DeviceId)))));
    }

    private Grid DeviceRow(DeviceRecord d, bool isOnline)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var badge = new StatusBadge();
        badge.Set(isOnline ? "ok" : "neutral", isOnline ? $"Bağlı · {Format.Transport(d.LastTransport)}" : "Çevrimdışı");
        actions.Children.Add(badge);

        var scopes = new Button { Content = "İzinler" };
        scopes.Click += async (_, _) => await EditScopesAsync(d);
        actions.Children.Add(scopes);
        var revoke = new Button { Content = "Kaldır" };
        revoke.Click += async (_, _) =>
        {
            if (await Ui.ConfirmAsync(XamlRoot, $"{d.Name} kaldırılsın mı?",
                    "Cihazın bu PC'ye erişimi hemen kesilir ve açık bağlantısı kapatılır. Yeniden kullanmak için tekrar eşleştirmeniz gerekir.", "Kaldır"))
                App.Runtime.Devices.Revoke(d.DeviceId);
        };
        actions.Children.Add(revoke);

        var sensitive = d.Scopes.Where(Format.IsSensitive).Select(Format.ScopeLabel).ToList();
        var sub = $"{d.Model} · son görülme {Format.Ago(d.LastSeenAt)} · {d.Scopes.Count} izin" + (sensitive.Count > 0 ? $" · hassas: {string.Join(", ", sensitive)}" : "");
        return Ui.Row("phone", d.Name, sub, actions);
    }

    private async Task EditScopesAsync(DeviceRecord d)
    {
        var checks = Scopes.All.Select(s => new CheckBox
        {
            Content = Format.ScopeLabel(s) + (Format.IsSensitive(s) ? "  ·  hassas" : ""),
            Tag = s, IsChecked = d.Scopes.Contains(s), MinHeight = 32,
        }).ToList();
        var panel = new StackPanel();
        checks.ForEach(panel.Children.Add);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = $"{d.Name} — izinler", Content = panel,
            PrimaryButtonText = "Kaydet", CloseButtonText = "Vazgeç", DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            App.Runtime.Devices.SetScopes(d.DeviceId, checks.Where(c => c.IsChecked == true).Select(c => (string)c.Tag));
    }

    private async void OnInstallAppClick(object sender, RoutedEventArgs e) => await InstallQrDialog.ShowAsync(XamlRoot);
}
