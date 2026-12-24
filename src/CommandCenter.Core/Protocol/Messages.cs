using System.Text.Json.Serialization;

namespace CommandCenter.Core.Protocol;

// ── Ortak ─────────────────────────────────────────────────────────────
public sealed record ErrorBody(string Code, string? Message = null, bool Retry = false, long? RetryAfterMs = null);
public sealed record Empty;

// ── El sıkışma / eşleştirme / oturum ─────────────────────────────────
public sealed record ProtoRange(int Min, int Max);

public sealed record Hello(string PcId, string PcName, ProtoRange Proto, string ServerNonce, IReadOnlyList<string> Caps);

public sealed record PairRequest(
    string PairingToken, string DevicePubkey, string DeviceName, string DeviceModel, string? OsVersion, string Sig);

public sealed record PairPending(string VerifyCode);

public sealed record EndpointInfo(string Addr, string Kind);

public sealed record PairResult(string DeviceId, IReadOnlyList<string> Scopes, string PcName, IReadOnlyList<EndpointInfo> Endpoints);

/// <param name="Caps">Telefon uygulamasının yapabildikleri (<see cref="PhoneCaps"/>); eski uygulama göndermez.</param>
public sealed record AuthResponse(string DeviceId, string ClientNonce, long Ts, string Sig, int Proto, IReadOnlyList<string>? Caps = null);

public sealed record SessionReady(string SessionId, string SessionToken, int ExpiresIn, IReadOnlyList<string> Scopes, IReadOnlyList<string> Caps);

public sealed record AuthRefreshed(string SessionToken, int ExpiresIn);

// ── Telemetri ─────────────────────────────────────────────────────────
public sealed record TelemetrySubscribe(int IntervalMs, IReadOnlyList<string> Metrics);
public sealed record TelemetrySubscribed(string SubId, int IntervalMs);
public sealed record TelemetryUpdate(string SubId, int IntervalMs);
public sealed record TelemetryUnsubscribe(string SubId);

public sealed record TelemetryFrame
{
    public string? SubId { get; init; }
    public long Seq { get; init; }
    public CpuMetrics? Cpu { get; init; }
    public IReadOnlyList<GpuMetrics>? Gpu { get; init; }
    public RamMetrics? Ram { get; init; }
    public IReadOnlyList<DiskMetrics>? Disk { get; init; }
    public IReadOnlyList<NetMetrics>? Net { get; init; }

    /// <summary>İstenen metrik gruplarına göre süzülmüş kopya.</summary>
    public TelemetryFrame Filter(IReadOnlyCollection<string> metrics, string subId, long seq) => this with
    {
        SubId = subId,
        Seq = seq,
        Cpu = metrics.Contains("cpu") ? Cpu : null,
        Gpu = metrics.Contains("gpu") ? Gpu : null,
        Ram = metrics.Contains("ram") ? Ram : null,
        Disk = metrics.Contains("disk") ? Disk : null,
        Net = metrics.Contains("net") ? Net : null,
    };
}

public sealed record CpuMetrics
{
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? Load { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? Temp { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? ClockMhz { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? PowerW { get; init; }
    public IReadOnlyList<double?>? Cores { get; init; }
}

public sealed record GpuMetrics
{
    public required string Id { get; init; }
    public string? Name { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? Load { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? Temp { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? VramUsedMb { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? VramTotalMb { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? PowerW { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? FanPct { get; init; }
}

public sealed record RamMetrics
{
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? UsedMb { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? TotalMb { get; init; }
}

public sealed record DiskMetrics
{
    public required string Id { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? UsedPct { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? ReadBps { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? WriteBps { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? Temp { get; init; }
}

public sealed record NetMetrics
{
    public required string Id { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? RxBps { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? TxBps { get; init; }
}

public sealed record SystemInfo(
    string PcName, string OsVersion, string? CpuName, int LogicalCores, double? RamTotalMb,
    IReadOnlyList<string> Gpus, IReadOnlyList<string> Disks, long UptimeS, IReadOnlyList<string> Caps,
    IReadOnlyList<EndpointInfo>? Endpoints = null,    // telefon, LAN'dayken PC'nin VPN (Tailscale) adresini de öğrenir
    IReadOnlyList<string>? WakeMacs = null);          // Wake-on-LAN için fiziksel Ethernet kart adresleri (aa:bb:cc:dd:ee:ff)

// ── Uyarılar ──────────────────────────────────────────────────────────
public sealed record AlertRule
{
    public required string RuleId { get; init; }
    public required string Metric { get; init; }
    public required string Op { get; init; }
    public required double Value { get; init; }
    public int ForMs { get; init; } = 5000;
    public double? ClearBelow { get; init; }
    public string Severity { get; init; } = "warn";
    public bool Enabled { get; init; } = true;
}

public sealed record AlertRules(IReadOnlyList<AlertRule> Rules);
public sealed record AlertDelete(string RuleId);
public sealed record AlertRaised(string RuleId, string Metric, double Value, double Threshold, string Severity, long Since);
public sealed record AlertCleared(string RuleId, double? Value, long DurationMs);
public sealed record AlertsActive(IReadOnlyList<AlertRaised> Active);

// ── Uygulama / pencere / makro / medya / güç ──────────────────────────
public sealed record AppInfo(string AppId, string Name, string Kind, string? IconUrl, bool Running, bool Pinned, IReadOnlyList<string> ArgsProfiles);
public sealed record AppsList(IReadOnlyList<AppInfo> Apps);
public sealed record AppsLaunch(string AppId, string? ArgsProfile);
public sealed record LaunchResult(int? Pid);

public sealed record WindowInfo(long Hwnd, string Title, string? AppId, int Pid, bool Minimized);
public sealed record WindowsList(IReadOnlyList<WindowInfo> Windows);
public sealed record WindowFocus(long Hwnd);
public sealed record WindowActionReq(long Hwnd, string Action);

public sealed record MacroInfo(string MacroId, string Name, string? Icon, string ColorRole, int StepCount, bool HasCommandSteps);
public sealed record MacrosList(IReadOnlyList<MacroInfo> Macros);
public sealed record MacrosRun(string MacroId);
public sealed record MacroRunStarted(string RunId);
public sealed record MacroProgress(string RunId, int Step, int Total);
public sealed record MacroDone(string RunId, bool Ok, string? Error);

public sealed record MediaKeyReq(string Key);
public sealed record AudioState(int Volume, bool Muted, string? DeviceName);
public sealed record AudioSetReq(int? Volume, bool? Muted);
// Medya kartı: şu an çalan (status: playing | paused | stopped), oynatıcının kendi sesi, sistem sesi ve çıkış aygıtları
public sealed record NowPlaying(string? Title, string? Artist, string? App, string Status);
public sealed record PlayerVolume(int Volume, bool Muted, string? App);
public sealed record AudioDevice(string Id, string Name, bool IsDefault);
public sealed record MediaStatus(NowPlaying? Now, PlayerVolume? Player, AudioState System, IReadOnlyList<AudioDevice> Devices);
public sealed record AudioDeviceSet(string Id);
/// <summary>PC kilitlendi / kilit açıldı. <c>CanUnlock</c>: telefondan kilit açma bu PC'de hazır.</summary>
public sealed record SessionLockEvt(bool Locked, bool CanUnlock);
public sealed record SessionUnlockReq(string Password);
public sealed record PowerActionReq(string Action, bool Confirm, int? DelayS);

// ── Dosya aktarımı (HTTPS) ────────────────────────────────────────────
public sealed record TransferCreate(
    string ClientRef, string Name, long Size, string? Mime, string? Sha256,
    string Category, DateTimeOffset? CapturedAt, string? Source);

public sealed record TransferCreated(string TransferId, long Offset, int ChunkSize, DateTimeOffset ExpiresAt);
public sealed record TransferCompleted(string FinalPathDisplay, string SavedName, long Size);
public sealed record TransferSavedEvt(string TransferId, string SavedName, string FolderLabel);

// ── Pano ve metin (04-protokol.md §7) ────────────────────────────────
public sealed record ClipboardContent(string Kind, string? Text, int? Length);   // kind: text | url | image | empty
public sealed record ClipboardSet(string Text);
public sealed record ClipboardWatch(bool Enabled);
public sealed record ClipboardChanged(string Kind, string? Preview, int Length);
public sealed record InputText(string Text, bool Enter = false);
/// <summary>Touchpad. <paramref name="Action"/>: move (piksel), scroll (tekerlek birimi; 120 = bir diş), down, up, click.</summary>
public sealed record PointerInput(string Action, int Dx = 0, int Dy = 0, string Button = "left");
/// <param name="Screen">İmlecin bulunduğu ekran, 1'den başlar.</param>
/// <param name="Blocked">İmlecin altındaki pencere yönetici yetkisiyle çalışıyor; Windows tıklamayı iletmez.</param>
public sealed record PointerState(int Screen, int Screens, bool Blocked = false);

// ── Ekran (04-protokol.md §8) ────────────────────────────────────────
public sealed record ScreenSource(string SourceId, string Kind, string Title, int Width, int Height, bool Primary);
public sealed record ScreenSources(IReadOnlyList<ScreenSource> Sources);
public sealed record ScreenCaptureReq(string SourceId, string? Format, int? MaxW);
public sealed record ScreenCaptureRes(string ImageUrl, int Width, int Height, string Format);
public sealed record ScreenStreamStart(string SourceId, int Fps = 2, int MaxW = 1280, int Quality = 60);
public sealed record ScreenStreamStarted(int StreamId, int Fps, int MaxW);
public sealed record ScreenStreamStop(int StreamId);
public sealed record ScreenAck(int StreamId, long Seq);
public sealed record ScreenStreamEnded(int StreamId, string Reason);

// ── Telefonun ekranı PC'de (04-protokol.md §8.1) ─────────────────────
public static class PhoneCaps
{
    /// <summary>Telefon kendi ekranını gönderebilir.</summary>
    public const string Screen = "phone.screen";
}

/// <param name="MaxSide">Görüntünün uzun kenarı en çok bu kadar piksel.</param>
public sealed record PhoneScreenStart(int StreamId, int MaxSide, int Fps, int BitRate);
public sealed record PhoneScreenStop(int StreamId);
public sealed record PhoneScreenAck(int StreamId, long Seq);
/// <param name="State">"asking" (telefon soruyor), "live" ya da "ended".</param>
/// <param name="Reason">asking: "app" | "notification" (soru nerede). ended: "denied" | "stopped" | "hidden" | "failed".</param>
public sealed record PhoneScreenState(int StreamId, string State, string? Reason = null, string? Message = null);

// ── Güncellemeler (PC üzerinden dağıtım) ─────────────────────────────
/// <summary>PC'nin ve telefona sunulan APK'nın güncelleme durumu. <c>android</c> yalnızca PC'de doğrulanmış bir APK varsa dolu.</summary>
public sealed record UpdateInfo(PcUpdateInfo Pc, AndroidUpdateInfo? Android);
public sealed record PcUpdateInfo(string Current, string? Latest, bool UpdateAvailable, long? CheckedAt);
public sealed record AndroidUpdateInfo(string Version, long Size, string Sha256, string Url, string? Notes);

// ── İşlemler, Bluetooth ──────────────────────────────────────────────
/// <param name="Sort">"cpu" | "mem"</param>
public sealed record ProcessListReq(int Max = 200, string Sort = "cpu");
/// <summary>Aynı adlı işlemlerin toplamı. <paramref name="Cpu"/> bütün işlemcinin yüzdesidir.</summary>
/// <param name="CanEnd">Windows'un ve CommandCenter'ın kendi işlemleri sonlandırılamaz.</param>
public sealed record ProcessItem(string Name, string Title, int Count, double Cpu, double MemMb, bool CanEnd);
public sealed record ProcessList(IReadOnlyList<ProcessItem> Processes, int Total);
public sealed record ProcessEndReq(string Name, bool Confirm);
public sealed record ProcessEnded(int Ended, int Failed);

/// <param name="Available">PC'de Bluetooth var. false ise <paramref name="Message"/> nedenini söyler.</param>
public sealed record BluetoothState(bool Available, bool On, IReadOnlyList<string> Devices, string? Message = null);
public sealed record BluetoothSet(bool On);

// ── Discord ──────────────────────────────────────────────────────────
/// <summary>İletiler ve kanal listesi yalnızca istenince gönderilir.</summary>
public sealed record DiscordGet(bool Channels = false, bool Chat = false);
/// <param name="Action">mute, deafen (<paramref name="On"/>), leave, join (<paramref name="Channel"/>), chat (gösterilecek yazı kanalı; boşsa bulunulan ses kanalı), clear (bildirimler)</param>
public sealed record DiscordActReq(string Action, bool? On = null, string? Channel = null);
/// <param name="Status">off (ayarlanmamış) | not_running | waiting (Discord'da onay bekliyor) | refused | error | ready</param>
public sealed record DiscordState(string Status, string? Message = null, string? User = null, bool Muted = false, bool Deafened = false,
    DiscordVoice? Voice = null, IReadOnlyList<DiscordServer>? Servers = null, IReadOnlyList<DiscordNote>? Notes = null, DiscordChat? Chat = null);
public sealed record DiscordVoice(string Id, string Name, string? Server, IReadOnlyList<DiscordMember> Members);
public sealed record DiscordMember(string Id, string Name, bool Muted, bool Deafened);
public sealed record DiscordServer(string Id, string Name, IReadOnlyList<DiscordChannel> Voice, IReadOnlyList<DiscordChannel> Text);
public sealed record DiscordChannel(string Id, string Name);
public sealed record DiscordNote(string Id, long Ts, string Title, string Body);
/// <param name="FollowsVoice">Kanal seçilmedi; bulunulan ses kanalının yazışması.</param>
/// <param name="Message">İletiler gösterilemiyorsa nedeni.</param>
public sealed record DiscordChat(string? Channel, string? Name, string? Server, bool FollowsVoice, IReadOnlyList<DiscordMessage> Messages, string? Message = null);
public sealed record DiscordMessage(string Id, string Author, string Text, long Ts, int Attachments = 0);

// ── AI kotaları ──────────────────────────────────────────────────────
/// <param name="Provider">claude | codex | antigravity; boşsa hepsi.</param>
public sealed record QuotaGet(string? Provider = null, bool Refresh = false);
public sealed record QuotaState(IReadOnlyList<QuotaProvider> Providers);
/// <param name="Status">loading | ok | missing (kurulu değil) | sign_in | error</param>
/// <param name="UpdatedAt"><paramref name="Limits"/>'in okunduğu an (Unix ms).</param>
public sealed record QuotaProvider(string Id, string Name, string Status, IReadOnlyList<QuotaLimit> Limits, string? Message = null, string? Plan = null, long? UpdatedAt = null);
/// <param name="ResetsAt">Unix ms.</param>
/// <param name="ResetText">Kaynak yenilenme anını yalnızca yazıyla veriyorsa.</param>
public sealed record QuotaLimit(string Label, double UsedPct, long? ResetsAt = null, string? ResetText = null);

// ── Zelora Tune ──────────────────────────────────────────────────────
/// <param name="Status">ready | busy (başka işlem sürüyor) | not_running | disabled (Zelora'nın ayarlarında CommandCenter'a izin verilmemiş)</param>
/// <param name="Mode">none | game | work; yalnızca ready ve busy'de dolu.</param>
/// <param name="Message">Zelora'nın kendi dilinde kısa sonuç metni.</param>
public sealed record ZeloraState(string Status, string? Mode = null, string? Version = null, string? Message = null);
/// <param name="Mode">game | work. Biri açılırken Zelora ötekini kapatır.</param>
public sealed record ZeloraMode(string Mode, bool On);

// ── Telefon düzeni ───────────────────────────────────────────────────
/// <summary>Bu PC'nin telefon düzeni. Değişince telefona gövdesiz <c>layout.changed</c> gider, telefon yeniden ister.</summary>
public sealed record LayoutState(Layout.LayoutDoc Layout);
