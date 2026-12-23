using System.Runtime.InteropServices;
using CommandCenter.Agent.Host.Network;
using CommandCenter.Agent.Services;
using CommandCenter.PhoneMirror;
using CommandCenter.PhoneMirror.Audio;
using CommandCenter.PhoneMirror.Video;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;

namespace CommandCenter.Agent;

/// <summary>Bir telefonun canlı ekranı. Pencere kapanınca yansıtma durur; bağlantı koparsa pencere kalır ve yeniden bağlanmayı önerir.</summary>
public sealed partial class PhoneMirrorWindow : Window
{
    private const int BarHeight = 48;
    private static readonly TimeSpan HintAfter = TimeSpan.FromSeconds(4), FullBarTime = TimeSpan.FromSeconds(2.5);

    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _fullBarTimer = new() { Interval = FullBarTime };
    private CancellationTokenSource _stop = new();
    private MirrorVideo? _video;
    private MirrorSession? _session;
    private (int W, int H) _size = (9, 20), _shaped = (9, 20);   // ilk kareye kadar sıradan bir telefon oranı
    private bool _hasPicture, _closed, _again;
    private DateTime _liveSince;
    private AdbBridge? _seenBy;
    /// <summary>Telefon uygulamasının kendi bağlantısından gösteriliyorsa cihaz kimliği; adb ile yansıtmada null.</summary>
    private readonly string? _deviceId;
    /// <summary>Uygulama telefonda izin soruyor; true ise soru telefonun bildirimlerinde.</summary>
    private bool? _askedInNotification;

    /// <summary>adb seri numarası ya da <see cref="AppScreen.Key"/>.</summary>
    public string Serial { get; }
    internal bool IsApp => _deviceId is not null;
    public string PhoneName { get; }
    public MirrorState State { get; private set; }
    public event Action? StateChanged;
    /// <summary>Oturum ve telefondaki temizlik bitince tamamlanır.</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    internal bool IsFullScreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
    private double Scale => GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;

    public PhoneMirrorWindow(string serial, string name)
    {
        (Serial, PhoneName, _deviceId) = (serial, name, AppScreen.DeviceOf(serial));
        InitializeComponent();
        if (IsApp) RetryButton.Content = "Yeniden dene";
        Title = $"{name} · CommandCenter";
        NameText.Text = FullBarName.Text = name;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        if (AppWindow.Presenter is OverlappedPresenter p) { p.PreferredMinimumWidth = 340; p.PreferredMinimumHeight = 360; }
        if (new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
            FullBar.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(150) };

        _tick.Tick += (_, _) => OnTick();
        _fullBarTimer.Tick += (_, _) => { if (!FocusIsIn(FullBar)) HideFullBar(); };   // klavyeyle gezilirken çubuk kaybolmaz
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };
        Activated += (_, e) => { if (e.WindowActivationState == WindowActivationState.Deactivated) _session?.Control?.ReleaseKeys(); };
        AppWindow.Changed += (_, e) => { if (e.DidPresenterChange || e.DidSizeChange) DispatcherQueue.TryEnqueue(Shape); };
        Root.ActualThemeChanged += (_, _) => UpdateCaptionTheme();
        Closed += OnClosed;
        UpdateCaptionTheme();
    }

    /// <summary>Pencereyi ana pencerenin ekranında ortalar, açar ve yansıtmayı başlatır.</summary>
    public void Open(AppWindow owner, int cascade)
    {
        var work = DisplayArea.GetFromWindowId(owner.Id, DisplayAreaFallback.Nearest).WorkArea;
        AppWindow.Move(new PointInt32(work.X, work.Y));   // ölçek hedef ekranınki olsun
        ReadSettings();
        var (w, h) = MirrorGeometry.InitialClient(_size.W, _size.H, work.Width, work.Height, BarPixels);
        var frame = Frame();
        (w, h) = (w + frame.Width, h + frame.Height);
        AppWindow.MoveAndResize(new RectInt32(work.X + (work.Width - w) / 2 + cascade, work.Y + (work.Height - h) / 2 + cascade, w, h));
        WindowHelper.Show(this);
        _tick.Start();
        Start();
    }

    // ── Oturum ──────────────────────────────────────────────────────

    private void Start() { if (Running.IsCompleted) Running = RunAsync(); }

    /// <summary>Ayar değişti: süren yansıtma yeni ayarlarla yeniden kurulur. Kopuk pencere yeni ayarı "Yeniden bağlan"da alır.</summary>
    public void Reconnect()
    {
        if (Running.IsCompleted) return;
        _again = true;
        _stop.Cancel();
    }

    private async Task RunAsync()
    {
        do
        {
            _again = false;
            _stop.Dispose();
            _stop = new CancellationTokenSource();
            _hasPicture = false;
            _askedInNotification = null;
            await RunOnceAsync(_stop.Token);
        } while (_again && !_closed);
    }

    private async Task RunOnceAsync(CancellationToken stop)
    {
        MirrorVideo? video = null;
        MirrorAudio? audio = null;
        try
        {
            ReadSettings();
            SetState(MirrorState.Preparing);
            App.Runtime.Audit.Write("mirror.start", null, PhoneName);
            var adb = IsApp ? "" : App.Runtime.Adb?.AdbPath ?? throw new MirrorException(MirrorFailure.AdbMissing);
            video = await Task.Run(() => new MirrorVideo(), stop);
            stop.ThrowIfCancellationRequested();
            video.SizeShown += (w, h) => DispatcherQueue.TryEnqueue(() => { if (ReferenceEquals(_video, video)) OnPicture(w, h); });
            _video = video;
            SetSwapChain(video.SwapChain);
            ResizePicture();

            if (_deviceId is { } device)
            {
                void Report(Action change) => DispatcherQueue.TryEnqueue(() => { if (ReferenceEquals(_video, video)) change(); });
                SetState(MirrorState.Connecting);
                await Task.Run(() => AppScreen.RunAsync(device, video,
                    asking: inNotification => Report(() => { _askedInNotification = inNotification; Render(); }),
                    live: () => Report(() => SetState(MirrorState.Live)), stop), stop);
                return;
            }
            var link = Phones.Link(Serial);
            if (_sound)
            {
                _audio = audio = new MirrorAudio(link) { Muted = _muted };
                audio.Refused += () => DispatcherQueue.TryEnqueue(() => { if (ReferenceEquals(_audio, audio)) OnSoundRefused(); });
            }
            var session = _session = new MirrorSession(new MirrorAdb(adb), Serial, MirrorOptions.For(link) with { Control = _control, Clipboard = _clipboard }, video, audio);
            session.Copied += OnCopied;
            session.StateChanged += s => DispatcherQueue.TryEnqueue(() => { if (ReferenceEquals(_session, session)) SetState(s); });
            await Task.Run(() => session.RunAsync(stop));
        }
        catch (OperationCanceledException) { App.Runtime.Audit.Write("mirror.stop", null, PhoneName); }
        catch (Exception ex)
        {
            var e = ex as MirrorException ?? new MirrorException(MirrorFailure.Video, ex.Message, ex);
            var stopped = e.Failure == MirrorFailure.AppStopped;   // telefonun kullanıcısı bitirdi: hata değil
            App.Runtime.Audit.Write(stopped ? "mirror.stop" : "mirror.failed", null,
                stopped ? PhoneName : $"{PhoneName}: {MirrorText.Describe(e.Failure).Title}{(e.Detail is { } d ? $" ({d})" : "")}", ok: stopped);
            if (!_closed) ShowFailure(e);
        }
        finally
        {
            (_session, _video, _audio) = (null, null, null);
            _touching.Clear();
            if (!_closed) SetSwapChain(0);
            video?.Dispose();
            audio?.Dispose();
        }
    }

    private void OnClosed(object sender, WindowEventArgs e)
    {
        _closed = true;
        _tick.Stop();
        _fullBarTimer.Stop();
        _toastTimer.Stop();
        SetSwapChain(0);
        _stop.Cancel();
    }

    /// <summary>Durağan ekranda kopan bir Wi-Fi bağlantısı kendini belli etmez; adb listesi izlenir.</summary>
    private void OnTick()
    {
        if (IsApp) return;   // uygulama bağlantısının koptuğunu sunucu bildirir
        var adb = App.Runtime.Adb;
        var ready = adb?.Devices.Any(d => d.Serial == Serial && Phones.Readiness(d.State) == PhoneReadiness.Ready) == true;
        if (ready) _seenBy = adb;
        else if (adb is not null && ReferenceEquals(_seenBy, adb))   // USB ayarı değişip izleyici yeniden kurulduysa telefon gitmiş sayılmaz
        {
            _seenBy = null;
            _session?.PhoneGone();
        }
        WaitingHint.Text = State == MirrorState.Live && !_hasPicture && DateTime.UtcNow - _liveSince > HintAfter
            ? "Telefonun ekranı kapalı olabilir. Ekranı açın ve kilidini kaldırın." : "";
    }

    // ── Görünüm ─────────────────────────────────────────────────────

    private void SetState(MirrorState s)
    {
        State = s;
        if (s == MirrorState.Live) _liveSince = DateTime.UtcNow;
        Render();
        StateChanged?.Invoke();
    }

    private void Render()
    {
        if (_closed) return;
        var picture = State == MirrorState.Live && _hasPicture;
        var link = PhoneMirrors.LinkText(Serial);
        var (role, text) = State switch
        {
            MirrorState.Failed => ("warn", IsApp ? "Gösterilmiyor" : "Bağlantı yok"),
            _ when picture => ("ok", $"Canlı · {link}"),
            _ when _askedInNotification is not null => ("active", "İzin bekleniyor"),
            _ => ("active", $"Bağlanıyor · {link}"),
        };
        Badge.Set(role, text);
        Waiting.Visibility = picture || State == MirrorState.Failed ? Visibility.Collapsed : Visibility.Visible;
        WaitingRing.IsActive = Waiting.Visibility == Visibility.Visible;
        WaitingText.Text = State switch
        {
            MirrorState.Live => "Görüntü bekleniyor…",
            _ when _askedInNotification is not null => "Telefonda izin bekleniyor…",
            MirrorState.Connecting => "Telefona bağlanılıyor…",
            _ => "Hazırlanıyor…",
        };
        if (IsApp) WaitingHint.Text = (State, _askedInNotification) switch
        {
            (MirrorState.Connecting, false) => "Telefonda çıkan soruda ekran paylaşımına izin verin.",
            (MirrorState.Connecting, true) => "Telefondaki CommandCenter bildirimine dokunun, sonra ekran paylaşımına izin verin.",
            _ => "",
        };
        Failure.Visibility = State == MirrorState.Failed ? Visibility.Visible : Visibility.Collapsed;
        Picture.Visibility = picture ? Visibility.Visible : Visibility.Collapsed;
        RenderPhoneBar();
    }

    private void ShowFailure(MirrorException e)
    {
        (FailureTitle.Text, FailureBody.Text) = MirrorText.Describe(e.Failure);
        FailureDetail.Text = e.Detail ?? "";
        FailureDetail.Visibility = string.IsNullOrEmpty(e.Detail) ? Visibility.Collapsed : Visibility.Visible;
        SetState(MirrorState.Failed);
        RetryButton.Focus(FocusState.Programmatic);
    }

    private void OnPicture(int width, int height)
    {
        _size = (width, height);
        var first = !_hasPicture;
        _hasPicture = true;
        Render();
        if (first && _control && !FocusIsIn(PhoneButtons)) Stage.Focus(FocusState.Programmatic);   // hemen yazılabilsin
        Shape();
        FitPicture();
        StateChanged?.Invoke();
    }

    /// <summary>Görüntünün oranı değiştiyse (ilk kare, döndürme) pencereyi yeniden biçimler; büyütülmüş ya da tam ekransa eski boyuta dönünce.</summary>
    private void Shape()
    {
        if (_closed || _shaped.W * _size.H == _size.W * _shaped.H) return;
        if (AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored }) return;
        var before = _shaped;
        _shaped = _size;
        var (work, frame) = (DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea, Frame());
        var (w, h) = MirrorGeometry.RotatedClient(AppWindow.ClientSize.Width, AppWindow.ClientSize.Height, before, _size,
            work.Width - frame.Width, work.Height - frame.Height, BarPixels);
        (w, h) = (w + frame.Width, h + frame.Height);
        var (x, y) = (AppWindow.Position.X + (AppWindow.Size.Width - w) / 2, AppWindow.Position.Y);
        AppWindow.MoveAndResize(new RectInt32(
            Math.Max(work.X, Math.Min(x, work.X + work.Width - w)), Math.Max(work.Y, Math.Min(y, work.Y + work.Height - h)), w, h));
    }

    /// <summary>Başlık çubuğu ve varsa alttaki telefon düğmeleri.</summary>
    private int BarPixels => (int)Math.Round((HasPhoneBar ? 2 : 1) * BarHeight * Scale);
    private SizeInt32 Frame() => new(AppWindow.Size.Width - AppWindow.ClientSize.Width, AppWindow.Size.Height - AppWindow.ClientSize.Height);

    private void OnStageSizeChanged(object sender, SizeChangedEventArgs e) => FitPicture();
    private void OnPictureScaleChanged(SwapChainPanel sender, object args) => ResizePicture();

    private void FitPicture()
    {
        var (w, h) = MirrorGeometry.Fit(Stage.ActualWidth, Stage.ActualHeight, _size.W, _size.H);
        (Picture.Width, Picture.Height) = (w, h);
        ResizePicture();
    }

    private void ResizePicture()
    {
        if (_video is null || !(Picture.Width > 0 && Picture.Height > 0)) return;
        var (sx, sy) = (Picture.CompositionScaleX, Picture.CompositionScaleY);
        _video.Resize((int)Math.Round(Picture.Width * sx), (int)Math.Round(Picture.Height * sy), sx, sy);
    }

    private void UpdateCaptionTheme() =>
        AppWindow.TitleBar.PreferredTheme = Root.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;

    // ── Tam ekran ───────────────────────────────────────────────────

    public void SetFullScreen(bool on)
    {
        if (on == IsFullScreen) return;
        AppWindow.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        Bar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        FullBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) ShowFullBar(); else HideFullBar();
        var (from, to) = on ? (PhoneBar, FullBarSlot) : (FullBarSlot, PhoneBar);
        from.Children.Remove(PhoneButtons);
        to.Children.Add(PhoneButtons);
        // Başlık çubuğu gizlenince odak boşta kalmasın; yoksa F11 ve Esc çalışmaz.
        if (!on && !_control) FullScreenButton.Focus(FocusState.Programmatic);
        RenderPhoneBar();
        if (on || _control) Stage.Focus(FocusState.Programmatic);
    }

    private void ShowFullBar()
    {
        FullBar.Opacity = 1;
        FullBar.IsHitTestVisible = true;
        _fullBarTimer.Stop();
        _fullBarTimer.Start();
    }

    private void HideFullBar()
    {
        _fullBarTimer.Stop();
        FullBar.Opacity = 0;
        FullBar.IsHitTestVisible = false;
    }

    private void OnStagePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!IsFullScreen) return;
        // Telefon yönetilirken çubuk görüntünün önüne geçmesin: yalnızca üst kenarda ya da görüntünün dışında çıkar.
        var overPicture = ReferenceEquals(e.OriginalSource, Picture) && e.GetCurrentPoint(Stage).Position.Y > 4;
        if (!_control || !overPicture) ShowFullBar();
    }

    private void OnFullBarPointerMoved(object sender, PointerRoutedEventArgs e) { e.Handled = true; ShowFullBar(); }
    private void OnFullBarFocus(object sender, RoutedEventArgs e) { if (IsFullScreen) ShowFullBar(); }
    private void OnFullScreenClick(object sender, RoutedEventArgs e) => SetFullScreen(!IsFullScreen);
    private void OnFullScreenKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e) { e.Handled = true; SetFullScreen(!IsFullScreen); }
    private void OnEscapeKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e) { e.Handled = IsFullScreen; SetFullScreen(false); }

    private void OnRetryClick(object sender, RoutedEventArgs e) => Start();
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    // ── Snapshot modu ───────────────────────────────────────────────

    internal bool HasPicture => State == MirrorState.Live && _hasPicture;
    internal bool IsLandscape => _size.W > _size.H;
    internal void Retry() => Start();
    internal MirrorPoint PointOf(double x, double y) => MirrorGeometry.ToPhone(x, y, 1, 1, _size.W, _size.H);

    /// <summary>Görüntüdeki oransal noktanın ekrandaki yeri (fiziksel piksel).</summary>
    internal PointInt32 OnScreen(double x, double y)
    {
        var p = Picture.TransformToVisual(null).TransformPoint(new(Picture.ActualWidth * x, Picture.ActualHeight * y));
        var at = new PointInt32((int)(p.X * Scale), (int)(p.Y * Scale));
        ClientToScreen(WinRT.Interop.WindowNative.GetWindowHandle(this), ref at);
        return at;
    }

    internal string Measure() =>
        $"{State}, telefon {_size.W}x{_size.H}, pencere {AppWindow.ClientSize.Width}x{AppWindow.ClientSize.Height}, alan {Stage.ActualWidth:0.#}x{Stage.ActualHeight:0.#}, görüntü {Picture.ActualWidth:0.#}x{Picture.ActualHeight:0.#} dip, ölçek {Scale}";

    /// <summary>Çizilen son kare; pencere yakalaması görüntüyü alamazsa karşılaştırma için.</summary>
    internal void SavePicture(string path)
    {
        if (_video?.Capture() is not { } c) return;
        using var bmp = new System.Drawing.Bitmap(c.Width, c.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        var data = bmp.LockBits(new(0, 0, c.Width, c.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
        Marshal.Copy(c.Bgra, 0, data.Scan0, c.Bgra.Length);
        bmp.UnlockBits(data);
        bmp.Save(path);
    }

    // ── Win32 ───────────────────────────────────────────────────────

    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref PointInt32 p);

    /// <summary>ISwapChainPanelNative (WinUI 3) XAML'e takas zincirini verir; 0 bağı koparır.</summary>
    private unsafe void SetSwapChain(nint swapChain)
    {
        var iid = new Guid("63aad0b8-7c24-40ff-85a8-640d944cc325");
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(((WinRT.IWinRTObject)Picture).NativeObject.ThisPtr, in iid, out var native));
        try { Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int>)(*(void***)native)[3])(native, swapChain)); }
        finally { Marshal.Release(native); }
    }

    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint hwnd);
}
