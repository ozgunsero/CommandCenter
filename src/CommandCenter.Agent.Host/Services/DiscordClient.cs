using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipes;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Agent.Host.Services;

/// <summary>
/// Bu PC'deki Discord uygulamasıyla yerel bağlantı (RPC). Kullanıcının kendi Discord uygulama kaydı (Client ID ve Secret) gerekir;
/// izin bir kez Discord'un içinde onaylanır. Anahtarlar DPAPI ile şifreli tutulur; ileti metinleri yalnızca bellektedir, günlüğe yazılmaz.
/// PhoneBox'ın DiscordMonitor'ünden uyarlanmıştır (MIT, © 2026 Ersin KOÇ; THIRD-PARTY-NOTICES.md).
/// </summary>
public sealed partial class DiscordClient(string path, HttpMessageHandler? http = null, Func<CancellationToken, Task<Stream>>? open = null) : IAsyncDisposable
{
    public const string Redirect = "http://127.0.0.1";
    private const string MessagesScope = "messages.read";
    private static readonly string[] BaseScopes = ["rpc", "rpc.voice.read", "rpc.voice.write", "rpc.notifications.read"];
    private const int MaxNotes = 20, MaxMessages = 30;

    private sealed record Saved(string ClientId, string Secret, string? Access = null, string? Refresh = null, long Expires = 0, string? Scope = null);

    /// <summary>Kullanıcı reddetti ya da anahtarlar yanlış: ayarlar değişmeden yeniden sormak yalnızca rahatsız eder.</summary>
    private sealed class RefusedException(string message) : Exception(message);
    private sealed class RpcException(string message) : Exception(message);

    private readonly HttpClient _http = http is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(15) } : new HttpClient(http);
    private readonly Func<CancellationToken, Task<Stream>> _open = open ?? OpenPipeAsync;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _send = new(1, 1);
    private readonly SemaphoreSlim _changed = new(0, 1), _poll = new(0, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly Lock _lock = new();
    private CancellationTokenSource? _connection;
    private Task? _run;
    private Stream? _io;

    // _lock ile korunur
    private DiscordState _state = new("off");
    private IReadOnlyList<DiscordServer> _servers = [];
    private readonly List<DiscordNote> _notes = [];
    private string? _chatChannel;
    private DiscordChat? _chat;
    private bool _canRead;
    private int _voiceRev;
    private long _askedAt, _chatAskedAt;

    /// <summary>Durum değişti (PC'nin Ayarlar sayfası için).</summary>
    public event Action? Changed;
    public string Status { get { lock (_lock) return _state.Status; } }
    public string? StatusMessage { get { lock (_lock) return _state.Message; } }
    public string? User { get { lock (_lock) return _state.User; } }

    // ── Kayıt ─────────────────────────────────────────────────────────
    private static readonly byte[] Entropy = "ccbridge-discord-v1"u8.ToArray();

    public bool Configured => File.Exists(path);
    public string? ClientId => Load()?.ClientId;

    private Saved? Load()
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Saved>(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser)) : null; }
        catch (Exception e) when (e is CryptographicException or JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    private void Save(Saved s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(s), Entropy, DataProtectionScope.CurrentUser));
    }

    /// <summary>Discord uygulama kaydını saklar ve hemen bağlanır (Discord'da onay penceresi açılır).</summary>
    public void Configure(string clientId, string secret) { lock (_lock) { Save(new Saved(clientId.Trim(), secret.Trim())); Restart(); } }

    /// <summary>Kaydı ve oturumu bu PC'den siler. Discord'daki izin ayrıca Ayarlar → Yetkili Uygulamalar'dan kaldırılabilir.</summary>
    public void Forget() { lock (_lock) { if (File.Exists(path)) File.Delete(path); Restart(); } }

    /// <summary>Reddedilen ya da kopan bağlantıyı yeniden dener.</summary>
    public void Restart()
    {
        lock (_lock) { _connection?.Cancel(); Kick(_changed); }
    }

    private static void Kick(SemaphoreSlim s) { try { s.Release(); } catch (SemaphoreFullException) { } }

    // ── Bağlantı döngüsü ──────────────────────────────────────────────
    public void Start() => _run ??= Task.Run(() => LoopAsync(_cts.Token));

    private void Set(DiscordState s) { lock (_lock) _state = s; Changed?.Invoke(); }

    private async Task LoopAsync(CancellationToken stop)
    {
        var failures = 0;
        while (!stop.IsCancellationRequested)
        {
            using var c = CancellationTokenSource.CreateLinkedTokenSource(stop);
            Saved? saved;
            // Buraya kadarki değişiklikler zaten okunan kayıttadır; artakalan işaret reddedilen izni yeniden sordururdu.
            lock (_lock) { _connection = c; _changed.Wait(0, CancellationToken.None); saved = Load(); }
            var wait = Timeout.InfiniteTimeSpan;
            try
            {
                if (saved is null) Set(new("off", "Discord bu PC'de ayarlanmamış."));
                else { await ConnectAsync(saved, () => failures = 0, c.Token); throw new IOException(); }
            }
            catch (OperationCanceledException) when (c.IsCancellationRequested) { wait = TimeSpan.Zero; }
            catch (RefusedException e) { Set(new("refused", e.Message)); }
            catch (Exception e)
            {
                // Discord kapalıyken 5, 10, 20, en çok 30 saniyede bir bakılır.
                wait = TimeSpan.FromSeconds(Math.Min(30, 5 * Math.Pow(2, failures++)));
                Set(e is IOException or TimeoutException ? new("not_running", "Discord PC'de açık değil.")
                    : e is UnauthorizedAccessException ? new("error", "Discord'a erişilemedi; yönetici olarak çalışıyor olabilir.")
                    : new("error", e.Message));
            }
            finally
            {
                lock (_lock) { _connection = null; _servers = []; _notes.Clear(); _chat = null; _chatChannel = null; _canRead = false; }
            }
            try { if (wait != TimeSpan.Zero) await _changed.WaitAsync(wait, stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    private static async Task<Stream> OpenPipeAsync(CancellationToken ct)
    {
        for (var i = 0; i < 10; i++)
        {
            // Olmayan boruya bağlanmayı beklemek yerine önce adına bakılır.
            if (Directory.GetFiles(@"\\.\pipe\", $"discord-ipc-{i}").Length == 0) continue;
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try { await pipe.ConnectAsync(1000, ct); return pipe; }
            catch (Exception e) when (e is IOException or TimeoutException) { await pipe.DisposeAsync(); }
            catch { await pipe.DisposeAsync(); throw; }
        }
        throw new IOException("Discord açık değil");
    }

    private async Task ConnectAsync(Saved saved, Action connected, CancellationToken ct)
    {
        await using var io = await _open(ct);
        await WriteAsync(io, 0, new JsonObject { ["v"] = 1, ["client_id"] = saved.ClientId }, ct);
        var ready = (await ReadAsync(io, ct))?.Body as JsonObject ?? throw new RefusedException("Discord bu Client ID'yi kabul etmedi.");
        if (Str(ready["evt"]) != "READY") throw new RefusedException("Discord bu Client ID'yi kabul etmedi.");
        _io = io;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var reader = Task.Run(() => ReadLoopAsync(io, stop.Token), CancellationToken.None);
        Task? listing = null;
        try
        {
            var user = await LoginAsync(saved, ct);
            connected();
            Set(new("ready", User: user));
            await Request("SUBSCRIBE", new JsonObject(), "NOTIFICATION_CREATE", ct);
            var listAt = 0L;
            while (!reader.IsCompleted)
            {
                await PollVoiceAsync(ct);
                if (listing is not { IsCompleted: false } && (listAt == 0 || Environment.TickCount64 - listAt > 300_000))
                {
                    listAt = Environment.TickCount64;
                    listing = ListServersAsync(stop.Token);
                }
                if (Environment.TickCount64 - Interlocked.Read(ref _chatAskedAt) < 15_000) await PollChatAsync(ct);
                // Kimse bakmıyorsa seyrek yoklanır; bildirimler olay olarak kendiliğinden gelir.
                var watched = Environment.TickCount64 - Interlocked.Read(ref _askedAt) < 15_000;
                await Task.WhenAny(_poll.WaitAsync(watched ? 2000 : 15_000, stop.Token), reader);
                ct.ThrowIfCancellationRequested();
            }
        }
        finally
        {
            _io = null;
            stop.Cancel();
            foreach (var p in _pending.Values) p.TrySetException(new IOException("Discord kapandı"));
            _pending.Clear();
            try { await reader; } catch (Exception) { }
            if (listing is not null) try { await listing; } catch (Exception) { }
        }
    }

    // ── Oturum ────────────────────────────────────────────────────────
    private async Task<string> LoginAsync(Saved saved, CancellationToken ct)
    {
        if (saved.Access is not null)
        {
            try
            {
                if (saved.Expires < DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds())
                {
                    saved = await ExchangeAsync(saved, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = saved.Refresh ?? "" }, ct) ?? throw new RpcException("");
                    Save(saved);   // hemen: eskisi artık geçmeyebilir
                }
                return await AuthenticateAsync(saved, ct);
            }
            catch (RpcException) { /* kayıtlı oturum geçersiz: yeniden onay istenir */ }
        }

        Set(new("waiting", "Discord'da açılan pencerede izin verin."));
        JsonNode? granted;
        try { granted = await AuthorizeAsync([.. BaseScopes, MessagesScope]); }
        catch (RpcException e) when (e.Message.Contains("scope", StringComparison.OrdinalIgnoreCase)) { granted = await AuthorizeAsync(BaseScopes); }
        var code = Str(granted?["code"]) ?? throw new IOException("Discord yanıt vermedi");
        Saved? fresh;
        try { fresh = await ExchangeAsync(saved, new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = Redirect }, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { throw new RefusedException("discord.com'a ulaşılamadı. Yeniden bağlanın."); }
        if (fresh is null) throw new RefusedException($"Discord Client Secret'ı kabul etmedi. Anahtarı ve OAuth2 → Redirects altındaki {Redirect} adresini denetleyin.");
        try
        {
            var user = await AuthenticateAsync(fresh, ct);
            Save(fresh);
            return user;
        }
        catch (RpcException e) { throw new RefusedException($"Discord oturumu kabul etmedi: {e.Message}"); }

        async Task<JsonNode?> AuthorizeAsync(string[] scopes)
        {
            // redirect_uri yerel bağlantıda gönderilmez; Discord kayıttaki ilk adresi kullanır.
            var args = new JsonObject { ["client_id"] = saved.ClientId, ["response_type"] = "code", ["scopes"] = new JsonArray([.. scopes.Select(s => (JsonNode)s)]) };
            try { return await Request("AUTHORIZE", args, null, ct, TimeSpan.FromMinutes(2)); }
            catch (TimeoutException) { throw new RefusedException("Discord'daki izin penceresi yanıtlanmadı. Yeniden bağlanın."); }
            catch (RpcException e) when (e.Message.Contains("redirect_uri", StringComparison.OrdinalIgnoreCase))
            {
                throw new RefusedException($"Discord uygulama kaydında yönlendirme adresi eksik. OAuth2 → Redirects'e {Redirect} ekleyip kaydedin.");
            }
            catch (RpcException e) when (!e.Message.Contains("scope", StringComparison.OrdinalIgnoreCase)) { throw new RefusedException($"Discord'da izin verilmedi ({e.Message})."); }
        }
    }

    private async Task<string> AuthenticateAsync(Saved s, CancellationToken ct)
    {
        var r = await Request("AUTHENTICATE", new JsonObject { ["access_token"] = s.Access }, null, ct);
        var scopes = r?["scopes"] is JsonArray a ? a.Select(Str) : (s.Scope ?? "").Split(' ');
        lock (_lock) _canRead = scopes.Contains(MessagesScope);
        return Str(r?["user"]?["global_name"]) ?? Str(r?["user"]?["username"]) ?? "Discord";
    }

    /// <summary>null: Discord anahtarı, kodu ya da yönlendirme adresini reddetti.</summary>
    private async Task<Saved?> ExchangeAsync(Saved s, Dictionary<string, string> form, CancellationToken ct)
    {
        form["client_id"] = s.ClientId;
        form["client_secret"] = s.Secret;
        using var res = await _http.PostAsync("https://discord.com/api/oauth2/token", new FormUrlEncodedContent(form), ct);
        if (res.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized) return null;
        res.EnsureSuccessStatusCode();
        var j = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
        var expires = j?["expires_in"] is JsonValue v && v.TryGetValue<long>(out var n) ? n : 3600;
        return Str(j?["access_token"]) is not { Length: > 0 } access ? null
            : s with { Access = access, Refresh = Str(j?["refresh_token"]) ?? s.Refresh, Expires = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + expires, Scope = Str(j?["scope"]) ?? s.Scope };
    }

    // ── Yoklama ───────────────────────────────────────────────────────
    private async Task PollVoiceAsync(CancellationToken ct)
    {
        int rev;
        lock (_lock) rev = _voiceRev;
        var vs = await Request("GET_VOICE_SETTINGS", null, null, ct);
        var sel = await Request("GET_SELECTED_VOICE_CHANNEL", null, null, ct);
        var id = Str(sel?["id"]);
        lock (_lock)
        {
            var voice = id is null ? null : new DiscordVoice(id, Str(sel!["name"]) is { Length: > 0 } n ? n : "Arama",
                _servers.FirstOrDefault(s => s.Voice.Any(c => c.Id == id))?.Name, MembersOf(sel["voice_states"]));
            // Bu yoklama sürerken basılan düğmenin sonucu daha yenidir.
            var (muted, deafened) = rev == _voiceRev ? (True(vs?["mute"]), True(vs?["deaf"])) : (_state.Muted, _state.Deafened);
            _state = _state with { Voice = voice, Muted = muted, Deafened = deafened };
        }
    }

    internal static IReadOnlyList<DiscordMember> MembersOf(JsonNode? states) => states is not JsonArray a ? [] :
        [.. a.Select(v => new DiscordMember(Str(v?["user"]?["id"]) ?? "",
            Str(v?["nick"]) ?? Str(v?["user"]?["global_name"]) ?? Str(v?["user"]?["username"]) ?? "?",
            True(v?["voice_state"]?["mute"]) || True(v?["voice_state"]?["self_mute"]),
            True(v?["voice_state"]?["deaf"]) || True(v?["voice_state"]?["self_deaf"])))];

    /// <summary>Sunucuların ses ve yazı kanalları. Yanıt vermeyen sunucu son bilinen listesini korur.</summary>
    private async Task ListServersAsync(CancellationToken ct)
    {
        try
        {
            var guilds = (await Request("GET_GUILDS", null, null, ct))?["guilds"] as JsonArray ?? [];
            foreach (var g in guilds.ToList())
            {
                if (Str(g?["id"]) is not { } id) continue;
                try
                {
                    var channels = ((await Request("GET_CHANNELS", new JsonObject { ["guild_id"] = id }, null, ct))?["channels"] as JsonArray ?? []).ToList();
                    var server = new DiscordServer(id, Str(g!["name"]) ?? "?", Of(channels, 2, 13), Of(channels, 0, 5));
                    lock (_lock) _servers = [.. _servers.Where(s => s.Id != id).Append(server).OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)];
                }
                catch (Exception e) when (e is RpcException or TimeoutException) { }
            }
            Kick(_poll);   // kanal adları geldi: sunucu adı ve iletilerdeki #kanal hemen tamamlanır
        }
        catch (Exception e) when (e is RpcException or TimeoutException or IOException or OperationCanceledException) { }

        static IReadOnlyList<DiscordChannel> Of(List<JsonNode?> all, int a, int b) =>
            [.. all.Where(c => c?["type"] is JsonValue v && v.TryGetValue<int>(out var t) && (t == a || t == b) && Str(c["id"]) is not null)
                .Select(c => new DiscordChannel(Str(c!["id"])!, Str(c["name"]) ?? "?"))];
    }

    private async Task PollChatAsync(CancellationToken ct)
    {
        string? id; bool canRead, follows; string? name, server; Dictionary<string, string> names;
        lock (_lock)
        {
            canRead = _canRead;
            follows = _chatChannel is null;
            id = _chatChannel ?? _state.Voice?.Id;
            var home = _servers.FirstOrDefault(s => s.Text.Concat(s.Voice).Any(c => c.Id == id));
            server = home?.Name;
            name = home?.Text.Concat(home.Voice).First(c => c.Id == id).Name ?? (follows ? _state.Voice?.Name : null);
            names = _servers.SelectMany(s => s.Text).DistinctBy(c => c.Id).ToDictionary(c => c.Id, c => c.Name);
        }
        IReadOnlyList<DiscordMessage> messages = [];
        string? why = null;
        if (id is null) why = "Ses kanalında değilsiniz. Göstermek için bir yazı kanalı seçin.";
        else if (!canRead) why = "Discord, iletileri okuma iznini vermedi.";
        else
        {
            try
            {
                var list = (await Request("GET_CHANNEL", new JsonObject { ["channel_id"] = id }, null, ct))?["messages"] as JsonArray ?? [];
                messages = [.. list.OfType<JsonObject>().Select(m => ParseMessage(m, names)).OfType<DiscordMessage>()
                    .OrderBy(m => ulong.TryParse(m.Id, out var n) ? n : 0).TakeLast(MaxMessages)];
            }
            catch (Exception e) when (e is RpcException or TimeoutException) { why = "Bu kanalın iletileri okunamadı."; }
        }
        lock (_lock)
        {
            // Bu arada başka kanal seçildiyse eskisinin iletileri gösterilmez.
            if ((_chatChannel ?? _state.Voice?.Id) == id) _chat = new(id, name, server, follows, messages, why);
            else Kick(_poll);
        }
    }

    [GeneratedRegex(@"<@!?(\d+)>")] private static partial Regex MentionRx();
    [GeneratedRegex(@"<@&\d+>")] private static partial Regex RoleRx();
    [GeneratedRegex(@"<#(\d+)>")] private static partial Regex ChannelRx();
    [GeneratedRegex(@"<a?:(\w+):\d+>")] private static partial Regex EmojiRx();
    [GeneratedRegex(@"<t:(\d+)(?::\w)?>")] private static partial Regex TimeRx();

    /// <summary>Telefonda gösterilecek düz metin: bahsetme, kanal, emoji ve saat kodları okunur hâle gelir.</summary>
    internal static DiscordMessage? ParseMessage(JsonObject m, IReadOnlyDictionary<string, string> channels)
    {
        if (Str(m["id"]) is not { } id) return null;
        var author = m["author"];
        var people = (m["mentions"] as JsonArray ?? []).Where(u => Str(u?["id"]) is not null).DistinctBy(u => Str(u!["id"]))
            .ToDictionary(u => Str(u!["id"])!, u => Str(u!["global_name"]) ?? Str(u["username"]) ?? "kullanıcı");
        var text = Str(m["content"]) ?? "";
        text = MentionRx().Replace(text, x => "@" + people.GetValueOrDefault(x.Groups[1].Value, "kullanıcı"));
        text = RoleRx().Replace(text, "@rol");
        text = ChannelRx().Replace(text, x => "#" + channels.GetValueOrDefault(x.Groups[1].Value, "kanal"));
        text = EmojiRx().Replace(text, x => ":" + x.Groups[1].Value + ":");
        text = TimeRx().Replace(text, x => long.TryParse(x.Groups[1].Value, out var s) && s <= 253402300799
            ? DateTimeOffset.FromUnixTimeSeconds(s).ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : x.Value);
        if (text.Length == 0) text = (m["embeds"] as JsonArray)?.Select(e => Str(e?["title"]) ?? Str(e?["url"])).FirstOrDefault(s => s is not null) ?? "";
        var ts = DateTimeOffset.TryParse(Str(m["timestamp"]), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t.ToUnixTimeMilliseconds() : 0;
        return new DiscordMessage(id, Str(m["nick"]) ?? Str(author?["global_name"]) ?? Str(author?["username"]) ?? "?",
            text.Length > 1000 ? text[..1000] + "…" : text, ts, (m["attachments"] as JsonArray)?.Count ?? 0);
    }

    // ── Telefonun istekleri ───────────────────────────────────────────
    public DiscordState State(DiscordGet r)
    {
        var now = Environment.TickCount64;
        var idle = now - Interlocked.Exchange(ref _askedAt, now) > 15_000;
        if (r.Chat) idle |= now - Interlocked.Exchange(ref _chatAskedAt, now) > 15_000;
        if (idle) Kick(_poll);   // seyrek yoklamadan hemen çıkılır
        lock (_lock) return _state.Status != "ready" ? _state : _state with { Servers = r.Channels ? _servers : null, Notes = [.. _notes], Chat = r.Chat ? _chat : null };
    }

    public async Task<DiscordState> ActAsync(DiscordActReq r, CancellationToken ct)
    {
        if (Status != "ready") throw new ProtocolException(ErrorCodes.Unavailable, StatusMessage ?? "Discord'a bağlı değil");
        try
        {
            switch (r.Action)
            {
                case "mute": await VoiceAsync(new JsonObject { ["mute"] = r.On ?? true }); break;
                case "deafen": await VoiceAsync(new JsonObject { ["deaf"] = r.On ?? true }); break;
                case "leave": await SelectAsync(null); break;
                case "join" when Knows(s => s.Voice): await SelectAsync(r.Channel); break;
                case "chat" when string.IsNullOrEmpty(r.Channel) || Knows(s => s.Text):
                    lock (_lock) { _chatChannel = string.IsNullOrEmpty(r.Channel) ? null : r.Channel; _chat = null; }
                    Interlocked.Exchange(ref _chatAskedAt, Environment.TickCount64);
                    Kick(_poll);
                    break;
                case "clear": lock (_lock) _notes.Clear(); break;
                case "join" or "chat": throw new ProtocolException(ErrorCodes.NotFound, "kanal bulunamadı");
                default: throw new ProtocolException(ErrorCodes.BadRequest, $"bilinmeyen eylem: {r.Action}");
            }
        }
        catch (TimeoutException) { throw new ProtocolException(ErrorCodes.Unavailable, "Discord yanıt vermedi"); }
        catch (RpcException e) { throw new ProtocolException(ErrorCodes.Unavailable, $"Discord isteği reddetti: {e.Message}"); }
        return State(new DiscordGet());

        bool Knows(Func<DiscordServer, IReadOnlyList<DiscordChannel>> kind) { lock (_lock) return _servers.Any(s => kind(s).Any(c => c.Id == r.Channel)); }

        async Task VoiceAsync(JsonObject args)
        {
            var vs = await Request("SET_VOICE_SETTINGS", args, null, ct);
            lock (_lock) { _voiceRev++; _state = _state with { Muted = True(vs?["mute"]), Deafened = True(vs?["deaf"]) }; }
        }

        async Task SelectAsync(string? channel)
        {
            var args = new JsonObject { ["channel_id"] = channel };
            if (channel is not null) args["force"] = true;   // başka kanaldaysanız taşır
            await Request("SELECT_VOICE_CHANNEL", args, null, ct);
            await PollVoiceAsync(ct);
        }
    }

    // ── Çerçeveler ────────────────────────────────────────────────────
    private async Task ReadLoopAsync(Stream io, CancellationToken ct)
    {
        try
        {
            while (await ReadAsync(io, ct) is { } frame)
            {
                if (frame.Op == 3) { await LockedWriteAsync(io, 4, frame.Body as JsonObject ?? [], ct); continue; }
                if (frame.Op != 1 || frame.Body is not JsonObject msg) continue;
                var evt = Str(msg["evt"]);
                if (evt == "NOTIFICATION_CREATE" && Str(msg["cmd"]) == "DISPATCH") { Note(msg["data"]); continue; }
                if (Str(msg["nonce"]) is not { } id || !_pending.TryRemove(id, out var waiting)) continue;
                if (evt == "ERROR") waiting.TrySetException(new RpcException(Str(msg["data"]?["message"]) ?? "bilinmeyen hata"));
                else waiting.TrySetResult(msg["data"]?.DeepClone());
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or JsonException) { }
        foreach (var p in _pending.Values) p.TrySetException(new IOException("Discord kapandı"));
    }

    private void Note(JsonNode? d)
    {
        var note = new DiscordNote(Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Str(d?["title"]) ?? "Discord", Str(d?["body"]) ?? Str(d?["message"]?["content"]) ?? "");
        lock (_lock) { _notes.Insert(0, note); if (_notes.Count > MaxNotes) _notes.RemoveAt(MaxNotes); }
    }

    private async Task<JsonNode?> Request(string cmd, JsonObject? args, string? evt, CancellationToken ct, TimeSpan? wait = null)
    {
        var io = _io ?? throw new IOException("Discord'a bağlı değil");
        var id = Guid.NewGuid().ToString("N");
        var answer = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        try
        {
            var msg = new JsonObject { ["cmd"] = cmd, ["nonce"] = id, ["args"] = args ?? [] };
            if (evt is not null) msg["evt"] = evt;
            await LockedWriteAsync(io, 1, msg, ct).WaitAsync(TimeSpan.FromSeconds(5), ct);
            return await answer.Task.WaitAsync(wait ?? TimeSpan.FromSeconds(5), ct);
        }
        finally { _pending.TryRemove(id, out _); }
    }

    private async Task LockedWriteAsync(Stream io, int op, JsonObject body, CancellationToken ct)
    {
        await _send.WaitAsync(ct);
        try { await WriteAsync(io, op, body, ct); } finally { _send.Release(); }
    }

    /// <summary>Çerçeve: işlem kodu ve uzunluk (32 bit, küçük uçlu), ardından UTF-8 JSON.</summary>
    internal static async Task WriteAsync(Stream io, int op, JsonObject body, CancellationToken ct)
    {
        var json = Encoding.UTF8.GetBytes(body.ToJsonString());
        var frame = new byte[8 + json.Length];
        BitConverter.TryWriteBytes(frame.AsSpan(0, 4), op);
        BitConverter.TryWriteBytes(frame.AsSpan(4, 4), json.Length);
        json.CopyTo(frame, 8);
        await io.WriteAsync(frame, ct);
        await io.FlushAsync(ct);
    }

    internal static async Task<(int Op, JsonNode? Body)?> ReadAsync(Stream io, CancellationToken ct)
    {
        var head = new byte[8];
        if (await io.ReadAtLeastAsync(head, 8, false, ct) < 8) return null;
        var (op, length) = (BitConverter.ToInt32(head, 0), BitConverter.ToInt32(head, 4));
        if (length is < 0 or > 4 * 1024 * 1024) throw new IOException("Discord'dan beklenmeyen veri geldi");
        var body = new byte[length];
        if (await io.ReadAtLeastAsync(body, length, false, ct) < length || op == 2) return null;   // 2: Discord kapattı
        return (op, length == 0 ? null : JsonNode.Parse(body));
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static bool True(JsonNode? n) => n?.GetValueKind() == JsonValueKind.True;

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_run is not null) try { await _run.WaitAsync(TimeSpan.FromSeconds(5)); } catch (Exception) { }
        _http.Dispose();
    }
}
