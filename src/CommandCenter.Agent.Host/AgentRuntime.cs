using System.Collections.Concurrent;
using System.Security.Cryptography.X509Certificates;
using CommandCenter.Agent.Host.Desktop;
using CommandCenter.Agent.Host.Network;
using CommandCenter.Agent.Host.Server;
using CommandCenter.Agent.Host.Telemetry;
using CommandCenter.Core.Alerts;
using CommandCenter.Core.Config;
using CommandCenter.Core.Devices;
using CommandCenter.Core.Layout;
using CommandCenter.Core.Macros;
using CommandCenter.Core.Net;
using CommandCenter.Core.Pairing;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Security;
using CommandCenter.Core.Transfers;

namespace CommandCenter.Agent.Host;

public sealed record ConnectedSession(string SessionId, string DeviceId, string DeviceName, string Transport, string Remote, DateTimeOffset Since, bool SharesScreen = false);

/// <summary>
/// Agent'ın kompozisyon kökü. Arayüz (WinUI) yalnızca bu sınıfla konuşur; sunucu, telemetri, eşleştirme,
/// aktarım ve masaüstü eylemleri burada bir araya gelir.
/// </summary>
public sealed class AgentRuntime : IAsyncDisposable
{
    private readonly ConcurrentDictionary<WsSession, byte> _sessions = new();
    private AgentServer? _server;
    private bool _updatesStarted;
    private MdnsAdvertiser? _mdns;

    public AgentPaths Paths { get; }
    public TimeProvider Clock { get; }
    public ConfigStore ConfigStore { get; }
    public AgentConfig Config => ConfigStore.Current;
    public DeviceRegistry Devices { get; }
    /// <summary>Telefonun sayfaları ve widget'ları.</summary>
    public PhoneLayoutStore Layout { get; }
    public X509Certificate2 Certificate { get; private set; }
    public string CertFingerprint { get; private set; }
    public byte[] CertFpBytes { get; private set; }
    public PairingManager Pairing { get; }
    public SessionStore Sessions { get; }
    public Authenticator Authenticator { get; }
    public FailureLimiter AuthLimiter { get; }
    public AlertEngine Alerts { get; }
    public TelemetryHub Telemetry { get; }
    public TransferManager Transfers { get; }
    public WindowsDesktop Desktop { get; } = new();
    public PointerControl Pointer { get; internal set; }
    public AppCatalog Catalog { get; }
    public MacroRunner Macros { get; }
    public AuditLog Audit { get; }
    public ClipboardService Clipboard { get; } = new();
    public ScreenCapture Screen { get; }
    public Updates.UpdateService Updates { get; }
    public ProcessService Processes { get; } = new();
    public IBluetooth Bluetooth { get; internal set; } = new BluetoothControl();
    /// <summary>Bu PC'deki Discord uygulaması. Ayarlar → Hizmetler'de bağlanana kadar hiçbir şey yapmaz.</summary>
    public Services.DiscordClient Discord { get; }
    /// <summary>Claude, Codex ve Antigravity'nin kalan kullanımı; yalnızca telefon sorunca okunur.</summary>
    public Services.QuotaService Quotas { get; internal set; }
    /// <summary>Bu PC'deki Zelora Tune; yalnızca telefon isteyince sorulur.</summary>
    public Services.ZeloraClient Zelora { get; internal set; } = new();
    /// <summary>Uygulaması olmayan telefona APK'yı QR ile indirtme bağlantıları.</summary>
    public InstallLinkServer InstallLinks { get; }
    /// <summary>Telefondan Windows kilidini açma (kilit ekranı bileşeniyle).</summary>
    public RemoteUnlock Unlock { get; }
    public FailureLimiter UnlockLimiter { get; }
    public AdbBridge? Adb { get; private set; }
    public AddressFilter AddressFilter { get; private set; }

    public bool IsRunning { get; private set; }
    public string? StartError { get; private set; }
    public string? MdnsError => _mdns?.LastError;

    public event Action? SessionsChanged;
    public event Action<AlertEvent>? AlertOccurred;
    public event Action<DeviceRecord, string>? PowerRequested;
    /// <summary>Ekran önizleme başladı/bitti ya da tek kare alındı (tepsi göstergesi ve bildirim için).</summary>
    public event Action<DeviceRecord, string>? ScreenActivity;

    /// <summary>Şu an ekranı izleyen cihazlar.</summary>
    public IReadOnlyList<string> ScreenViewers => _sessions.Keys.Where(s => s.IsStreaming && s.Device is not null).Select(s => s.Device!.Name).ToList();

    public AgentRuntime(AgentPaths? paths = null, TimeProvider? clock = null)
    {
        Paths = paths ?? AgentPaths.Default();
        Clock = clock ?? TimeProvider.System;
        Directory.CreateDirectory(Paths.Root);

        ConfigStore = new ConfigStore(Paths.Config);
        ConfigStore.Load();
        Devices = new DeviceRegistry(Paths.Devices);
        Layout = new PhoneLayoutStore(Paths.Layout);
        Certificate = IdentityStore.LoadOrCreate(Paths.Tls, Config.PcId);
        CertFpBytes = TlsIdentityFactory.SpkiSha256(Certificate);
        CertFingerprint = Base64Url.Encode(CertFpBytes);

        Audit = new AuditLog(Paths.Logs);
        Pairing = new PairingManager(Devices, Clock);
        Sessions = new SessionStore(Clock);
        Authenticator = new Authenticator(Devices, Clock);
        AuthLimiter = new FailureLimiter(Clock, 10, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15));
        Alerts = new AlertEngine(Config.AlertRules);
        Telemetry = new TelemetryHub(Alerts);
        Transfers = new TransferManager(Paths.Staging, () => Config.Transfers, Clock, MarkOfTheWeb.Apply);
        Catalog = new AppCatalog(() => Config, Paths.IconCache);
        Macros = new MacroRunner(Desktop, () => Config);
        Screen = new ScreenCapture(Desktop);
        Updates = new Updates.UpdateService(Paths.Root, () => Config.UpdateRepo);
        Discord = new Services.DiscordClient(Path.Combine(Paths.Root, "discord.bin"));
        Quotas = new Services.QuotaService(order: () => Config.QuotaOrder);
        InstallLinks = new InstallLinkServer(this);
        Unlock = new RemoteUnlock(() => Config.RemoteUnlock);
        UnlockLimiter = new FailureLimiter(Clock, 5, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(15));
        Unlock.LockChanged += OnLockChanged;
        Pointer = new PointerControl(new WindowsPointer(), () => Unlock.Locked);
        Unlock.Diagnostic += (text, ok) => Audit.Write("unlock.provider", null, text, ok);
        AddressFilter = new AddressFilter(Config.AllowRemote, Config.ExtraCidrs);

        Telemetry.Alert += OnAlert;
        Devices.DeviceUpdated += OnDeviceUpdated;
        Layout.Changed += () =>
        {
            foreach (var s in _sessions.Keys.Where(s => s.IsAuthenticated)) _ = s.SendAsync(Envelope.Evt(Ops.LayoutChanged));
        };
        ConfigStore.Changed += c =>
        {
            AddressFilter = new AddressFilter(c.AllowRemote, c.ExtraCidrs);
            Alerts.SetRules(c.AlertRules);
            Unlock.Apply();
            SyncLogonRegistration();
        };
        Devices.Changed += SyncLogonRegistration;
    }

    public async Task StartAsync()
    {
        try
        {
            _server = new AgentServer(this);
            await _server.StartAsync(Config.Port);
            IsRunning = true;
            StartError = null;
        }
        catch (Exception ex)
        {
            StartError = ex.InnerException?.Message ?? ex.Message;
            IsRunning = false;
            Audit.Write("server.start_failed", null, StartError, ok: false);
            return;
        }

        if (Config.MdnsEnabled)
        {
            _mdns = new MdnsAdvertiser();
            _mdns.Start(Config.PcName, Config.PcId, Base32Short(CertFpBytes), Config.Port);
        }
        if (Config.UsbEnabled) Adb = new AdbBridge(() => Config.AdbPath, Config.Port);
        if (!_updatesStarted) { _updatesStarted = true; Updates.StartBackgroundChecks(() => Config.AutoUpdateCheck); Unlock.Start(); SyncLogonRegistration(); Discord.Start(); }
        Audit.Write("server.started", null, $"port {Config.Port}");
    }

    private static string Base32Short(byte[] fp) => Base32.Encode(fp.AsSpan(0, 8));

    // ── Eşleştirme yardımcıları ───────────────────────────────────────
    public IReadOnlyList<EndpointInfo> Endpoints() =>
        LocalAddresses.Candidates().Select(a => new EndpointInfo(a.Address.ToString(), a.Kind)).ToList();

    /// <summary>
    /// Telefonun PC'yi kapalıyken uyandırabilmesi (Wake-on-LAN) için fiziksel Ethernet kartlarının MAC adresleri.
    /// Bağlı olan kart önce gelir. Wi-Fi kartları çoğu PC'de kapalıyken uyanmadığı için listelenmez.
    /// </summary>
    public static IReadOnlyList<string> WakeMacs()
    {
        try
        {
            return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Ethernet
                            or System.Net.NetworkInformation.NetworkInterfaceType.GigabitEthernet
                         && CommandCenter.Sensors.NetworkFilter.IsPhysical(n))
                .OrderByDescending(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                .Select(n => n.GetPhysicalAddress().ToString())
                .Where(m => m.Length == 12 && m != "000000000000")
                .Select(m => string.Join(":", Enumerable.Range(0, 6).Select(i => m.Substring(i * 2, 2))).ToLowerInvariant())
                .Distinct().ToList();
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { return []; }
    }

    public PairingTicket OpenPairing()
    {
        var hosts = LocalAddresses.Candidates().Select(a => a.Address.ToString()).Take(4).ToList();
        return Pairing.Open(Config.PcId, Config.PcName, hosts, Config.Port, CertFingerprint);
    }

    public string EndpointUri() =>
        PairingUri.BuildEndpoint(Config.PcId, Config.PcName,
            LocalAddresses.Candidates().Select(a => a.Address.ToString()).Take(4).ToList(), Config.Port, CertFingerprint);

    /// <summary>TLS kimliğini sıfırlar; tüm cihazlar yeniden eşleşmelidir.</summary>
    public async Task ResetIdentityAsync()
    {
        foreach (var d in Devices.All) Devices.Revoke(d.DeviceId);
        Certificate = IdentityStore.Reset(Paths.Tls, Config.PcId);
        CertFpBytes = TlsIdentityFactory.SpkiSha256(Certificate);
        CertFingerprint = Base64Url.Encode(CertFpBytes);
        Audit.Write("identity.reset");
        await RestartAsync();
    }

    public async Task RestartAsync()
    {
        await StopServerAsync();
        await StartAsync();
    }

    // ── Oturumlar ─────────────────────────────────────────────────────
    internal void Register(WsSession s) { _sessions[s] = 0; SessionsChanged?.Invoke(); }
    internal void Unregister(WsSession s) { if (_sessions.TryRemove(s, out _)) { RecomputeSampleInterval(); SessionsChanged?.Invoke(); } }

    public int SessionCount => _sessions.Count;

    /// <summary>Düzeni PC'den alan bağlı telefonlar. Bağlı ama burada sayılmayan telefonda uygulamanın eski sürümü vardır.</summary>
    public int LayoutClients => _sessions.Keys.Count(s => s.UsesLayout);

    public IReadOnlyList<ConnectedSession> ConnectedSessions =>
        _sessions.Keys.Where(s => s.IsAuthenticated)
            .Select(s => new ConnectedSession(s.SessionId!, s.Device!.DeviceId, s.Device.Name, s.Transport, s.RemoteAddress.ToString(), s.ConnectedAt, s.SharesScreen))
            .OrderBy(s => s.Since).ToList();

    internal void RecomputeSampleInterval()
    {
        var fastest = _sessions.Keys.Select(s => s.FastestInterval).Where(i => i is not null).DefaultIfEmpty(1000).Min() ?? 1000;
        Telemetry.SetSampleInterval(fastest);
    }

    public async Task SendToDeviceAsync(string deviceId, Envelope env)
    {
        foreach (var s in _sessions.Keys.Where(s => s.Device?.DeviceId == deviceId)) await s.SendAsync(env);
    }

    /// <summary>Bağlı telefondan ekranını ister; telefon her seferinde kullanıcısına sorar. Telefon bağlı değilse ya da uygulaması eskiyse null.</summary>
    /// <param name="answerLimit">Telefon isteği bu sürede hiç yanıtlamazsa vazgeçilir; soruyu sorduktan sonra süre işlemez.</param>
    public PhoneScreenStream? OpenPhoneScreen(string deviceId, int maxSide, int fps, int bitRate, TimeSpan? answerLimit = null) =>
        _sessions.Keys.Where(s => s.Device?.DeviceId == deviceId && s.SharesScreen).MaxBy(s => s.ConnectedAt)   // kopan eski bağlantı 45 sn listede kalabilir
            ?.OpenPhoneScreen(maxSide, fps, bitRate, answerLimit ?? TimeSpan.FromSeconds(10));

    // ── Açılışta telefondan giriş (CommandCenterLogon hizmetine kayıt) ──
    private string? _logonSignature;
    private readonly Lock _logonGate = new();

    /// <summary>Hizmet kaydının durumu (Ayarlar sayfası için); null = sorun yok.</summary>
    public string? LogonRegistrationError { get; private set; }

    /// <summary>"Kilit açma" izinli cihazları ve PC kimliğini oturum açma hizmetine bırakır ya da kaydı siler.</summary>
    public void SyncLogonRegistration()
    {
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
        if (sid is null) return;
        lock (_logonGate)
        {
            try
            {
                var c = Config;
                if (!c.RemoteUnlock || !c.BootUnlock)
                {
                    if (_logonSignature != "off") { Logon.LogonRegistry.Remove(sid); _logonSignature = "off"; }
                    LogonRegistrationError = null;
                    return;
                }
                var devices = Devices.All.Where(d => d.Has(Scopes.Unlock))
                    .Select(d => new Logon.LogonDevice(d.DeviceId, d.Name, d.PublicKey)).OrderBy(d => d.DeviceId).ToList();
                var signature = string.Join("|", [c.PcId, c.PcName, c.Port.ToString(), c.AllowRemote.ToString(), CertFingerprint,
                    .. c.ExtraCidrs, .. devices.Select(d => d.DeviceId + ":" + d.PublicKey + ":" + d.Name)]);
                if (signature == _logonSignature && Logon.LogonRegistry.Exists(sid)) return;
                Logon.LogonRegistry.Write(new Logon.LogonRegistration(sid, c.PcId, c.PcName, c.Port, c.AllowRemote, c.ExtraCidrs,
                    devices, DateTimeOffset.UtcNow), Certificate);
                _logonSignature = signature;
                LogonRegistrationError = devices.Count == 0 ? "Henüz 'Kilit açma' izni olan bir telefon yok." : null;
                Audit.Write("logon.registered", null, $"{devices.Count} cihaz");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
            {
                LogonRegistrationError = "Açılış kaydı yazılamadı: " + e.Message;
                _logonSignature = null;
            }
        }
    }

    private void OnLockChanged(bool locked)
    {
        if (Unlock.Enabled) Audit.Write(locked ? "session.locked" : "session.unlocked", null, null);
        var evt = Envelope.Evt(Ops.SessionLock, new SessionLockEvt(locked, Unlock.Available));
        foreach (var s in _sessions.Keys.Where(s => s.Device?.Has(Scopes.Unlock) == true)) _ = s.SendAsync(evt);
    }

    private void OnAlert(AlertEvent e)
    {
        AlertOccurred?.Invoke(e);
        if (e is AlertRaisedEvent r) Audit.Write("alert.raised", null, $"{r.Alert.RuleId} {r.Alert.Metric}={r.Alert.Value}");
        foreach (var s in _sessions.Keys.Where(s => s.Device?.Has(Scopes.TelemetryRead) == true)) _ = s.PushAlertAsync(e);
    }

    private void OnDeviceUpdated(DeviceRecord d)
    {
        if (!d.Revoked)
        {
            // İzinler oturum açılırken bildirilir: değişince telefon hemen yeniden bağlanıp yenisini öğrenir.
            foreach (var s in _sessions.Keys.Where(s => s.Device?.DeviceId == d.DeviceId && !s.GrantedScopes.ToHashSet().SetEquals(d.Scopes)))
                _ = s.CloseAsync(1001, "permissions changed");
            return;
        }
        Sessions.RevokeDevice(d.DeviceId);
        foreach (var s in _sessions.Keys.Where(s => s.Device?.DeviceId == d.DeviceId)) _ = s.CloseAsync(CloseCodes.AuthFailed, "revoked");
        Audit.Write("device.revoked", d.DeviceId, d.Name);
    }

    internal void NotifyPower(DeviceRecord d, string action) => PowerRequested?.Invoke(d, action);
    internal void NotifyScreen(DeviceRecord d, string what) => ScreenActivity?.Invoke(d, what);

    // ── Uyarı kuralları ───────────────────────────────────────────────
    internal AlertRules SetAlertRule(AlertRule rule, string? deviceId)
    {
        AlertEngine.Validate(rule);
        ConfigStore.Update(c =>
        {
            c.AlertRules.RemoveAll(r => r.RuleId == rule.RuleId);
            c.AlertRules.Add(rule);
        });
        Audit.Write("alerts.set", deviceId, $"{rule.RuleId} {rule.Metric} {rule.Op} {rule.Value}");
        return new AlertRules(Alerts.Rules);
    }

    internal AlertRules DeleteAlertRule(string ruleId, string? deviceId)
    {
        if (Config.AlertRules.All(r => r.RuleId != ruleId)) throw new ProtocolException(ErrorCodes.NotFound, "kural bulunamadı");
        ConfigStore.Update(c => c.AlertRules.RemoveAll(r => r.RuleId == ruleId));
        Audit.Write("alerts.delete", deviceId, ruleId);
        return new AlertRules(Alerts.Rules);
    }

    // ── Bilgi ─────────────────────────────────────────────────────────
    public IReadOnlyList<string> Caps()
    {
        var caps = new List<string>(Telemetry.Caps()) { "media", "power", "apps", "macros", "files", "clipboard", "screen.capture", "screen.stream", "update", "layout", "pointer", "processes", "bluetooth", "discord", "quota", "zelora" };
        if (Adb?.Status == "ok") caps.Add("usb.adb");
        if (Unlock.Available) caps.Add("unlock");
        // Açılışta telefondan giriş hazır: telefon bunu hatırlar ve PC'ye ulaşamadığında "Telefondan giriş yap"ı gösterir.
        if (Unlock.Available && Config.BootUnlock && LogonRegistrationError is null
            && System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value is { } sid && Logon.LogonRegistry.Exists(sid))
            caps.Add(Logon.LogonServer.Cap);
        return caps;
    }

    public SystemInfo SystemInfo()
    {
        var ram = Telemetry.Latest.Ram;
        return new SystemInfo(Config.PcName, Environment.OSVersion.VersionString, Telemetry.CpuName, Environment.ProcessorCount,
            ram?.TotalMb, Telemetry.GpuNames, Telemetry.Latest.Disk?.Select(d => d.Id).ToList() ?? [],
            Environment.TickCount64 / 1000, Caps(), Endpoints(), WakeMacs());
    }

    private async Task StopServerAsync()
    {
        foreach (var s in _sessions.Keys) await s.CloseAsync(1001, "server restart");
        if (_server is not null) { await _server.DisposeAsync(); _server = null; }
        _mdns?.Dispose(); _mdns = null;
        Adb?.Dispose(); Adb = null;
        IsRunning = false;
    }

    public async ValueTask DisposeAsync()
    {
        await StopServerAsync();
        Telemetry.Dispose();
        Clipboard.Dispose();
        await InstallLinks.DisposeAsync();
        await Unlock.DisposeAsync();
        Pointer.Dispose();
        await Discord.DisposeAsync();
        Quotas.Dispose();
        Updates.Dispose();
    }
}

internal static class MarkOfTheWeb
{
    /// <summary>Gelen dosyaya Zone.Identifier (ZoneId=3) ekler; SmartScreen korumasını devreye sokar.</summary>
    public static void Apply(string path) =>
        File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=ccbridge://device\r\n");
}
