using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using CommandCenter.Agent.Host.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommandCenter.Agent.Host.Server;

/// <summary>
/// "Telefona kur" bağlantısı: henüz uygulaması olmayan bir telefon, PC'nin gösterdiği QR'ı kamerayla okuyup APK'yı
/// bu PC'den indirir. Sunucu yalnızca bağlantı istendiğinde açılır ve son bağlantının süresi dolunca kapanır.
/// <list type="bullet">
/// <item>Düz HTTP: telefon tarayıcısı PC'nin kendi imzalı sertifikasını tanımaz; uyarısız indirme için TLS yok.
/// Bu yüzden yalnızca herkese açık APK sunulur, başka hiçbir şey değil.</item>
/// <item>128 bit rastgele, kısa ömürlü (varsayılan 10 dk) ve en çok <see cref="MaxDownloads"/> indirmelik bağlantı.</item>
/// <item>Ana sunucuyla aynı kaynak IP filtresi (yalnızca yerel ağ / izinli VPN).</item>
/// </list>
/// </summary>
public sealed class InstallLinkServer(AgentRuntime rt) : IAsyncDisposable
{
    public const int MaxDownloads = 5;
    public sealed record Link(string Url, IReadOnlyList<string> OtherUrls, DateTimeOffset ExpiresAt, string ApkVersion, long ApkSize);

    private sealed class Ticket(DateTimeOffset expires) { public DateTimeOffset Expires { get; } = expires; public int Downloads; }

    private readonly ConcurrentDictionary<string, Ticket> _tickets = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WebApplication? _app;
    private int _port;
    private Timer? _stopTimer;

    /// <summary>
    /// Sunulacak APK: kurulumla gelen ile PC'nin GitHub'dan indirip doğruladığı arasından daha yeni olanı.
    /// (Önceden indirilmiş güncelleme her zaman tercih ediliyordu; PC daha yeni bir sürüme yükseltildiğinde eski APK veriliyordu.)
    /// </summary>
    public (string Path, string Version)? Apk()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "android", "CommandCenter.apk");
        var hasBundled = File.Exists(bundled);
        if (rt.Updates.ApkPath is { } p && rt.Updates.Prepared is { } prep && (!hasBundled || prep.Version > rt.Updates.Current))
            return (p, prep.Version.ToString());
        return hasBundled ? (bundled, rt.Updates.Current.ToString()) : null;
    }

    public async Task<Link?> CreateAsync(TimeSpan ttl)
    {
        if (Apk() is not { } apk) return null;
        var hosts = LocalAddresses.Candidates().Select(a => a.Address.ToString()).ToList();
        if (hosts.Count == 0) return null;

        await _gate.WaitAsync();
        try
        {
            if (_app is null) await StartAsync();
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            var expires = DateTimeOffset.UtcNow + ttl;
            _tickets[token] = new Ticket(expires);
            ScheduleStop();
            rt.Audit.Write("install.link", detail: $"{apk.Version} · {ttl.TotalMinutes:0} dk");
            var urls = hosts.Select(h => $"http://{h}:{_port}/i/{token}").ToList();
            return new Link(urls[0], urls.Skip(1).ToList(), expires, apk.Version, new FileInfo(apk.Path).Length);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Açık bağlantıları geçersiz kılar ve sunucuyu kapatır.</summary>
    public async Task RevokeAllAsync()
    {
        _tickets.Clear();
        await StopAsync();
    }

    private async Task StartAsync()
    {
        Exception? last = null;
        // Ana portun hemen üstündeki ilk boş port (47821, 47822…)
        for (var port = rt.Config.Port + 1; port <= rt.Config.Port + 5; port++)
        {
            try
            {
                var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
                builder.Logging.ClearProviders();
                builder.Services.AddRouting();
                builder.WebHost.ConfigureKestrel(k =>
                {
                    k.AddServerHeader = false;
                    k.Limits.MaxConcurrentConnections = 16;
                    k.Limits.MaxRequestBodySize = 0;
                    k.ListenAnyIP(port);
                });
                var app = builder.Build();
                app.Use(async (ctx, next) =>
                {
                    if (!rt.AddressFilter.IsAllowed(ctx.Connection.RemoteIpAddress)) { ctx.Response.StatusCode = 403; ctx.Abort(); return; }
                    ctx.Response.Headers.CacheControl = "no-store";
                    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
                    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
                    await next();
                });
                app.MapGet("/i/{token}", (string token) => Valid(token) is null ? Gone() : Results.Content(Page(token), "text/html; charset=utf-8"));
                app.MapGet("/i/{token}/{file}", (HttpContext ctx, string token, string file) =>
                {
                    if (Valid(token) is not { } t || Apk() is not { } apk) return Gone();
                    if (Interlocked.Increment(ref t.Downloads) > MaxDownloads) return Gone();
                    rt.Audit.Write("install.apk", detail: $"{ctx.Connection.RemoteIpAddress} · {apk.Version}");
                    return Results.File(apk.Path, "application/vnd.android.package-archive", FileName(apk.Version), enableRangeProcessing: true);
                });
                await app.StartAsync();
                _app = app;
                _port = port;
                return;
            }
            catch (IOException e) { last = e; } // port kullanımda
        }
        throw new InvalidOperationException("İndirme bağlantısı için boş port bulunamadı.", last);
    }

    private Ticket? Valid(string token)
    {
        if (token.Length != 32 || !_tickets.TryGetValue(token, out var t)) return null;
        if (t.Expires < DateTimeOffset.UtcNow) { _tickets.TryRemove(token, out _); return null; }
        return t.Downloads >= MaxDownloads ? null : t;
    }

    private void ScheduleStop()
    {
        var last = _tickets.Values.Select(t => t.Expires).DefaultIfEmpty(DateTimeOffset.UtcNow).Max();
        var due = last - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5);
        _stopTimer?.Dispose();
        _stopTimer = new Timer(_ => _ = StopIfIdleAsync(), null, due < TimeSpan.Zero ? TimeSpan.Zero : due, Timeout.InfiniteTimeSpan);
    }

    private async Task StopIfIdleAsync()
    {
        foreach (var (k, t) in _tickets) if (t.Expires < DateTimeOffset.UtcNow) _tickets.TryRemove(k, out _);
        if (_tickets.IsEmpty) await StopAsync(); else ScheduleStop();
    }

    private async Task StopAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _stopTimer?.Dispose(); _stopTimer = null;
            if (_app is not null) { await _app.DisposeAsync(); _app = null; }
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync() => await RevokeAllAsync();

    private static string FileName(string version) => $"CommandCenter-{version}.apk";

    private static IResult Gone() => Results.Content(Shell("Bağlantının süresi doldu",
        "<p>Bu indirme bağlantısı artık geçerli değil. PC'deki CommandCenter'da <b>Cihazlar → Uygulamayı telefona kur</b> ile yeni bir QR kod oluşturun.</p>"),
        "text/html; charset=utf-8", statusCode: 410);

    private string Page(string token)
    {
        var apk = Apk();
        var version = apk?.Version ?? "";
        var size = apk is { } a ? $"{new FileInfo(a.Path).Length / 1048576.0:0.#} MB".Replace('.', ',') : "";
        var href = $"/i/{token}/{FileName(version)}";
        return Shell($"CommandCenter {WebUtility.HtmlEncode(version)}",
            $"""
            <p class="sub">Android uygulaması · {WebUtility.HtmlEncode(size)} · {WebUtility.HtmlEncode(rt.Config.PcName)} bilgisayarından</p>
            <a class="btn" href="{href}" download>APK'yı indir</a>
            <ol>
              <li>İndirme bitince bildirimden ya da <b>Dosyalar → İndirilenler</b>'den dosyaya dokunun.</li>
              <li>Android "bilinmeyen uygulamalar" iznini sorarsa tarayıcınıza bir kerelik izin verin.</li>
              <li>Kurulumdan sonra uygulamayı açın, <b>PC ekle</b> deyip PC'deki eşleştirme QR'ını tarayın.</li>
            </ol>
            <p class="note">Dosya doğrudan bu PC'den, yerel ağ üzerinden gelir. Bağlantı kısa süre geçerlidir.</p>
            """);
    }

    private static string Shell(string title, string body) => $$"""
        <!doctype html>
        <html lang="tr"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <meta name="robots" content="noindex"><title>{{WebUtility.HtmlEncode(title)}}</title>
        <style>
        :root{--bg:#F3F4F6;--card:#fff;--text:#16181C;--muted:#5B616B;--blue:#1A66D2;--orange:#D9650B;--line:#D9DCE1}
        @media (prefers-color-scheme:dark){:root{--bg:#121417;--card:#1B1E23;--text:#E8EAED;--muted:#9AA0A8;--blue:#5B9BFF;--orange:#FF9A3D;--line:#2C3036} }
        *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:16px/1.5 system-ui,-apple-system,"Segoe UI",Roboto,sans-serif}
        main{max-width:480px;margin:0 auto;padding:32px 16px}
        .card{background:var(--card);border:1px solid var(--line);border-radius:12px;padding:24px}
        .brand{font-weight:700;font-size:14px;letter-spacing:.2px;margin-bottom:16px}.brand .c{color:var(--orange)}.brand .k{color:var(--blue)}
        h1{font-size:22px;margin:0 0 4px}.sub{color:var(--muted);margin:0 0 20px;font-size:14px}
        .btn{display:block;text-align:center;background:#1A66D2;color:#fff;text-decoration:none;font-weight:600;padding:14px 16px;border-radius:8px;min-height:48px}
        ol{padding-left:20px;margin:20px 0 0}li{margin-bottom:8px}.note{color:var(--muted);font-size:13px;margin:16px 0 0}
        </style></head>
        <body><main><div class="card"><div class="brand"><span class="c">Command</span><span class="k">Center</span></div>
        <h1>{{WebUtility.HtmlEncode(title)}}</h1>{{body}}</div></main></body></html>
        """;
}
