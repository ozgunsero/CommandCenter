namespace CommandCenter.Core.Protocol;

public static class ProtocolInfo
{
    public const int Version = 1;
    public const int MinVersion = 1;
    public const int DefaultPort = 47820;
    public const string ServiceType = "_ccbridge._tcp";
    public const string PairLabel = "ccbridge-pair-v1";
    public const string AuthLabel = "ccbridge-auth-v1";
}

public static class Ops
{
    public const string Hello = "hello";
    public const string PairRequest = "pair.request";
    public const string PairPending = "pair.pending";
    public const string AuthResponse = "auth.response";
    public const string AuthRefresh = "auth.refresh";
    public const string SessionResume = "session.resume";
    public const string Ping = "ping";
    public const string Pong = "pong";

    public const string SystemInfo = "system.info";
    public const string TelemetrySubscribe = "telemetry.subscribe";
    public const string TelemetryUpdate = "telemetry.update";
    public const string TelemetryUnsubscribe = "telemetry.unsubscribe";
    public const string TelemetrySnapshot = "telemetry.snapshot";
    public const string TelemetryFrame = "telemetry.frame";

    public const string AlertsList = "alerts.list";
    public const string AlertsSet = "alerts.set";
    public const string AlertsDelete = "alerts.delete";
    public const string AlertsActive = "alerts.active";
    public const string AlertRaised = "alert.raised";
    public const string AlertCleared = "alert.cleared";

    public const string AppsList = "apps.list";
    public const string AppsLaunch = "apps.launch";
    public const string WindowsList = "windows.list";
    public const string WindowsFocus = "windows.focus";
    public const string WindowsAction = "windows.action";
    public const string MacrosList = "macros.list";
    public const string MacrosRun = "macros.run";
    public const string MacroProgress = "macro.progress";
    public const string MacroDone = "macro.done";
    public const string MediaKey = "media.key";
    public const string AudioGet = "audio.get";
    public const string AudioSet = "audio.set";
    public const string MediaGet = "media.get";
    public const string MediaVolume = "media.volume";
    public const string AudioDevice = "audio.device";
    public const string PowerAction = "power.action";
    public const string SessionLock = "session.lock";
    public const string SessionUnlock = "session.unlock";

    public const string TransferSaved = "transfer.saved";

    public const string ClipboardGet = "clipboard.get";
    public const string ClipboardSet = "clipboard.set";
    public const string ClipboardWatch = "clipboard.watch";
    public const string ClipboardChanged = "clipboard.changed";
    public const string InputText = "input.text";
    public const string InputPointer = "input.pointer";

    public const string ScreenSources = "screen.sources";
    public const string ScreenCapture = "screen.capture";
    public const string ScreenStreamStart = "screen.stream.start";
    public const string ScreenStreamStop = "screen.stream.stop";
    public const string ScreenAck = "screen.ack";
    public const string ScreenStreamEnded = "screen.stream.ended";

    // Telefonun ekranı PC'de: yukarıdakinin tersi. PC'nin istekleri olaydır, telefon durumunu istekle bildirir.
    public const string PhoneScreenStart = "phone.screen.start";
    public const string PhoneScreenStop = "phone.screen.stop";
    public const string PhoneScreenAck = "phone.screen.ack";
    public const string PhoneScreenState = "phone.screen.state";

    public const string UpdateInfo = "update.info";

    public const string ProcessesList = "processes.list";
    public const string ProcessesEnd = "processes.end";
    public const string BluetoothGet = "bluetooth.get";
    public const string BluetoothSet = "bluetooth.set";
    public const string DiscordGet = "discord.get";
    public const string DiscordAct = "discord.act";
    public const string QuotaGet = "quota.get";
    public const string ZeloraStatus = "zelora.status";
    public const string ZeloraMode = "zelora.mode";
    public const string ZeloraBoost = "zelora.boost";

    public const string LayoutGet = "layout.get";
    public const string LayoutChanged = "layout.changed";
}

public static class Scopes
{
    public const string TelemetryRead = "telemetry.read";
    public const string AppsLaunch = "apps.launch";
    public const string MacrosRun = "macros.run";
    public const string MediaControl = "media.control";
    public const string PowerControl = "power.control";
    public const string FilesWrite = "files.write";
    public const string ClipboardRw = "clipboard.rw";
    public const string ScreenView = "screen.view";
    public const string ConfigAlerts = "config.alerts";
    /// <summary>Telefondan Windows kilidini açma. Varsayılan olarak kapalı; PC ayarında da ayrıca açılmalı.</summary>
    public const string Unlock = "pc.unlock";
    /// <summary>Touchpad: telefondan fareyi yönetme. Varsayılan olarak kapalı.</summary>
    public const string InputControl = "input.control";
    /// <summary>İşlem sonlandırma ve Bluetooth'u açıp kapatma. Varsayılan olarak kapalı.</summary>
    public const string PcManage = "pc.manage";
    /// <summary>Discord: ses kanalı düğmeleri, bildirim ve iletiler. Varsayılan olarak kapalı.</summary>
    public const string DiscordUse = "discord.use";
    /// <summary>Zelora Tune: oyun modu, çalışma modu ve hızlandırma. Varsayılan olarak kapalı.</summary>
    public const string ZeloraControl = "zelora.control";

    public static readonly IReadOnlyList<string> All =
    [
        TelemetryRead, AppsLaunch, MacrosRun, MediaControl, PowerControl,
        FilesWrite, ClipboardRw, ScreenView, ConfigAlerts, Unlock, InputControl, PcManage, DiscordUse, ZeloraControl,
    ];

    /// <summary>Eşleştirme diyaloğunda varsayılan olarak işaretli olanlar (03-guvenlik.md §4).</summary>
    public static readonly IReadOnlyList<string> Defaults =
    [
        TelemetryRead, AppsLaunch, MacrosRun, MediaControl, FilesWrite, ConfigAlerts,
    ];

    public static bool IsKnown(string s) => All.Contains(s);
}

public static class ErrorCodes
{
    public const string BadRequest = "bad_request";
    public const string Unauthenticated = "unauthenticated";
    public const string ScopeDenied = "scope_denied";
    public const string NotFound = "not_found";
    public const string Conflict = "conflict";
    public const string Unsupported = "unsupported";
    public const string RateLimited = "rate_limited";
    public const string InsufficientStorage = "insufficient_storage";
    public const string Internal = "internal";
    public const string WrongPassword = "wrong_password";
    public const string NotLocked = "not_locked";
    public const string Unavailable = "unavailable";
}

public static class CloseCodes
{
    public const int ProtocolError = 4400;
    public const int AuthFailed = 4401;
    public const int PairingClosed = 4403;
    public const int HandshakeTimeout = 4408;
    public const int UnsupportedVersion = 4426;
    public const int RateLimited = 4429;
}
