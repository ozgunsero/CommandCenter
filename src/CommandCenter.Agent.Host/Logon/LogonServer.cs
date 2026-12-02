using System.Net;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using CommandCenter.Agent.Host.Desktop;
using CommandCenter.Core.Net;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommandCenter.Agent.Host.Logon;

/// <summary>
/// Oturum açılmamışken (açılış ekranı) telefondan giriş: yalnızca kimliği doğrulanmış, "Kilit açma" izinli eşleşmiş
/// cihazdan gelen <c>session.unlock</c> isteğini kabul eder. Başka hiçbir işlem yoktur (telemetri, uygulama, dosya…).
/// Protokol, ana sunucuyla aynıdır (hello → auth.response → istek); telefon aynı TLS parmak izine sabitlenir.
/// </summary>
public sealed class LogonServer(LogonRegistry.Loaded loaded, RemoteUnlock unlock, AuditLog audit, TimeProvider? clock = null) : IAsyncDisposable
{
    public const string Cap = "logon";
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private const int MaxMessageBytes = 16 * 1024;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly LogonRegistration _reg = loaded.Registration;
    private readonly byte[] _certFp = TlsIdentityFactory.SpkiSha256(loaded.Certificate);
    private readonly AddressFilter _filter = new(loaded.Registration.AllowRemote, [.. loaded.Registration.ExtraCidrs]);
    private readonly FailureLimiter _authLimiter = new(clock ?? TimeProvider.System, 10, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15));
    private readonly FailureLimiter _unlockLimiter = new(clock ?? TimeProvider.System, 5, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(15));
    private WebApplication? _app;

    public int Port { get; private set; }

    public async Task StartAsync(int port)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.Services.AddRouting();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxConcurrentConnections = 8;
            k.Limits.MaxRequestBodySize = 0;
            k.ListenAnyIP(port, l =>
            {
                l.Protocols = HttpProtocols.Http1;
                l.UseHttps(o =>
                {
                    o.ServerCertificate = loaded.Certificate;
                    o.SslProtocols = SslProtocols.Tls13 | SslProtocols.Tls12;
                    o.HandshakeTimeout = TimeSpan.FromSeconds(10);
                });
            });
        });
        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        app.Use(async (ctx, next) =>
        {
            if (!_filter.IsAllowed(ctx.Connection.RemoteIpAddress)) { ctx.Response.StatusCode = 403; ctx.Abort(); return; }
            await next();
        });
        app.MapGet("/v1/health", () => Results.Json(new { pc_id = _reg.PcId, proto = ProtocolInfo.Version, mode = Cap }));
        app.Map("/v1/ws", HandleAsync);
        await app.StartAsync();
        _app = app;
        Port = port;
        audit.Write("logon.server", null, $"port {port}");
    }

    private async Task HandleAsync(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        var remote = ctx.Connection.RemoteIpAddress ?? IPAddress.None;
        if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        try { await RunAsync(ws, remote, cts.Token); }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }
    }

    private async Task RunAsync(WebSocket ws, IPAddress remote, CancellationToken ct)
    {
        var nonce = RandomNumberGenerator.GetBytes(32);
        await SendAsync(ws, Envelope.Evt(Ops.Hello, new Hello(_reg.PcId, _reg.PcName,
            new ProtoRange(ProtocolInfo.MinVersion, ProtocolInfo.Version), Base64Url.Encode(nonce), [Cap])), ct);

        // ── Kimlik doğrulama (10 sn içinde) ──
        string? deviceId = null;
        using (var hs = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            hs.CancelAfter(HandshakeTimeout);
            while (deviceId is null)
            {
                var env = await ReceiveAsync(ws, hs.Token);
                if (env is null) return;
                if (env.Op == Ops.Ping) { await SendAsync(ws, Envelope.Res(env.Id ?? 0, Ops.Pong), ct); continue; }
                if (env.T != Envelope.Request || env.Op != Ops.AuthResponse)
                {
                    await SendAsync(ws, Envelope.Err(env.Id, env.Op ?? "unknown", ErrorCodes.Unauthenticated, "önce kimlik doğrulayın"), ct);
                    continue;
                }
                var key = remote.ToString();
                if (_authLimiter.IsBlocked(key, out var retry))
                {
                    await SendAsync(ws, Envelope.Err(env.Id, env.Op, ErrorCodes.RateLimited, "çok fazla başarısız deneme", false, (long)retry.TotalMilliseconds), ct);
                    return;
                }
                try
                {
                    var device = Verify(env.Body<AuthResponse>(), nonce);
                    _authLimiter.Reset(key);
                    deviceId = device.DeviceId;
                    audit.Write("logon.auth", device.DeviceId, remote.ToString());
                    await SendAsync(ws, Envelope.Res(env.Id!.Value, Ops.AuthResponse,
                        new SessionReady("l_" + Ids.Ulid(), "", 0, [Scopes.Unlock], [Cap])), ct);
                }
                catch (ProtocolException e)
                {
                    _authLimiter.RecordFailure(key);
                    audit.Write("logon.auth", null, $"{remote}: {e.Message}", ok: false);
                    await SendAsync(ws, Envelope.Err(env.Id, env.Op, e.Code, e.Message), ct);
                    return;
                }
            }
        }

        // ── Yalnızca session.unlock (ve ping) ──
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            var env = await ReceiveAsync(ws, ct);
            if (env is null) return;
            if (env.T != Envelope.Request) continue;
            var id = env.Id ?? 0;
            switch (env.Op)
            {
                case Ops.Ping:
                    await SendAsync(ws, Envelope.Res(id, Ops.Pong), ct);
                    break;
                case Ops.SessionUnlock:
                    await SendAsync(ws, await UnlockAsync(id, deviceId, remote, env.Body<SessionUnlockReq>(), ct), ct);
                    break;
                default:
                    await SendAsync(ws, Envelope.Err(id, env.Op ?? "unknown", ErrorCodes.Unsupported, "PC oturum açma ekranında; yalnızca kilit açma kullanılabilir"), ct);
                    break;
            }
        }
    }

    private async Task<Envelope> UnlockAsync(long id, string deviceId, IPAddress remote, SessionUnlockReq r, CancellationToken ct)
    {
        if (_unlockLimiter.IsBlocked(deviceId, out var retry))
            return Envelope.Err(id, Ops.SessionUnlock, ErrorCodes.RateLimited, $"çok fazla hatalı deneme; {Math.Max(1, (int)Math.Ceiling(retry.TotalMinutes))} dk sonra yeniden deneyin");
        try
        {
            await unlock.UnlockAsync(r.Password, ct, _reg.UserSid);
        }
        catch (ProtocolException e)
        {
            if (e.Code == ErrorCodes.WrongPassword) _unlockLimiter.RecordFailure(deviceId);
            audit.Write("logon.unlock", deviceId, $"{remote} {e.Code}", ok: false);
            return Envelope.Err(id, Ops.SessionUnlock, e.Code, e.Message);
        }
        _unlockLimiter.Reset(deviceId);
        audit.Write("logon.unlock", deviceId, remote.ToString());
        return Envelope.Res(id, Ops.SessionUnlock, new Empty());
    }

    /// <summary>Ana sunucudaki Authenticator ile aynı kurallar; cihaz listesi kayıttan gelir ve hepsi "Kilit açma" izinlidir.</summary>
    internal LogonDevice Verify(AuthResponse a, byte[] serverNonce)
    {
        if (a.Proto < ProtocolInfo.MinVersion || a.Proto > ProtocolInfo.Version)
            throw new ProtocolException(ErrorCodes.Unsupported, "desteklenmeyen protokol sürümü");
        var device = _reg.Devices.FirstOrDefault(d => d.DeviceId == a.DeviceId)
                     ?? throw new ProtocolException(ErrorCodes.Unauthenticated, "bu cihazın açılışta giriş izni yok");
        var skew = _clock.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(a.Ts);
        if (skew.Duration() > Authenticator.MaxSkew)
            throw new ProtocolException(ErrorCodes.Unauthenticated, "zaman damgası geçersiz (saat farkı)");
        if (!Base64Url.TryDecode(a.ClientNonce, out var clientNonce) || clientNonce.Length != 32 || !Base64Url.TryDecode(a.Sig, out var sig))
            throw new ProtocolException(ErrorCodes.BadRequest, "nonce/imza biçimi geçersiz");
        var payload = SignaturePayloads.Auth(serverNonce, clientNonce, _certFp, a.DeviceId, a.Ts);
        if (!DeviceKeys.Verify(Base64Url.Decode(device.PublicKey), payload, sig))
            throw new ProtocolException(ErrorCodes.Unauthenticated, "imza doğrulanamadı");
        return device;
    }

    private static async Task<Envelope?> ReceiveAsync(WebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[4096];
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await ws.ReceiveAsync(buffer, ct);
            if (r.MessageType != WebSocketMessageType.Text) return null;
            ms.Write(buffer, 0, r.Count);
            if (ms.Length > MaxMessageBytes) return null;
            if (!r.EndOfMessage) continue;
            try { return Envelope.Parse(Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length)); }
            catch (ProtocolException) { return null; }
        }
    }

    private static async Task SendAsync(WebSocket ws, Envelope env, CancellationToken ct)
    {
        if (ws.State != WebSocketState.Open) return;
        await ws.SendAsync(Encoding.UTF8.GetBytes(env.ToJson()), WebSocketMessageType.Text, true, ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) { await _app.DisposeAsync(); _app = null; }
    }
}
