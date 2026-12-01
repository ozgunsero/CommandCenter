using System.Net;
using System.Security.Authentication;
using System.Text.Json;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Transfers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommandCenter.Agent.Host.Server;

/// <summary>Tek port, tek TLS uç noktası: WSS kontrol kanalı + HTTPS dosya/simge kanalı.</summary>
public sealed class AgentServer(AgentRuntime rt) : IAsyncDisposable
{
    private WebApplication? _app;

    public async Task StartAsync(int port, CancellationToken ct = default)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.Services.AddRouting();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = TransferManager.MaxChunkSize;
            k.Limits.MaxConcurrentConnections = 64;
            k.ListenAnyIP(port, l =>
            {
                l.Protocols = HttpProtocols.Http1AndHttp2;
                l.UseHttps(o =>
                {
                    o.ServerCertificate = rt.Certificate;
                    // TLS 1.3 tercih edilir; Windows 10 SChannel'da TLS 1.3 sunucu desteği olmadığından 1.2 de açık.
                    // Güvenlik SPKI pinning ve imzalı el sıkışmaya dayanır (03-guvenlik.md §5).
                    o.SslProtocols = SslProtocols.Tls13 | SslProtocols.Tls12;
                    o.HandshakeTimeout = TimeSpan.FromSeconds(10);
                });
            });
        });

        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });

        // Kaynak IP filtresi
        app.Use(async (ctx, next) =>
        {
            if (!rt.AddressFilter.IsAllowed(ctx.Connection.RemoteIpAddress))
            {
                ctx.Response.StatusCode = 403;
                ctx.Abort();
                return;
            }
            await next();
        });

        app.MapGet("/v1/health", () => Results.Json(new { pc_id = rt.Config.PcId, proto = ProtocolInfo.Version }));
        app.Map("/v1/ws", HandleWsAsync);
        MapTransfers(app);
        app.MapGet("/v1/icons/{hash}.png", (HttpContext ctx, string hash) =>
        {
            if (Authorize(ctx, null) is null) return Results.Unauthorized();
            if (hash.Length != 16 || !hash.All(char.IsAsciiHexDigitLower)) return Results.NotFound();
            var path = rt.Catalog.IconPath(hash);
            return path is null ? Results.NotFound() : Results.File(path, "image/png");
        });

        // Telefon güncellemesi: PC'nin GitHub'dan indirip SHA-256 ile doğruladığı APK (oturum açmış her cihaz).
        app.MapGet("/v1/update/android.apk", (HttpContext ctx) =>
        {
            if (Authorize(ctx, null) is not { } dev) return Unauthorized(ctx);
            var path = rt.Updates.ApkPath;
            if (path is null) return Results.NotFound();
            rt.Audit.Write("update.apk", dev.DeviceId, Path.GetFileName(path));
            return Results.File(path, "application/vnd.android.package-archive", Path.GetFileName(path), enableRangeProcessing: true);
        });

        app.MapGet("/v1/screen/{id}.jpg", (HttpContext ctx, string id) =>
        {
            if (Authorize(ctx, Scopes.ScreenView) is not { } dev) return Unauthorized(ctx);
            var jpeg = rt.Screen.Fetch(id, dev.DeviceId);
            ctx.Response.Headers.CacheControl = "no-store";
            return jpeg is null ? Results.NotFound() : Results.Bytes(jpeg, "image/jpeg");
        });

        await app.StartAsync(ct);
        _app = app;
    }

    private async Task HandleWsAsync(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        // Tarayıcıdan gelen sahte istekleri engelle (03-guvenlik.md §5).
        if (ctx.Request.Headers.Origin.Count > 0) { ctx.Response.StatusCode = 403; return; }
        if (rt.SessionCount >= 8) { ctx.Response.StatusCode = 503; return; }

        using var ws = await ctx.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext { DangerousEnableCompression = false });
        var session = new WsSession(ws, rt, ctx.Connection.RemoteIpAddress ?? IPAddress.None, ctx.RequestAborted);
        await session.RunAsync();
    }

    // ── Dosya aktarımı (04-protokol.md §6) ────────────────────────────
    private void MapTransfers(WebApplication app)
    {
        var g = app.MapGroup("/v1/transfers");

        g.MapPost("", async (HttpContext ctx) =>
        {
            if (Authorize(ctx, Scopes.FilesWrite) is not { } dev) return Unauthorized(ctx);
            TransferCreate? req;
            try { req = await JsonSerializer.DeserializeAsync<TransferCreate>(ctx.Request.Body, ProtocolJson.Options, ctx.RequestAborted); }
            catch (JsonException ex) { return Error(400, ErrorCodes.BadRequest, ex.Message); }
            if (req is null) return Error(400, ErrorCodes.BadRequest, "gövde boş");
            return Guard(() =>
            {
                var t = rt.Transfers.Create(req, dev.DeviceId, dev.Name, out var existing);
                if (!existing) rt.Audit.Write("transfer.create", dev.DeviceId, $"{t.Name} {t.Size} B");
                var body = new TransferCreated(t.TransferId, t.Offset, TransferManager.DefaultChunkSize, t.ExpiresAt);
                return Results.Json(body, ProtocolJson.Options, statusCode: existing ? 200 : 201);
            });
        });

        g.MapMethods("/{id}", ["HEAD"], (HttpContext ctx, string id) =>
        {
            if (Authorize(ctx, Scopes.FilesWrite) is not { } dev) return Unauthorized(ctx);
            return Guard(() =>
            {
                var t = rt.Transfers.Get(id, dev.DeviceId);
                ctx.Response.Headers["Upload-Offset"] = t.Offset.ToString();
                ctx.Response.Headers["Upload-Length"] = t.Size.ToString();
                ctx.Response.Headers.CacheControl = "no-store";
                return Results.Ok();
            });
        });

        g.MapPut("/{id}", async (HttpContext ctx, string id) =>
        {
            if (Authorize(ctx, Scopes.FilesWrite) is not { } dev) return Unauthorized(ctx);
            if (!long.TryParse(ctx.Request.Headers["Upload-Offset"], out var offset))
                return Error(400, ErrorCodes.BadRequest, "Upload-Offset başlığı gerekli");
            return await GuardAsync(async () =>
            {
                var newOffset = await rt.Transfers.AppendAsync(id, dev.DeviceId, offset, ctx.Request.Body, ctx.Request.ContentLength, ctx.RequestAborted);
                ctx.Response.Headers["Upload-Offset"] = newOffset.ToString();
                return Results.NoContent();
            }, ctx);
        });

        g.MapPost("/{id}/complete", async (HttpContext ctx, string id) =>
        {
            if (Authorize(ctx, Scopes.FilesWrite) is not { } dev) return Unauthorized(ctx);
            return await GuardAsync(async () =>
            {
                var saved = await rt.Transfers.CompleteAsync(id, dev.DeviceId, ctx.RequestAborted);
                rt.Audit.Write("transfer.saved", dev.DeviceId, $"{saved.SavedName} → {saved.FolderLabel}");
                await rt.SendToDeviceAsync(dev.DeviceId, Envelope.Evt(Ops.TransferSaved, new TransferSavedEvt(id, saved.SavedName, saved.FolderLabel)));
                return Results.Json(new TransferCompleted(Path.Combine(saved.FolderLabel, saved.SavedName), saved.SavedName, saved.Size), ProtocolJson.Options);
            }, ctx);
        });

        g.MapDelete("/{id}", (HttpContext ctx, string id) =>
        {
            if (Authorize(ctx, Scopes.FilesWrite) is not { } dev) return Unauthorized(ctx);
            return Guard(() => { rt.Transfers.Cancel(id, dev.DeviceId); return Results.NoContent(); });
        });
    }

    private Core.Devices.DeviceRecord? Authorize(HttpContext ctx, string? scope)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal)) return null;
        var info = rt.Sessions.Validate(header[7..].Trim());
        if (info is null) return null;
        var dev = rt.Devices.Get(info.DeviceId);
        if (dev is null || dev.Revoked) return null;
        if (scope is not null && !dev.Has(scope)) { ctx.Items["scope_denied"] = true; return null; }
        return dev;
    }

    private static IResult Unauthorized(HttpContext ctx) => ctx.Items.ContainsKey("scope_denied")
        ? Error(403, ErrorCodes.ScopeDenied, "bu işlem için izin yok")
        : Error(401, ErrorCodes.Unauthenticated, "geçersiz oturum");

    private static IResult Error(int status, string code, string message, long? offset = null) =>
        Results.Json(new { code, message, offset }, ProtocolJson.Options, statusCode: status);

    private static IResult Guard(Func<IResult> f)
    {
        try { return f(); }
        catch (TransferException ex) { return Error(ex.Status, ex.Code, ex.Message, ex.Offset); }
    }

    private static async Task<IResult> GuardAsync(Func<Task<IResult>> f, HttpContext ctx)
    {
        try { return await f(); }
        catch (TransferException ex)
        {
            if (ex.Offset is { } o) ctx.Response.Headers["Upload-Offset"] = o.ToString();
            return Error(ex.Status, ex.Code, ex.Message, ex.Offset);
        }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException ex) { return Error(ex.StatusCode, ErrorCodes.BadRequest, ex.Message); }
        catch (IOException ex) when (!ctx.RequestAborted.IsCancellationRequested) { return Error(500, ErrorCodes.Internal, ex.Message); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) { await _app.StopAsync(); await _app.DisposeAsync(); }
    }
}
