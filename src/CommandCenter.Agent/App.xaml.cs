using CommandCenter.Agent.Host;
using CommandCenter.Agent.Services;
using CommandCenter.Core.Alerts;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace CommandCenter.Agent;

public partial class App : Application
{
    private readonly bool _startHidden;
    private readonly string? _snapshotDir;
    private readonly string? _snapshotPart;
    private MainWindow? _window;
    private TrayService? _tray;

    public static new App? Current => Application.Current as App;
    public static AgentRuntime Runtime { get; private set; } = null!;
    public static DispatcherQueue Ui { get; private set; } = null!;
    public bool IsExiting { get; private set; }
    public nint MainHwnd => _window is null ? 0 : WinRT.Interop.WindowNative.GetWindowHandle(_window);
    public MainWindow? Window => _window;

    public App(string[] args)
    {
        _startHidden = args.Contains("--background");
        var i = Array.IndexOf(args, "--snapshot");
        if (i >= 0 && i + 1 < args.Length) _snapshotDir = args[i + 1];
        if (i >= 0) _snapshotPart = args.ElementAtOrDefault(i + 2);
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Runtime?.Audit.Write("ui.unhandled", null, e.Exception.Message, ok: false);
            e.Handled = true;
        };
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        Ui = DispatcherQueue.GetForCurrentThread();
        Runtime = _snapshotDir is null ? new AgentRuntime() : SnapshotMode.CreateRuntime(_snapshotDir, usb: _snapshotPart is "mirror" or "mirror-app" or "mirror-input");
        ActivityFeed.Attach(Runtime);
        Pages.TransfersPage.Attach(Runtime);
        if (_snapshotDir is null) Notifications.Initialize(ShowMainWindow);   // snapshot, kurulu uygulamanın bildirim kaydına dokunmasın

        _window = new MainWindow();
        ThemeService.Apply(_window, Runtime.Config.Theme);
        _tray = new TrayService(ShowMainWindow, OpenPairing, ExitAsync);

        if (_snapshotDir is null) Runtime.Pairing.ApprovalRequested += p => Ui.TryEnqueue(() => _ = PairingApproval.ShowAsync(_window, p));
        Runtime.AlertOccurred += e =>
        {
            if (e is AlertRaisedEvent r) Notifications.Alert(r.Alert);
        };
        Runtime.Transfers.Saved += s => Notifications.TransferSaved(s);
        Runtime.PowerRequested += (d, action) => Notifications.Power(d.Name, action);
        Runtime.ScreenActivity += (d, what) =>
        {
            if (what is "start" or "capture") Notifications.Screen(d.Name, what);
            Ui.TryEnqueue(() => _tray?.SetLive(Runtime.ScreenViewers));
        };
        Runtime.SessionsChanged += () => Ui.TryEnqueue(() => _tray?.SetLive(Runtime.ScreenViewers));

        string? notifiedVersion = null;
        Runtime.Updates.Changed += () =>
        {
            var u = Runtime.Updates;
            if (u.State == Host.Updates.UpdateState.Ready && u.Prepared?.Version.ToString() is { } v && v != notifiedVersion)
            {
                notifiedVersion = v;
                Notifications.UpdateReady(v);
            }
        };

        await Runtime.StartAsync();

        if (_snapshotDir is not null)
        {
            WindowHelper.Quiet = _snapshotPart == "mirror-app";
            WindowHelper.Show(_window);
            await (_snapshotPart switch
            {
                "phone" => SnapshotMode.CapturePhoneAsync(_window, _snapshotDir),
                "mirror" => SnapshotMode.CaptureMirrorAsync(_window, _snapshotDir),
                "mirror-input" => SnapshotMode.TryMirrorInputAsync(_snapshotDir),
                "mirror-app" => SnapshotMode.CaptureAppMirrorAsync(_window, _snapshotDir),
                _ => SnapshotMode.CaptureAsync(_window, _snapshotDir),
            });
            await ExitAsync();
            return;
        }

        if (_startHidden || (Runtime.Config.StartMinimized && Runtime.Devices.All.Count > 0)) { /* tepside başla */ }
        else _window.Activate();
    }

    public void ShowMainWindow()
    {
        Ui.TryEnqueue(() =>
        {
            if (_window is null) return;
            _window.AppWindow.Show();
            _window.Activate();
            WindowHelper.BringToFront(_window);
        });
    }

    private void OpenPairing()
    {
        ShowMainWindow();
        Ui.TryEnqueue(() => _window?.Navigate("devices", startPairing: true));
    }

    public async Task ExitAsync()
    {
        IsExiting = true;
        _tray?.Dispose();
        Notifications.Shutdown();
        await PhoneMirrors.CloseAllAsync();
        await Runtime.DisposeAsync();
        _window?.Close();
        Exit();
    }
}
