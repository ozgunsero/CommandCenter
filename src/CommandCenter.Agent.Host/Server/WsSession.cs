using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using CommandCenter.Core.Alerts;
using CommandCenter.Core.Devices;
using CommandCenter.Core.Pairing;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Security;
using CommandCenter.Agent.Host.Desktop;

namespace CommandCenter.Agent.Host.Server;

/// <summary>Tek bir WebSocket bağlantısı: el sıkışma, kimlik doğrulama, istek yönlendirme, olay gönderme.</summary>
public sealed class WsSession
{
    private const int MaxMessageBytes = 1024 * 1024, MaxFrameBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(45);
    /// <summary>Durağan ekranda kare gelmez; paylaşan telefonun koptuğu bu kadar sessizlikten anlaşılır.</summary>
    private static readonly TimeSpan PhoneScreenSilence = TimeSpan.FromSeconds(10);

    private static readonly Dictionary<string, string> OpScopes = new()
    {
        [Ops.TelemetrySubscribe] = Scopes.TelemetryRead, [Ops.TelemetryUpdate] = Scopes.TelemetryRead,
        [Ops.TelemetryUnsubscribe] = Scopes.TelemetryRead, [Ops.TelemetrySnapshot] = Scopes.TelemetryRead,
        [Ops.SystemInfo] = Scopes.TelemetryRead, [Ops.AlertsList] = Scopes.TelemetryRead, [Ops.AlertsActive] = Scopes.TelemetryRead,
        [Ops.AlertsSet] = Scopes.ConfigAlerts, [Ops.AlertsDelete] = Scopes.ConfigAlerts,
        [Ops.AppsList] = Scopes.AppsLaunch, [Ops.AppsLaunch] = Scopes.AppsLaunch, [Ops.WindowsList] = Scopes.AppsLaunch,
        [Ops.WindowsFocus] = Scopes.AppsLaunch, [Ops.WindowsAction] = Scopes.AppsLaunch,
        [Ops.MacrosList] = Scopes.MacrosRun, [Ops.MacrosRun] = Scopes.MacrosRun,
        [Ops.MediaKey] = Scopes.MediaControl, [Ops.AudioGet] = Scopes.MediaControl, [Ops.AudioSet] = Scopes.MediaControl,
        [Ops.MediaGet] = Scopes.MediaControl, [Ops.MediaVolume] = Scopes.MediaControl, [Ops.AudioDevice] = Scopes.MediaControl,
        [Ops.PowerAction] = Scopes.PowerControl, [Ops.SessionUnlock] = Scopes.Unlock,
        [Ops.ClipboardGet] = Scopes.ClipboardRw, [Ops.ClipboardSet] = Scopes.ClipboardRw,
        [Ops.ClipboardWatch] = Scopes.ClipboardRw, [Ops.InputText] = Scopes.ClipboardRw,
        [Ops.InputPointer] = Scopes.InputControl,
        [Ops.ProcessesList] = Scopes.TelemetryRead, [Ops.ProcessesEnd] = Scopes.PcManage, [Ops.QuotaGet] = Scopes.TelemetryRead,
        [Ops.BluetoothGet] = Scopes.PcManage, [Ops.BluetoothSet] = Scopes.PcManage,
        [Ops.DiscordGet] = Scopes.DiscordUse, [Ops.DiscordAct] = Scopes.DiscordUse,
        [Ops.ZeloraStatus] = Scopes.ZeloraControl, [Ops.ZeloraMode] = Scopes.ZeloraControl, [Ops.ZeloraBoost] = Scopes.ZeloraControl,
        [Ops.ScreenSources] = Scopes.ScreenView, [Ops.ScreenCapture] = Scopes.ScreenView,
        [Ops.ScreenStreamStart] = Scopes.ScreenView, [Ops.ScreenStreamStop] = Scopes.ScreenView, [Ops.ScreenAck] = Scopes.ScreenView,
    };
    private static int _streamCounter;

    private readonly WebSocket _ws;
    private readonly AgentRuntime _rt;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly CancellationTokenSource _cts;
    private readonly byte[] _serverNonce = RandomNumberGenerator.GetBytes(32);
    private readonly ConcurrentDictionary<string, Subscription> _subs = new();
    private int _subCounter;
    private DateTimeOffset _lastSeen = DateTimeOffset.UtcNow;
    private DateTimeOffset _handshakeDeadline = DateTimeOffset.MaxValue;

    public IPAddress RemoteAddress { get; }
    public string Transport { get; }
    public DateTimeOffset ConnectedAt { get; } = DateTimeOffset.UtcNow;
    public DeviceRecord? Device { get; private set; }
    public string? SessionId { get; private set; }
    /// <summary>Telefona bildirilen izinler.</summary>
    public IReadOnlyList<string> GrantedScopes { get; private set; } = [];
    public bool IsAuthenticated => Device is not null;
    /// <summary>Telefon uygulaması kendi ekranını gönderebiliyor (<see cref="PhoneCaps.Screen"/>).</summary>
    public bool SharesScreen { get; private set; }
    /// <summary>Telefon bu bağlantıda düzeni istedi.</summary>
    public bool UsesLayout { get; private set; }

    private sealed class Subscription(string id, IReadOnlyList<string> metrics, int intervalMs)
    {
        public string Id { get; } = id;
        public IReadOnlyList<string> Metrics { get; } = metrics;
        public int IntervalMs { get; set; } = intervalMs;
        public DateTimeOffset NextAt { get; set; }
        public long Seq { get; set; }
    }

    public WsSession(WebSocket ws, AgentRuntime rt, IPAddress remote, CancellationToken aborted)
    {
        _ws = ws;
        _rt = rt;
        RemoteAddress = remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote;
        Transport = IPAddress.IsLoopback(RemoteAddress) ? "usb" : IsCgnat(RemoteAddress) ? "vpn" : "lan";
        _cts = CancellationTokenSource.CreateLinkedTokenSource(aborted);
    }

    private static bool IsCgnat(IPAddress ip) => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                                                 ip.GetAddressBytes() is [100, var b, ..] && (b & 0xC0) == 64;

    public async Task RunAsync()
    {
        var ct = _cts.Token;
        await SendAsync(Envelope.Evt(Ops.Hello, new Hello(_rt.Config.PcId, _rt.Config.PcName,
            new ProtoRange(ProtocolInfo.MinVersion, ProtocolInfo.Version), Base64Url.Encode(_serverNonce), _rt.Caps())));

        _handshakeDeadline = DateTimeOffset.UtcNow + HandshakeTimeout;

        var pump = Task.Run(() => PumpAsync(ct), CancellationToken.None);
        try
        {
            while (!ct.IsCancellationRequested && _ws.State == WebSocketState.Open)
            {
                var text = await ReceiveTextAsync(ct);
                if (text is null) break;
                _lastSeen = DateTimeOffset.UtcNow;

                Envelope env;
                try { env = Envelope.Parse(text); }
                catch (ProtocolException ex) { await SendAsync(Envelope.Err(null, "unknown", ex.Code, ex.Message)); continue; }

                if (env.T != Envelope.Request) continue; // istemci olayları/yanıtları şimdilik yok sayılır

                if (!IsAuthenticated)
                {
                    if (env.Op == Ops.PairRequest)
                    {
                        _handshakeDeadline = DateTimeOffset.MaxValue; // onay beklenirken süre işlemez
                        await HandlePairAsync(env, ct);
                        _handshakeDeadline = DateTimeOffset.UtcNow + HandshakeTimeout; // ardından auth.response beklenir
                        continue;
                    }
                    if (env.Op == Ops.AuthResponse) { await HandleAuthAsync(env); continue; }
                    if (env.Op == Ops.Ping) { await SendAsync(Envelope.Res(env.Id!.Value, Ops.Pong)); continue; }
                    await SendAsync(Envelope.Err(env.Id, env.Op, ErrorCodes.Unauthenticated, "önce kimlik doğrulayın"));
                    continue;
                }

                // İstekler sıralı işlenir; uzun sürenler (makro) kendi görevine ayrılır.
                // Zelora'nın yanıtı saniyeler sürebilir: beklerken telefonun öteki istekleri durmasın.
                if (env.Op is Ops.ZeloraStatus or Ops.ZeloraMode or Ops.ZeloraBoost) _ = DispatchAsideAsync(env, ct);
                else await DispatchAsync(env, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            _cts.Cancel();
            try { await pump; } catch (Exception) { }
            if (SessionId is not null) _rt.Sessions.EndSession(SessionId);
            _rt.Pointer.ReleaseAll(this);
            _phoneScreen?.End("disconnected");
            if (_watchingClipboard) { _rt.Clipboard.RemoveWatcher(); _rt.Clipboard.Changed -= OnClipboardChanged; }
            if (_streamCts is not null) { _streamCts.Cancel(); _streamCts = null; if (Device is not null) _rt.NotifyScreen(Device, "stop"); }
            _rt.Unregister(this);
        }
    }

    // ── Eşleştirme ve kimlik doğrulama ────────────────────────────────
    private async Task HandlePairAsync(Envelope env, CancellationToken ct)
    {
        try
        {
            var req = env.Body<PairRequest>();
            var (result, device) = await _rt.Pairing.HandleAsync(req, _serverNonce, _rt.CertFpBytes, _rt.Config.PcName,
                RemoteAddress.ToString(), p => SendAsync(Envelope.Evt(Ops.PairPending, new PairPending(p.VerifyCode))), ct);
            var endpoints = _rt.Endpoints();
            _rt.Audit.Write("pair.approved", device.DeviceId, $"{device.Name} ({device.Model}) {RemoteAddress}");
            await SendAsync(Envelope.Res(env.Id!.Value, Ops.PairRequest, result with { Endpoints = endpoints }));
        }
        catch (PairingClosedException)
        {
            _rt.Audit.Write("pair.closed", null, RemoteAddress.ToString(), ok: false);
            await CloseAsync(CloseCodes.PairingClosed, "pairing closed");
        }
        catch (ProtocolException ex)
        {
            _rt.Audit.Write("pair.failed", null, $"{RemoteAddress}: {ex.Message}", ok: false);
            await SendAsync(Envelope.Err(env.Id, env.Op, ex.Code, ex.Message));
        }
    }

    private async Task HandleAuthAsync(Envelope env)
    {
        var key = RemoteAddress.ToString();
        if (_rt.AuthLimiter.IsBlocked(key, out var retry))
        {
            await SendAsync(Envelope.Err(env.Id, env.Op, ErrorCodes.RateLimited, "çok fazla başarısız deneme", false, (long)retry.TotalMilliseconds));
            await CloseAsync(CloseCodes.RateLimited, "rate limited");
            return;
        }
        try
        {
            var auth = env.Body<AuthResponse>();
            var device = _rt.Authenticator.Verify(auth, _serverNonce, _rt.CertFpBytes);
            _rt.AuthLimiter.Reset(key);
            Device = device;
            SharesScreen = auth.Caps?.Contains(PhoneCaps.Screen) == true;
            SessionId = Ids.SessionId();
            GrantedScopes = device.Scopes;
            var (token, info) = _rt.Sessions.Issue(SessionId, device.DeviceId);
            _rt.Devices.Touch(device.DeviceId, Transport);
            _rt.Register(this);
            _rt.Audit.Write("auth.ok", device.DeviceId, $"{Transport} {RemoteAddress}");
            await SendAsync(Envelope.Res(env.Id!.Value, Ops.AuthResponse, new SessionReady(SessionId, token,
                (int)SessionStore.Lifetime.TotalSeconds, device.Scopes, _rt.Caps())));
            foreach (var a in _rt.Alerts.Active)
                if (device.Has(Scopes.TelemetryRead)) await SendAsync(Envelope.Evt(Ops.AlertRaised, a));
            if (device.Has(Scopes.Unlock) && _rt.Unlock.Locked)
                await SendAsync(Envelope.Evt(Ops.SessionLock, new SessionLockEvt(true, _rt.Unlock.Available)));
        }
        catch (UnsupportedVersionException)
        {
            await CloseAsync(CloseCodes.UnsupportedVersion, "unsupported version");
        }
        catch (ProtocolException ex)
        {
            _rt.AuthLimiter.RecordFailure(key);
            _rt.Audit.Write("auth.failed", null, $"{RemoteAddress}: {ex.Message}", ok: false);
            await SendAsync(Envelope.Err(env.Id, env.Op, ex.Code, ex.Message));
            await CloseAsync(CloseCodes.AuthFailed, "auth failed");
        }
    }

    // ── Yönlendirme ───────────────────────────────────────────────────
    private async Task DispatchAsideAsync(Envelope env, CancellationToken ct)
    {
        try { await DispatchAsync(env, ct); }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException) { }   // telefon bu arada ayrıldı
    }

    private async Task DispatchAsync(Envelope env, CancellationToken ct)
    {
        var id = env.Id!.Value;
        try
        {
            var device = _rt.Devices.Get(Device!.DeviceId) ?? Device;
            if (device.Revoked) { await CloseAsync(CloseCodes.AuthFailed, "revoked"); return; }
            Device = device;
            if (OpScopes.TryGetValue(env.Op, out var scope) && !device.Has(scope))
                throw new ProtocolException(ErrorCodes.ScopeDenied, $"'{scope}' izni yok");

            object? result = env.Op switch
            {
                Ops.Ping => new Empty(),
                Ops.AuthRefresh => Refresh(),
                Ops.SystemInfo => _rt.SystemInfo(),
                Ops.TelemetrySubscribe => Subscribe(env.Body<TelemetrySubscribe>()),
                Ops.TelemetryUpdate => UpdateSub(env.Body<TelemetryUpdate>()),
                Ops.TelemetryUnsubscribe => Unsubscribe(env.Body<TelemetryUnsubscribe>()),
                Ops.TelemetrySnapshot => _rt.Telemetry.Latest with { SubId = null },
                Ops.AlertsList => new AlertRules(_rt.Alerts.Rules),
                Ops.AlertsActive => new AlertsActive(_rt.Alerts.Active),
                Ops.AlertsSet => _rt.SetAlertRule(env.Body<AlertRule>(), device.DeviceId),
                Ops.AlertsDelete => _rt.DeleteAlertRule(env.Body<AlertDelete>().RuleId, device.DeviceId),
                Ops.AppsList => new AppsList(_rt.Catalog.Describe()),
                Ops.AppsLaunch => await LaunchAsync(env.Body<AppsLaunch>(), ct),
                Ops.WindowsList => new WindowsList(_rt.Desktop.ListWindows()),
                Ops.WindowsFocus => Do(() => _rt.Desktop.FocusWindow(env.Body<WindowFocus>().Hwnd)),
                Ops.WindowsAction => WindowAction(env.Body<WindowActionReq>()),
                Ops.MacrosList => new MacrosList(_rt.Macros.List()),
                Ops.MacrosRun => RunMacro(env.Body<MacrosRun>(), ct),
                Ops.MediaKey => await MediaAsync(env.Body<MediaKeyReq>(), ct),
                Ops.AudioGet => _rt.Desktop.GetAudio(),
                Ops.AudioSet => await AudioSetAsync(env.Body<AudioSetReq>(), ct),
                Ops.MediaGet => await MediaSessions.StatusAsync(_rt.Desktop.GetAudio()),
                Ops.MediaVolume => await MediaVolumeAsync(env.Body<AudioSetReq>()),
                Ops.AudioDevice => await AudioDeviceAsync(env.Body<AudioDeviceSet>()),
                Ops.PowerAction => Power(env.Body<PowerActionReq>()),
                Ops.SessionUnlock => await UnlockAsync(env.Body<SessionUnlockReq>(), ct),
                Ops.ClipboardGet => ClipboardGet(),
                Ops.ClipboardSet => ClipboardSet(env.Body<ClipboardSet>()),
                Ops.ClipboardWatch => ClipboardWatch(env.Body<ClipboardWatch>()),
                Ops.InputPointer => _rt.Pointer.Handle(env.Body<PointerInput>(), this),
                Ops.InputText => await InputTextAsync(env.Body<InputText>(), ct),
                Ops.ScreenSources => new ScreenSources(_rt.Screen.Sources()),
                Ops.ScreenCapture => await CaptureAsync(env.Body<ScreenCaptureReq>()),
                Ops.ScreenStreamStart => StartStream(env.Body<ScreenStreamStart>()),
                Ops.ScreenStreamStop => StopStream(env.Body<ScreenStreamStop>().StreamId, "stopped"),
                Ops.ScreenAck => Ack(env.Body<ScreenAck>()),
                Ops.ProcessesList => await _rt.Processes.ListAsync(env.Body<ProcessListReq>(), ct),
                Ops.ProcessesEnd => EndProcess(env.Body<ProcessEndReq>()),
                Ops.BluetoothGet => await _rt.Bluetooth.StatusAsync(),
                Ops.BluetoothSet => await BluetoothAsync(env.Body<BluetoothSet>()),
                Ops.DiscordGet => _rt.Discord.State(env.Body<DiscordGet>()),
                Ops.DiscordAct => await DiscordAsync(env.Body<DiscordActReq>(), ct),
                Ops.QuotaGet => _rt.Quotas.State(env.Body<QuotaGet>()),
                Ops.ZeloraStatus => await _rt.Zelora.StatusAsync(ct),
                Ops.ZeloraMode => await ZeloraAsync(env.Body<ZeloraMode>(), ct),
                Ops.ZeloraBoost => await ZeloraAsync(null, ct),
                Ops.PhoneScreenState => OnPhoneScreen(env.Body<PhoneScreenState>()),
                Ops.UpdateInfo => _rt.Updates.Info(),
                Ops.LayoutGet => LayoutGet(),
                _ => throw new ProtocolException(ErrorCodes.Unsupported, $"bilinmeyen işlem: {env.Op}"),
            };
            await SendAsync(Envelope.Res(id, env.Op, result));
        }
        catch (ProtocolException ex)
        {
            await SendAsync(Envelope.Err(id, env.Op, ex.Code, ex.Message));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            await SendAsync(Envelope.Err(id, env.Op, ErrorCodes.Internal, ex.Message));
        }
    }

    private static Empty Do(Action a) { a(); return new Empty(); }

    private LayoutState LayoutGet()
    {
        UsesLayout = true;
        return new LayoutState(_rt.Layout.Current);
    }

    private AuthRefreshed Refresh()
    {
        var (token, _) = _rt.Sessions.Issue(SessionId!, Device!.DeviceId);
        return new AuthRefreshed(token, (int)SessionStore.Lifetime.TotalSeconds);
    }

    private TelemetrySubscribed Subscribe(TelemetrySubscribe s)
    {
        var metrics = s.Metrics.Where(m => m is "cpu" or "gpu" or "ram" or "disk" or "net").Distinct().ToList();
        if (metrics.Count == 0) throw new ProtocolException(ErrorCodes.BadRequest, "metrics boş");
        if (_subs.Count >= 4) throw new ProtocolException(ErrorCodes.RateLimited, "en fazla 4 abonelik");
        var interval = Math.Clamp(s.IntervalMs, 250, 60_000);
        var sub = new Subscription($"tm{Interlocked.Increment(ref _subCounter)}", metrics, interval);
        _subs[sub.Id] = sub;
        _rt.RecomputeSampleInterval();
        return new TelemetrySubscribed(sub.Id, interval);
    }

    private TelemetrySubscribed UpdateSub(TelemetryUpdate u)
    {
        if (!_subs.TryGetValue(u.SubId, out var sub)) throw new ProtocolException(ErrorCodes.NotFound, "abonelik yok");
        sub.IntervalMs = Math.Clamp(u.IntervalMs, 250, 60_000);
        _rt.RecomputeSampleInterval();
        return new TelemetrySubscribed(sub.Id, sub.IntervalMs);
    }

    private Empty Unsubscribe(TelemetryUnsubscribe u)
    {
        if (!_subs.TryRemove(u.SubId, out _)) throw new ProtocolException(ErrorCodes.NotFound, "abonelik yok");
        _rt.RecomputeSampleInterval();
        return new Empty();
    }

    public int? FastestInterval => _subs.IsEmpty ? null : _subs.Values.Min(s => s.IntervalMs);

    private async Task<LaunchResult> LaunchAsync(AppsLaunch req, CancellationToken ct)
    {
        var app = _rt.Catalog.Find(req.AppId);
        var pid = await _rt.Desktop.LaunchAsync(app, req.ArgsProfile, ct);
        _rt.Audit.Write("apps.launch", Device!.DeviceId, app.Name);
        return new LaunchResult(pid);
    }

    private Empty WindowAction(WindowActionReq r)
    {
        _rt.Desktop.WindowAction(r.Hwnd, r.Action);
        if (r.Action == "close") _rt.Audit.Write("windows.close", Device!.DeviceId, r.Hwnd.ToString());
        return new Empty();
    }

    private ProcessEnded EndProcess(ProcessEndReq r)
    {
        if (!r.Confirm) throw new ProtocolException(ErrorCodes.BadRequest, "confirm: true gerekli");
        var done = _rt.Processes.End(r.Name);
        _rt.Audit.Write("processes.end", Device!.DeviceId, $"{r.Name} · {done.Ended} sonlandı, {done.Failed} sonlanmadı", done.Failed == 0);
        return done;
    }

    private async Task<BluetoothState> BluetoothAsync(BluetoothSet r)
    {
        var state = await _rt.Bluetooth.SetAsync(r.On);
        _rt.Audit.Write("bluetooth.set", Device!.DeviceId, r.On ? "açık" : "kapalı");
        return state;
    }

    private async Task<DiscordState> DiscordAsync(DiscordActReq r, CancellationToken ct)
    {
        var state = await _rt.Discord.ActAsync(r, ct);
        _rt.Audit.Write("discord." + r.Action, Device!.DeviceId, r.On?.ToString());
        return state;
    }

    /// <param name="mode">null: hızlandır.</param>
    private async Task<ZeloraState> ZeloraAsync(ZeloraMode? mode, CancellationToken ct)
    {
        var deviceId = Device!.DeviceId;
        var action = mode is null ? "zelora.boost" : $"zelora.{mode.Mode}";
        try
        {
            var state = mode is null ? await _rt.Zelora.BoostAsync(ct) : await _rt.Zelora.ModeAsync(mode, ct);
            if (state.Status == "ready") _rt.Audit.Write(action, deviceId, mode is null ? null : mode.On ? "açıldı" : "kapatıldı");
            return state;
        }
        catch (ProtocolException e) when (e.Code == ErrorCodes.Unavailable) { _rt.Audit.Write(action, deviceId, e.Message, false); throw; }
    }

    private MacroRunStarted RunMacro(MacrosRun r, CancellationToken ct)
    {
        var deviceId = Device!.DeviceId;
        var runId = _rt.Macros.Start(r.MacroId,
            p => _ = SendAsync(Envelope.Evt(Ops.MacroProgress, p)),
            d =>
            {
                _rt.Audit.Write("macros.done", deviceId, $"{r.MacroId} {(d.Ok ? "ok" : d.Error)}", d.Ok);
                _ = SendAsync(Envelope.Evt(Ops.MacroDone, d));
            }, ct);
        _rt.Audit.Write("macros.run", deviceId, r.MacroId);
        return new MacroRunStarted(runId);
    }

    private async Task<Empty> MediaAsync(MediaKeyReq r, CancellationToken ct)
    {
        await _rt.Desktop.MediaKeyAsync(r.Key, ct);
        return new Empty();
    }

    private async Task<AudioState> AudioSetAsync(AudioSetReq r, CancellationToken ct)
    {
        await _rt.Desktop.SetAudioAsync(r.Volume, r.Muted, ct);
        return _rt.Desktop.GetAudio();
    }

    private async Task<MediaStatus> MediaVolumeAsync(AudioSetReq r)
    {
        await MediaSessions.SetPlayerAsync(r.Volume, r.Muted);
        return await MediaSessions.StatusAsync(_rt.Desktop.GetAudio());
    }

    private async Task<MediaStatus> AudioDeviceAsync(AudioDeviceSet r)
    {
        MediaSessions.SetDefaultDevice(r.Id);
        _rt.Audit.Write("audio.device", Device!.DeviceId, MediaSessions.Devices().FirstOrDefault(d => d.Id == r.Id)?.Name);
        return await MediaSessions.StatusAsync(_rt.Desktop.GetAudio());
    }

    private async Task<Empty> UnlockAsync(SessionUnlockReq r, CancellationToken ct)
    {
        var deviceId = Device!.DeviceId;
        if (_rt.UnlockLimiter.IsBlocked(deviceId, out var retry))
            throw new ProtocolException(ErrorCodes.RateLimited, $"çok fazla hatalı deneme; {Math.Max(1, (int)Math.Ceiling(retry.TotalMinutes))} dk sonra yeniden deneyin");
        try { await _rt.Unlock.UnlockAsync(r.Password, ct); }
        catch (ProtocolException e)
        {
            if (e.Code == ErrorCodes.WrongPassword) _rt.UnlockLimiter.RecordFailure(deviceId);
            _rt.Audit.Write("session.unlock", deviceId, $"{RemoteAddress} {e.Code}", ok: false);
            throw;
        }
        _rt.UnlockLimiter.Reset(deviceId);
        _rt.Audit.Write("session.unlock", deviceId, RemoteAddress.ToString());
        return new Empty();
    }

    private Empty Power(PowerActionReq r)
    {
        if (!r.Confirm) throw new ProtocolException(ErrorCodes.BadRequest, "confirm: true gerekli");
        _rt.Audit.Write("power." + r.Action, Device!.DeviceId, r.DelayS?.ToString());
        _rt.NotifyPower(Device!, r.Action);
        _rt.Desktop.Power(r.Action, r.DelayS);
        return new Empty();
    }

    // ── Pano ve metin ─────────────────────────────────────────────────
    private bool _watchingClipboard;

    private ClipboardContent ClipboardGet()
    {
        var c = _rt.Clipboard.Get();
        _rt.Audit.Write("clipboard.get", Device!.DeviceId, $"{c.Kind} {c.Length}");
        return c;
    }

    private Empty ClipboardSet(ClipboardSet r)
    {
        _rt.Clipboard.Set(r.Text);
        _rt.Audit.Write("clipboard.set", Device!.DeviceId, $"{r.Text.Length} karakter");
        return new Empty();
    }

    private Empty ClipboardWatch(ClipboardWatch r)
    {
        if (r.Enabled == _watchingClipboard) return new Empty();
        _watchingClipboard = r.Enabled;
        if (r.Enabled) { _rt.Clipboard.AddWatcher(); _rt.Clipboard.Changed += OnClipboardChanged; }
        else { _rt.Clipboard.RemoveWatcher(); _rt.Clipboard.Changed -= OnClipboardChanged; }
        return new Empty();
    }

    private void OnClipboardChanged(ClipboardChanged c) => _ = SendAsync(Envelope.Evt(Ops.ClipboardChanged, c));

    private async Task<Empty> InputTextAsync(InputText r, CancellationToken ct)
    {
        if (r.Text.Length > 4096) throw new ProtocolException(ErrorCodes.BadRequest, "metin çok uzun (en fazla 4096 karakter)");
        await _rt.Desktop.TypeTextAsync(r.Text, ct);
        if (r.Enter) await _rt.Desktop.SendKeysAsync("enter", ct);
        _rt.Audit.Write("input.text", Device!.DeviceId, $"{r.Text.Length} karakter");
        return new Empty();
    }

    // ── Ekran önizleme ────────────────────────────────────────────────
    private CancellationTokenSource? _streamCts;
    private int _streamId;
    private long _sentSeq, _ackedSeq;
    public bool IsStreaming => _streamCts is not null;

    private async Task<ScreenCaptureRes> CaptureAsync(ScreenCaptureReq r)
    {
        var (jpeg, w, h) = await Task.Run(() => _rt.Screen.Capture(r.SourceId, r.MaxW ?? 1920, 80));
        var id = _rt.Screen.Store(jpeg, Device!.DeviceId);
        _rt.Audit.Write("screen.capture", Device.DeviceId, r.SourceId);
        _rt.NotifyScreen(Device, "capture");
        return new ScreenCaptureRes($"/v1/screen/{id}.jpg", w, h, "jpeg");
    }

    private ScreenStreamStarted StartStream(ScreenStreamStart r)
    {
        if (_streamCts is not null) StopStream(_streamId, "replaced");
        var fps = Math.Clamp(r.Fps, 1, 10);
        var maxW = Math.Clamp(r.MaxW, 320, 1920);
        var quality = Math.Clamp(r.Quality, 30, 90);
        _ = _rt.Screen.Capture(r.SourceId, 320, 30); // kaynak geçerli mi (geçersizse istek hata döner)
        _streamId = Interlocked.Increment(ref _streamCounter) % 65535 + 1;
        _sentSeq = 0;
        Interlocked.Exchange(ref _ackedSeq, 0);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _streamCts = cts;
        var id = _streamId;
        _rt.Audit.Write("screen.stream", Device!.DeviceId, $"{r.SourceId} {fps} fps");
        _rt.NotifyScreen(Device, "start");
        _ = Task.Run(() => StreamLoopAsync(id, r.SourceId, fps, maxW, quality, cts.Token));
        return new ScreenStreamStarted(id, fps, maxW);
    }

    private Empty StopStream(int streamId, string reason)
    {
        if (_streamCts is null || streamId != _streamId) return new Empty();
        _streamCts.Cancel();
        _streamCts = null;
        _rt.NotifyScreen(Device!, "stop");
        if (reason != "stopped") _ = SendAsync(Envelope.Evt(Ops.ScreenStreamEnded, new ScreenStreamEnded(streamId, reason)));
        return new Empty();
    }

    private Empty Ack(ScreenAck a)
    {
        if (a.StreamId == _streamId)
        {
            long cur;
            do { cur = Interlocked.Read(ref _ackedSeq); if (a.Seq <= cur) break; }
            while (Interlocked.CompareExchange(ref _ackedSeq, a.Seq, cur) != cur);
        }
        return new Empty();
    }

    /// <summary>Onaylanmamış kare sayısı 2'ye ulaşınca yeni kare üretilmez (yavaş ağda birikme olmaz).</summary>
    private async Task StreamLoopAsync(int id, string source, int fps, int maxW, int quality, CancellationToken ct)
    {
        var interval = TimeSpan.FromMilliseconds(1000.0 / fps);
        var lastProgress = DateTimeOffset.UtcNow;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var started = DateTimeOffset.UtcNow;
                if (_sentSeq - Interlocked.Read(ref _ackedSeq) >= 2)
                {
                    if (DateTimeOffset.UtcNow - lastProgress > TimeSpan.FromSeconds(15)) { StopStream(id, "no_ack"); return; }
                    await Task.Delay(50, ct);
                    continue;
                }
                lastProgress = DateTimeOffset.UtcNow;
                byte[] jpeg; int w, h;
                try { (jpeg, w, h) = _rt.Screen.Capture(source, maxW, quality); }
                catch (ProtocolException ex) { StopStream(id, ex.Code == ErrorCodes.NotFound ? "source_gone" : "capture_failed"); return; }
                var seq = ++_sentSeq;
                await SendBinaryAsync(ScreenFrame.Encode(id, (uint)seq, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), w, h, jpeg));
                var wait = interval - (DateTimeOffset.UtcNow - started);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task SendBinaryAsync(byte[] data)
    {
        if (_ws.State != WebSocketState.Open) return;
        await _sendLock.WaitAsync();
        try { if (_ws.State == WebSocketState.Open) await _ws.SendAsync(data, WebSocketMessageType.Binary, true, _cts.Token); }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        finally { _sendLock.Release(); }
    }

    // ── Telefonun ekranı PC'de ────────────────────────────────────────
    private volatile PhoneScreenStream? _phoneScreen;

    internal PhoneScreenStream OpenPhoneScreen(int maxSide, int fps, int bitRate, TimeSpan answerLimit)
    {
        var stream = new PhoneScreenStream(Interlocked.Increment(ref _streamCounter) % 65535 + 1, SendAsync, answerLimit);
        Interlocked.Exchange(ref _phoneScreen, stream)?.End("replaced");   // telefon yeni isteği görünce eskisini kendisi bırakır
        _ = SendAsync(Envelope.Evt(Ops.PhoneScreenStart, new PhoneScreenStart(stream.StreamId, maxSide, fps, bitRate)));
        if (_cts.IsCancellationRequested) stream.End("disconnected");      // bağlantı bu arada kapandıysa kapanış bunu görmemiştir
        return stream;
    }

    private Empty OnPhoneScreen(PhoneScreenState s)
    {
        _phoneScreen?.OnState(s);
        return new Empty();
    }

    /// <summary>Durdurulduktan sonra yoldan gelen kareler sessizce atılır.</summary>
    /// <returns>false: bilinmeyen ikili mesaj.</returns>
    private bool OnBinary(byte[] data)
    {
        if (!SharesScreen || PhoneScreenFrame.Parse(data, out var id) is not { } frame) return false;
        if (_phoneScreen is { } s && s.StreamId == id) s.Add(frame);
        return true;
    }

    // ── Telemetri pompası ve canlılık ─────────────────────────────────

    private async Task PumpAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(100, ct); } catch (OperationCanceledException) { return; }

            if (!IsAuthenticated && DateTimeOffset.UtcNow > _handshakeDeadline)
            {
                await CloseAsync(CloseCodes.HandshakeTimeout, "handshake timeout");
                return;
            }

            if (_handshakeDeadline == DateTimeOffset.MaxValue ? false : DateTimeOffset.UtcNow - _lastSeen > IdleTimeout)
            {
                await CloseAsync(WebSocketCloseStatus.NormalClosure, "idle");
                return;
            }

            if (_phoneScreen is { IsLive: true } screen && DateTimeOffset.UtcNow - _lastSeen > PhoneScreenSilence)
            {
                // Bağlantı da kapanır; yoksa kopan telefon bağlı görünmeyi sürdürür ve yeniden deneme ona gider.
                screen.End("disconnected");
                await CloseAsync(WebSocketCloseStatus.NormalClosure, "idle");
                return;
            }

            if (!IsAuthenticated || _subs.IsEmpty || _rt.Telemetry.LatestAt == default) continue;
            var now = DateTimeOffset.UtcNow;
            var latest = _rt.Telemetry.Latest;
            foreach (var sub in _subs.Values)
            {
                if (now < sub.NextAt) continue;
                sub.NextAt = now.AddMilliseconds(sub.IntervalMs);
                await SendAsync(new Envelope
                {
                    T = Envelope.Event, Op = Ops.TelemetryFrame, Ts = _rt.Telemetry.LatestAt.ToUnixTimeMilliseconds(),
                    D = System.Text.Json.JsonSerializer.SerializeToElement(latest.Filter(sub.Metrics, sub.Id, ++sub.Seq), ProtocolJson.Options),
                });
            }
        }
    }

    // ── G/Ç ──────────────────────────────────────────────────────────
    private async Task<string?> ReceiveTextAsync(CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await _ws.ReceiveAsync(buffer, ct);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            var binary = r.MessageType == WebSocketMessageType.Binary;
            ms.Write(buffer, 0, r.Count);
            if (ms.Length > (binary && SharesScreen ? MaxFrameBytes : MaxMessageBytes)) { await CloseAsync(CloseCodes.ProtocolError, "message too large"); return null; }
            if (!r.EndOfMessage) continue;
            if (binary)
            {
                if (!OnBinary(ms.ToArray())) { await CloseAsync(CloseCodes.ProtocolError, "binary not expected"); return null; }
                _lastSeen = DateTimeOffset.UtcNow;
                ms.SetLength(0);
                continue;
            }
            return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
        }
    }

    public async Task SendAsync(Envelope env)
    {
        if (_ws.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(env.ToJson());
        await _sendLock.WaitAsync();
        try
        {
            if (_ws.State == WebSocketState.Open)
                await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, _cts.Token);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        finally { _sendLock.Release(); }
    }

    public Task CloseAsync(int code, string reason) => CloseAsync((WebSocketCloseStatus)code, reason);

    private async Task CloseAsync(WebSocketCloseStatus code, string reason)
    {
        try
        {
            if (_ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var t = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _ws.CloseOutputAsync(code, reason, t.Token);
            }
        }
        catch (Exception) { }
        // Kapanış kodunun istemciye ulaşması için karşı tarafın kapanış onayını kısa süre bekle,
        // ardından alıcı döngüsünü iptal et (iptal soketi hemen düşürür).
        _ = Task.Delay(TimeSpan.FromSeconds(1)).ContinueWith(_ => { try { _cts.Cancel(); } catch (ObjectDisposedException) { } });
    }

    internal Task PushAlertAsync(AlertEvent e) => e switch
    {
        AlertRaisedEvent r => SendAsync(Envelope.Evt(Ops.AlertRaised, r.Alert)),
        AlertClearedEvent c => SendAsync(Envelope.Evt(Ops.AlertCleared, c.Alert)),
        _ => Task.CompletedTask,
    };
}
