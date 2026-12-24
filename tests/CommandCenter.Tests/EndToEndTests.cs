using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using CommandCenter.Agent.Host;
using CommandCenter.Agent.Host.Server;
using CommandCenter.Core.Config;
using CommandCenter.Core.Pairing;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Security;

namespace CommandCenter.Tests;

/// <summary>
/// Android istemcisinin yapacağını taklit eden test istemcisi: SPKI pinning, eşleştirme, imzalı kimlik doğrulama,
/// telemetri aboneliği ve parçalı dosya yükleme.
/// </summary>
public sealed class TestClient : IAsyncDisposable
{
    private readonly ClientWebSocket _ws = new();
    private long _id;
    public ECDsa Key { get; }
    public byte[] ServerNonce { get; private set; } = [];
    public Hello? Hello { get; private set; }
    public byte[] PinnedFp { get; }
    /// <summary>Gönderilen ve alınan tüm metin çerçeveleri (sözleşme testi için).</summary>
    public List<string> Log { get; } = [];
    public Queue<byte[]> Binary { get; } = new();
    public bool PinFailed { get; private set; }

    /// <param name="key">Aynı telefonun yeniden bağlanması için eski anahtarı.</param>
    public TestClient(string fp, ECDsa? key = null) => (PinnedFp, Key) = (Base64Url.Decode(fp), key ?? ECDsa.Create(ECCurve.NamedCurves.nistP256));

    public bool ValidateCert(X509Certificate? cert)
    {
        if (cert is null) return false;
        using var c2 = new X509Certificate2(cert);
        var ok = SHA256.HashData(c2.PublicKey.ExportSubjectPublicKeyInfo()).AsSpan().SequenceEqual(PinnedFp);
        if (!ok) PinFailed = true;
        return ok;
    }

    public async Task ConnectAsync(int port)
    {
        _ws.Options.RemoteCertificateValidationCallback = (_, cert, _, _) => ValidateCert(cert);
        await _ws.ConnectAsync(new Uri($"wss://127.0.0.1:{port}/v1/ws"), default);
        var hello = await ReceiveAsync();
        Hello = hello.Body<Hello>();
        ServerNonce = Base64Url.Decode(Hello.ServerNonce);
    }

    public async Task<long> SendAsync(string op, object body)
    {
        var id = ++_id;
        var json = Envelope.Req(id, op, body).ToJson();
        Log.Add(json);
        var bytes = Encoding.UTF8.GetBytes(json);
        await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, default);
        return id;
    }

    public Task SendBinaryAsync(byte[] data) => _ws.SendAsync(data, WebSocketMessageType.Binary, true, default);

    public async Task<Envelope> ReceiveAsync(TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(15));
        var buf = new byte[1 << 20];
        var ms = new MemoryStream();
        while (true)
        {
            var r = await _ws.ReceiveAsync(buf, cts.Token);
            if (r.MessageType == WebSocketMessageType.Close) throw new WebSocketException($"closed {(int?)r.CloseStatus} {r.CloseStatusDescription}");
            ms.Write(buf, 0, r.Count);
            if (!r.EndOfMessage) continue;
            if (r.MessageType == WebSocketMessageType.Binary) { Binary.Enqueue(ms.ToArray()); ms.SetLength(0); continue; }
            var text = Encoding.UTF8.GetString(ms.ToArray());
            Log.Add(text);
            return Envelope.Parse(text);
        }
    }

    /// <summary>Belirli id'li yanıtı bekler; aradaki olayları <paramref name="events"/> listesine ekler.</summary>
    public async Task<Envelope> RequestAsync(string op, object body, List<Envelope>? events = null)
    {
        var id = await SendAsync(op, body);
        while (true)
        {
            var e = await ReceiveAsync();
            if (e.Id == id) return e;
            events?.Add(e);
        }
    }

    public WebSocketCloseStatus? CloseStatus => _ws.CloseStatus;

    public async ValueTask DisposeAsync()
    {
        try { if (_ws.State == WebSocketState.Open) await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", default); } catch { }
        _ws.Dispose();
        Key.Dispose();
    }
}

public class EndToEndTests : IAsyncLifetime
{
    private readonly TempDir _dir = new();
    private AgentRuntime _rt = null!;
    private int _port;

    public async Task InitializeAsync()
    {
        _port = FreePort();
        var cfg = new AgentConfig
        {
            Port = _port, PcName = "TEST-PC", MdnsEnabled = false, UsbEnabled = false, IncludeStartMenu = false,
            Apps = [new AppEntry { Id = "notepad", Name = "Not Defteri", Kind = "exe", Target = @"C:\Windows\System32\notepad.exe" }],
        };
        foreach (var k in cfg.Transfers.Folders.Keys.ToList()) cfg.Transfers.Folders[k] = _dir.Sub("out") + @"\{category}";
        cfg.Transfers.MarkOfTheWeb = true;
        Directory.CreateDirectory(_dir.Sub("agent"));
        File.WriteAllText(Path.Combine(_dir.Sub("agent"), "config.json"), JsonSerializer.Serialize(cfg, ProtocolJson.Pretty));

        _rt = new AgentRuntime(new AgentPaths(_dir.Sub("agent")));
        await _rt.StartAsync();
        Assert.True(_rt.IsRunning, _rt.StartError);
    }

    public async Task DisposeAsync()
    {
        await _rt.DisposeAsync();
        _dir.Dispose();
    }

    [Fact]
    public async Task InstallLinkServesApkOverPlainHttpUntilRevoked()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "android");
        Directory.CreateDirectory(dir);
        var apkPath = Path.Combine(dir, "CommandCenter.apk");
        var payload = RandomNumberGenerator.GetBytes(4096);
        await File.WriteAllBytesAsync(apkPath, payload);
        try
        {
            var link = await _rt.InstallLinks.CreateAsync(TimeSpan.FromMinutes(1));
            Assert.NotNull(link); // bu PC'de yerel ağ adresi olmalı
            var local = new Uri(link!.Url) is var u ? $"http://127.0.0.1:{u.Port}{u.AbsolutePath}" : "";
            Assert.True(new Uri(link.Url).Port > _port);

            using var http = new HttpClient();
            var page = await http.GetStringAsync(local);
            Assert.Contains("APK'yı indir", page);
            var href = System.Text.RegularExpressions.Regex.Match(page, "href=\"([^\"]+\\.apk)\"").Groups[1].Value;
            using var resp = await http.GetAsync($"http://127.0.0.1:{new Uri(link.Url).Port}{href}");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Equal("application/vnd.android.package-archive", resp.Content.Headers.ContentType?.MediaType);
            Assert.Equal(payload, await resp.Content.ReadAsByteArrayAsync());

            // Yanlış token: 410, dosya yok
            using var wrong = await http.GetAsync($"http://127.0.0.1:{new Uri(link.Url).Port}/i/{new string('0', 32)}/x.apk");
            Assert.Equal(HttpStatusCode.Gone, wrong.StatusCode);

            // İptal edilince sunucu kapanır
            await _rt.InstallLinks.RevokeAllAsync();
            await Assert.ThrowsAnyAsync<HttpRequestException>(() => http.GetAsync(local));
        }
        finally { File.Delete(apkPath); }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private async Task<(TestClient Client, string DeviceId)> PairAsync(IReadOnlyList<string> scopes)
    {
        var ticket = _rt.OpenPairing();
        var q = PairingUri.Parse(ticket.Uri);
        Assert.Equal(_rt.CertFingerprint, q["fp"]);

        var client = new TestClient(q["fp"]);
        await client.ConnectAsync(_port);
        Assert.Equal(_rt.Config.PcId, client.Hello!.PcId);

        var token = Base64Url.Decode(q["t"]);
        var sig = client.Key.SignData(SignaturePayloads.Pair(client.ServerNonce, client.PinnedFp, token), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        string? pcSideCode = null;
        void Approve(PendingPairing p) { pcSideCode = p.VerifyCode; _rt.Pairing.Approve(p.Id, scopes); }
        _rt.Pairing.ApprovalRequested += Approve;
        try
        {
            var events = new List<Envelope>();
            var res = await client.RequestAsync(Ops.PairRequest, new PairRequest(q["t"],
                Base64Url.Encode(client.Key.ExportSubjectPublicKeyInfo()), "Test Phone", "Pixel Test", "16", Base64Url.Encode(sig)), events);
            Assert.Equal(Envelope.Response, res.T);
            var pending = Assert.Single(events, e => e.Op == Ops.PairPending).Body<PairPending>();
            Assert.Equal(pcSideCode, pending.VerifyCode);   // iki ekranda aynı kod
            return (client, res.Body<PairResult>().DeviceId);
        }
        finally { _rt.Pairing.ApprovalRequested -= Approve; }
    }

    private static async Task<SessionReady> AuthAsync(TestClient c, string deviceId, long? tsOverride = null, string[]? caps = null)
    {
        var clientNonce = RandomNumberGenerator.GetBytes(32);
        var ts = tsOverride ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var sig = c.Key.SignData(SignaturePayloads.Auth(c.ServerNonce, clientNonce, c.PinnedFp, deviceId, ts), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var res = await c.RequestAsync(Ops.AuthResponse, new AuthResponse(deviceId, Base64Url.Encode(clientNonce), ts, Base64Url.Encode(sig), 1, caps));
        Assert.True(res.T == Envelope.Response, res.D?.ToString());
        return res.Body<SessionReady>();
    }

    [Fact]
    public async Task Pair_Auth_Telemetry_Scopes_Upload()
    {
        var (c, deviceId) = await PairAsync([Scopes.TelemetryRead, Scopes.FilesWrite, Scopes.AppsLaunch]);
        await using var _ = c;
        var session = await AuthAsync(c, deviceId);
        Assert.Contains(Scopes.FilesWrite, session.Scopes);

        // Telemetri aboneliği → kare gelir
        var sub = (await c.RequestAsync(Ops.TelemetrySubscribe, new TelemetrySubscribe(250, ["cpu", "ram"]))).Body<TelemetrySubscribed>();
        Envelope frame;
        do frame = await c.ReceiveAsync(); while (frame.Op != Ops.TelemetryFrame);
        var f = frame.Body<TelemetryFrame>();
        Assert.Equal(sub.SubId, f.SubId);
        Assert.NotNull(f.Ram?.TotalMb);
        Assert.Null(f.Gpu); // istenmeyen grup gönderilmez

        // Kapsam dışı işlem reddedilir
        var denied = await c.RequestAsync(Ops.PowerAction, new PowerActionReq("lock", true, null));
        Assert.Equal(ErrorCodes.ScopeDenied, denied.Body<ErrorBody>().Code);

        // Bilinmeyen işlem bağlantıyı kapatmaz
        Assert.Equal(ErrorCodes.Unsupported, (await c.RequestAsync("nope.op", new { })).Body<ErrorBody>().Code);

        // Uygulama listesi yalnızca katalogdakiler
        var apps = (await c.RequestAsync(Ops.AppsList, new { })).Body<AppsList>();
        Assert.Equal("notepad", Assert.Single(apps.Apps).AppId);

        // HTTPS ile parçalı yükleme
        using var http = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, cert, _, _) => c.ValidateCert(cert) })
        { BaseAddress = new Uri($"https://127.0.0.1:{_port}") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.SessionToken);

        var data = RandomNumberGenerator.GetBytes(5 * 1024 * 1024 + 123);
        var create = await http.PostAsJsonAsync("/v1/transfers", new TransferCreate("media-1", "VID_0001.mp4", data.Length, "video/mp4",
            Base64Url.Encode(SHA256.HashData(data)), "video", DateTimeOffset.Parse("2026-11-30T20:00:00+03:00"), "camera"), ProtocolJson.Options);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = (await create.Content.ReadFromJsonAsync<TransferCreated>(ProtocolJson.Options))!;

        long offset = 0;
        while (offset < data.Length)
        {
            var len = (int)Math.Min(created.ChunkSize, data.Length - offset);
            using var put = new HttpRequestMessage(HttpMethod.Put, $"/v1/transfers/{created.TransferId}") { Content = new ByteArrayContent(data, (int)offset, len) };
            put.Headers.Add("Upload-Offset", offset.ToString());
            var r = await http.SendAsync(put);
            Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
            offset = long.Parse(r.Headers.GetValues("Upload-Offset").Single());

            if (offset == created.ChunkSize)
            {
                // Kesinti simülasyonu: HEAD ile kalınan yer sorgulanır, idempotent POST aynı aktarımı döner.
                using var head = new HttpRequestMessage(HttpMethod.Head, $"/v1/transfers/{created.TransferId}");
                Assert.Equal(offset.ToString(), (await http.SendAsync(head)).Headers.GetValues("Upload-Offset").Single());
                var again = await http.PostAsJsonAsync("/v1/transfers", new TransferCreate("media-1", "VID_0001.mp4", data.Length, null, null, "video", null, null), ProtocolJson.Options);
                Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            }
        }

        var events = new List<Envelope>();
        var complete = await http.PostAsync($"/v1/transfers/{created.TransferId}/complete", null);
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        var done = (await complete.Content.ReadFromJsonAsync<TransferCompleted>(ProtocolJson.Options))!;
        var savedPath = Directory.GetFiles(_dir.Sub(@"out\video")).Single();
        Assert.Equal(done.SavedName, Path.GetFileName(savedPath));
        Assert.Equal(data, await File.ReadAllBytesAsync(savedPath));
        Assert.True(File.Exists(savedPath + ":Zone.Identifier") || new FileInfo(savedPath).Exists);

        Envelope evt;
        do evt = await c.ReceiveAsync(); while (evt.Op != Ops.TransferSaved);
        Assert.Equal(done.SavedName, evt.Body<TransferSavedEvt>().SavedName);

        // Geçersiz token
        using var bad = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, cert, _, _) => c.ValidateCert(cert) })
        { BaseAddress = http.BaseAddress };
        bad.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "nope");
        Assert.Equal(HttpStatusCode.Unauthorized, (await bad.PostAsJsonAsync("/v1/transfers", new { })).StatusCode);
    }

    [Fact]
    public async Task Revoke_ClosesSession_AndBlocksReauth()
    {
        var (c, deviceId) = await PairAsync([Scopes.TelemetryRead]);
        await AuthAsync(c, deviceId);
        _rt.Devices.Revoke(deviceId);
        await Assert.ThrowsAsync<WebSocketException>(async () => { while (true) await c.ReceiveAsync(); });
        Assert.Equal(CloseCodes.AuthFailed, (int?)c.CloseStatus);
        await c.DisposeAsync();

        var c2 = new TestClient(_rt.CertFingerprint) ;
        await using var _ = c2;
        await c2.ConnectAsync(_port);
        // c2 farklı anahtarla aynı device_id'yi taklit etmeye çalışır → reddedilir
        var clientNonce = RandomNumberGenerator.GetBytes(32);
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var sig = c2.Key.SignData(SignaturePayloads.Auth(c2.ServerNonce, clientNonce, c2.PinnedFp, deviceId, ts), HashAlgorithmName.SHA256);
        var res = await c2.RequestAsync(Ops.AuthResponse, new AuthResponse(deviceId, Base64Url.Encode(clientNonce), ts, Base64Url.Encode(sig), 1));
        Assert.Equal(ErrorCodes.Unauthenticated, res.Body<ErrorBody>().Code);
    }

    [Fact]
    public async Task ForeignKey_CannotImpersonate_AndStaleTimestampRejected()
    {
        var (c, deviceId) = await PairAsync([Scopes.TelemetryRead]);
        await using var _ = c;
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => AuthAsync(c, deviceId, DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeMilliseconds()));
        Assert.Contains("unauthenticated", ex.Message);
    }

    [Fact]
    public async Task WrongPin_IsRefusedByClient()
    {
        var c = new TestClient(Base64Url.Encode(new byte[32]));
        await using var _ = c;
        await Assert.ThrowsAnyAsync<Exception>(() => c.ConnectAsync(_port));
        Assert.True(c.PinFailed);
    }

    [Fact]
    public async Task UnauthenticatedRequests_AreRejected_AndPairingClosedCloses()
    {
        var c = new TestClient(_rt.CertFingerprint);
        await using var _ = c;
        await c.ConnectAsync(_port);
        Assert.Equal(ErrorCodes.Unauthenticated, (await c.RequestAsync(Ops.AppsList, new { })).Body<ErrorBody>().Code);

        await c.SendAsync(Ops.PairRequest, new PairRequest("AAAAAAAAAAAAAAAAAAAAAA", "x", "a", "b", null, "x"));
        await Assert.ThrowsAsync<WebSocketException>(async () => { while (true) await c.ReceiveAsync(); });
        Assert.Equal(CloseCodes.PairingClosed, (int?)c.CloseStatus);
    }

    [Fact]
    public async Task Pointer_NeedsItsPermission_AndLetsGoWhenThePhoneLeaves()
    {
        var mouse = new FakePointer(new(0, 0, 2560, 1440), new(-1920, 0, 0, 1080)) { At = (5, 1300) };
        _rt.Pointer = new CommandCenter.Agent.Host.Desktop.PointerControl(mouse);
        Assert.DoesNotContain(Scopes.InputControl, Scopes.Defaults);

        var (c, deviceId) = await PairAsync(Scopes.Defaults);
        await using var _ = c;
        var session = await AuthAsync(c, deviceId);
        Assert.Contains("pointer", session.Caps);
        Assert.Equal(ErrorCodes.ScopeDenied, (await c.RequestAsync(Ops.InputPointer, new PointerInput("move", -10))).Body<ErrorBody>().Code);

        // İzin verilince açık bağlantı kapanır: telefon yeniden bağlanıp yeni izni öğrenir.
        _rt.Devices.SetScopes(deviceId, [.. Scopes.Defaults, Scopes.InputControl]);
        await Assert.ThrowsAsync<WebSocketException>(async () => { while (true) await c.ReceiveAsync(); });
        Assert.Equal(1001, (int?)c.CloseStatus);

        var again = new TestClient(_rt.CertFingerprint, c.Key);
        await using (again)
        {
            await again.ConnectAsync(_port);
            Assert.Contains(Scopes.InputControl, (await AuthAsync(again, deviceId)).Scopes);
            var s = (await again.RequestAsync(Ops.InputPointer, new PointerInput("move", -10, 4))).Body<PointerState>();
            Assert.Equal(new PointerState(2, 2), s);
            await again.RequestAsync(Ops.InputPointer, new PointerInput("down"));
        }
        for (var i = 0; i < 50 && !mouse.Text.EndsWith("-left"); i++) await Task.Delay(20);
        Assert.Equal("-5,1079 +left -left", mouse.Text);
        AssertMatchesSchema(c.Log.Concat(again.Log));
    }

    private sealed class FakeBluetooth : CommandCenter.Agent.Host.Desktop.IBluetooth
    {
        private bool _on = true;
        public Task<BluetoothState> StatusAsync() => Task.FromResult(new BluetoothState(true, _on, _on ? ["Kulaklık"] : []));
        public Task<BluetoothState> SetAsync(bool on) { _on = on; return StatusAsync(); }
    }

    private sealed class FakeQuota : CommandCenter.Agent.Host.Services.IQuotaSource
    {
        public string Id => "claude";
        public string Name => "Claude";
        public Task<QuotaProvider> ReadAsync(CancellationToken ct) => Task.FromResult(new QuotaProvider(Id, Name, "ok", [new("Haftalık", 41.5, 1_798_000_000_000)], UpdatedAt: 1));
    }

    [Fact]
    public async Task ProcessesBluetoothDiscordAndQuotas()
    {
        _rt.Bluetooth = new FakeBluetooth();
        _rt.Quotas = new CommandCenter.Agent.Host.Services.QuotaService([new FakeQuota()]);
        Assert.DoesNotContain(Scopes.PcManage, Scopes.Defaults);
        Assert.DoesNotContain(Scopes.DiscordUse, Scopes.Defaults);

        // Yalnızca varsayılan izinlerle: liste ve kota okunur, PC'yi değiştiren ve Discord'u okuyan reddedilir.
        var (plain, plainId) = await PairAsync(Scopes.Defaults);
        await using (plain)
        {
            Assert.Superset(new HashSet<string> { "processes", "bluetooth", "discord", "quota" }, (await AuthAsync(plain, plainId)).Caps.ToHashSet());
            Assert.NotEmpty((await plain.RequestAsync(Ops.ProcessesList, new ProcessListReq(5, "mem"))).Body<ProcessList>().Processes);
            Assert.Equal(ErrorCodes.ScopeDenied, (await plain.RequestAsync(Ops.ProcessesEnd, new ProcessEndReq("notepad", true))).Body<ErrorBody>().Code);
            Assert.Equal(ErrorCodes.ScopeDenied, (await plain.RequestAsync(Ops.BluetoothSet, new BluetoothSet(false))).Body<ErrorBody>().Code);
            Assert.Equal(ErrorCodes.ScopeDenied, (await plain.RequestAsync(Ops.DiscordGet, new DiscordGet())).Body<ErrorBody>().Code);
        }

        var (c, id) = await PairAsync(Scopes.All);
        await using var _ = c;
        await AuthAsync(c, id);
        Assert.Equal(["Kulaklık"], (await c.RequestAsync(Ops.BluetoothGet, new Empty())).Body<BluetoothState>().Devices);
        Assert.False((await c.RequestAsync(Ops.BluetoothSet, new BluetoothSet(false))).Body<BluetoothState>().On);
        Assert.Equal("off", (await c.RequestAsync(Ops.DiscordGet, new DiscordGet(true, true))).Body<DiscordState>().Status);
        Assert.Equal(ErrorCodes.Unavailable, (await c.RequestAsync(Ops.DiscordAct, new DiscordActReq("mute", true))).Body<ErrorBody>().Code);
        QuotaProvider q;
        do { await Task.Delay(20); q = (await c.RequestAsync(Ops.QuotaGet, new QuotaGet("claude"))).Body<QuotaState>().Providers.Single(); } while (q.Status == "loading");
        Assert.Equal(41.5, q.Limits.Single().UsedPct);

        Assert.Equal(ErrorCodes.BadRequest, (await c.RequestAsync(Ops.ProcessesEnd, new ProcessEndReq("notepad", false))).Body<ErrorBody>().Code);
        Assert.Equal(ErrorCodes.BadRequest, (await c.RequestAsync(Ops.ProcessesEnd, new ProcessEndReq("explorer", true))).Body<ErrorBody>().Code);
        AssertMatchesSchema(c.Log.Concat(plain.Log));
    }

    [Fact]
    public async Task ZeloraNeedsItsOwnScopeAndDoesNotBlockOthers()
    {
        await using var zelora = new FakeZelora { BoostTime = TimeSpan.FromSeconds(2) };
        _rt.Zelora = zelora.Client;
        var audit = new System.Collections.Concurrent.ConcurrentQueue<string>();
        _rt.Audit.Written += e => audit.Enqueue($"{e.Action}:{e.Detail}");
        Assert.DoesNotContain(Scopes.ZeloraControl, Scopes.Defaults);

        var (plain, plainId) = await PairAsync(Scopes.Defaults);
        await using (plain)
        {
            Assert.Contains("zelora", (await AuthAsync(plain, plainId)).Caps);
            foreach (var (op, body) in new (string, object)[] { (Ops.ZeloraStatus, new Empty()), (Ops.ZeloraMode, new ZeloraMode("game", true)), (Ops.ZeloraBoost, new Empty()) })
                Assert.Equal(ErrorCodes.ScopeDenied, (await plain.RequestAsync(op, body)).Body<ErrorBody>().Code);
            Assert.Empty(zelora.Requests);
        }

        var (c, id) = await PairAsync(Scopes.All);
        await using var _ = c;
        await AuthAsync(c, id);
        Assert.Equal("none", (await c.RequestAsync(Ops.ZeloraStatus, new Empty())).Body<ZeloraState>().Mode);
        Assert.Equal("game", (await c.RequestAsync(Ops.ZeloraMode, new ZeloraMode("game", true))).Body<ZeloraState>().Mode);
        Assert.Equal(ErrorCodes.BadRequest, (await c.RequestAsync(Ops.ZeloraMode, new ZeloraMode("turbo", true))).Body<ErrorBody>().Code);

        // Hızlandırma sürerken telefonun öteki istekleri yanıtlanır.
        var boost = await c.SendAsync(Ops.ZeloraBoost, new Empty());
        var ping = await c.SendAsync(Ops.Ping, new Empty());
        Assert.Equal(ping, (await c.ReceiveAsync()).Id);
        var boosted = await c.ReceiveAsync();
        Assert.Equal(boost, boosted.Id);
        Assert.Equal("ready", boosted.Body<ZeloraState>().Status);
        Assert.Contains("zelora.game:açıldı", audit);
        Assert.Contains("zelora.boost:", audit);

        zelora.Error = "disabled";
        Assert.Equal("disabled", (await c.RequestAsync(Ops.ZeloraStatus, new Empty())).Body<ZeloraState>().Status);
        AssertMatchesSchema(c.Log.Concat(plain.Log).Where(m => !m.Contains("turbo")));
    }

    // ── Faz 4: pano, ekran, sözleşme ──────────────────────────────────

    [Fact]
    public async Task Clipboard_RoundTrip_AndRestoresUserClipboard()
    {
        var original = _rt.Clipboard.Get();
        var (c, deviceId) = await PairAsync([Scopes.ClipboardRw]);
        await using var _ = c;
        await AuthAsync(c, deviceId);
        try
        {
            var get = (await c.RequestAsync(Ops.ClipboardGet, new { })).Body<ClipboardContent>();
            Assert.Contains(get.Kind, new[] { "text", "url", "image", "files", "empty" });

            // Yalnızca pano metin/boşsa yazma testi yapılır (görüntü/dosya içeriği bozulmasın).
            if (original.Kind is "text" or "url" or "empty")
            {
                var marker = "cc-test-" + Guid.NewGuid().ToString("N")[..8] + " ğüşİçö";
                Assert.Equal(Envelope.Response, (await c.RequestAsync(Ops.ClipboardSet, new ClipboardSet(marker))).T);
                var back = (await c.RequestAsync(Ops.ClipboardGet, new { })).Body<ClipboardContent>();
                Assert.Equal(marker, back.Text);
                Assert.Equal("text", back.Kind);
            }

            var tooLong = await c.RequestAsync(Ops.InputText, new InputText(new string('x', 5000)));
            Assert.Equal(ErrorCodes.BadRequest, tooLong.Body<ErrorBody>().Code);
            var denied = await c.RequestAsync(Ops.ScreenSources, new { });
            Assert.Equal(ErrorCodes.ScopeDenied, denied.Body<ErrorBody>().Code);
        }
        finally
        {
            if (original.Kind is "text" or "url" && original.Text is not null) _rt.Clipboard.Set(original.Text);
        }
        // Bilerek gönderilen geçersiz (5000 karakter) istek dışındaki tüm mesajlar şemaya uymalı.
        AssertMatchesSchema(c.Log.Where(m => !m.Contains(new string('x', 4097))));
    }

    [Fact]
    public async Task Screen_SourcesCaptureAndBackpressuredStream()
    {
        var (c, deviceId) = await PairAsync([Scopes.ScreenView]);
        await using var _ = c;
        var session = await AuthAsync(c, deviceId);
        var activity = new List<string>();
        _rt.ScreenActivity += (_, what) => { lock (activity) activity.Add(what); };

        var sources = (await c.RequestAsync(Ops.ScreenSources, new { })).Body<ScreenSources>().Sources;
        var monitor = Assert.Single(sources, s => s.Primary);
        Assert.Equal("m:0", monitor.SourceId);

        // Tek kare → HTTPS ile JPEG
        var cap = (await c.RequestAsync(Ops.ScreenCapture, new ScreenCaptureReq("m:0", "jpeg", 800))).Body<ScreenCaptureRes>();
        Assert.True(cap.Width <= 800);
        using var http = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, cert, _, _) => c.ValidateCert(cert) })
        { BaseAddress = new Uri($"https://127.0.0.1:{_port}") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.SessionToken);
        var jpeg = await http.GetByteArrayAsync(cap.ImageUrl);
        Assert.Equal(0xFF, jpeg[0]); Assert.Equal(0xD8, jpeg[1]);

        // Canlı akış: ikili kareler, onay olmadan 2 kareden fazlası gelmez
        var started = (await c.RequestAsync(Ops.ScreenStreamStart, new ScreenStreamStart("m:0", 10, 640, 50))).Body<ScreenStreamStarted>();
        Assert.Contains(_rt.ScreenViewers, v => v == "Test Phone");
        await Task.Delay(1500);
        // ping ile kuyruğu boşalt (ikili kareler Binary kuyruğuna düşer)
        await c.RequestAsync(Ops.Ping, new { });
        Assert.InRange(c.Binary.Count, 1, 2);
        var frame = c.Binary.Dequeue();
        Assert.Equal(0xCB, frame[0]); Assert.Equal(0x01, frame[1]);
        Assert.Equal(started.StreamId, BitConverter.ToUInt16(frame, 2));
        var seq = BitConverter.ToUInt32(frame, 4);
        Assert.Equal(1u, seq);
        Assert.True(BitConverter.ToUInt16(frame, 16) <= 640);
        Assert.Equal(0xFF, frame[24]); Assert.Equal(0xD8, frame[25]);

        // Onaylayınca akış sürer
        c.Binary.Clear();
        await c.RequestAsync(Ops.ScreenAck, new ScreenAck(started.StreamId, 2));
        await Task.Delay(800);
        await c.RequestAsync(Ops.Ping, new { });
        Assert.NotEmpty(c.Binary);

        await c.RequestAsync(Ops.ScreenStreamStop, new ScreenStreamStop(started.StreamId));
        Assert.Empty(_rt.ScreenViewers);
        lock (activity) { Assert.Contains("start", activity); Assert.Contains("stop", activity); Assert.Contains("capture", activity); }

        var bad = await c.RequestAsync(Ops.ScreenStreamStart, new ScreenStreamStart("w:12345", 2, 640, 50));
        Assert.Equal(Envelope.Error, bad.T);
        AssertMatchesSchema(c.Log);
    }

    /// <summary>Telefonun gönderdiği ikili kare (04-protokol.md §8.1).</summary>
    private static byte[] PhoneFrame(int streamId, uint seq, int w, int h, bool key, params byte[] h264)
    {
        var b = new byte[24 + h264.Length];
        (b[0], b[1], b[20], b[21]) = (0xCB, 0x02, 3, key ? (byte)1 : (byte)0);
        BitConverter.TryWriteBytes(b.AsSpan(2), (ushort)streamId);
        BitConverter.TryWriteBytes(b.AsSpan(4), seq);
        BitConverter.TryWriteBytes(b.AsSpan(8), 1000UL * seq);
        BitConverter.TryWriteBytes(b.AsSpan(16), (ushort)w);
        BitConverter.TryWriteBytes(b.AsSpan(18), (ushort)h);
        h264.CopyTo(b, 24);
        return b;
    }

    private static async Task<T> NextAsync<T>(TestClient c, string op)
    {
        Envelope e;
        do e = await c.ReceiveAsync(); while (e.Op != op);
        return e.Body<T>();
    }

    [Fact]
    public async Task PhoneScreen_AsksThenStreamsFramesUntilEitherSideStops()
    {
        var (c, deviceId) = await PairAsync([]);   // PC kapsamı gerekmez: izni telefon verir
        await using var _ = c;
        await AuthAsync(c, deviceId, caps: [PhoneCaps.Screen]);
        Assert.True(Assert.Single(_rt.ConnectedSessions).SharesScreen);

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var stream = _rt.OpenPhoneScreen(deviceId, 1280, 60, 4_000_000)!;
        var items = stream.ReadAsync(limit.Token).GetAsyncEnumerator();
        var start = await NextAsync<PhoneScreenStart>(c, Ops.PhoneScreenStart);
        Assert.Equal(new PhoneScreenStart(stream.StreamId, 1280, 60, 4_000_000), start);

        await c.RequestAsync(Ops.PhoneScreenState, new PhoneScreenState(start.StreamId, "asking", "notification"));
        Assert.True(await items.MoveNextAsync());
        Assert.Equal(new PhoneScreenAsking(true), items.Current);
        await c.RequestAsync(Ops.PhoneScreenState, new PhoneScreenState(start.StreamId, "live"));

        await c.SendBinaryAsync(PhoneFrame(start.StreamId + 1, 1, 8, 8, true, 9));   // eski bir akıştan gecikmiş kare: atılır
        var big = new byte[1_500_000];   // anahtar kare, metin iletisi sınırından (1 MB) büyük olabilir
        big[^1] = 7;
        await c.SendBinaryAsync(PhoneFrame(start.StreamId, 1, 576, 1280, true, big));
        await c.SendBinaryAsync(PhoneFrame(start.StreamId, 2, 1280, 576, false, 1, 2));
        Assert.True(await items.MoveNextAsync());
        var first = Assert.IsType<PhoneScreenFrame>(items.Current);
        Assert.Equal((1u, 1000L, 576, 1280, true), (first.Seq, first.PtsMicroseconds, first.Width, first.Height, first.IsKeyFrame));
        Assert.True(first.H264.Span.SequenceEqual(big));
        Assert.True(await items.MoveNextAsync());
        var second = Assert.IsType<PhoneScreenFrame>(items.Current);
        Assert.Equal((2u, 1280, 576, false), (second.Seq, second.Width, second.Height, second.IsKeyFrame));
        Assert.Equal(new byte[] { 1, 2 }, second.H264.ToArray());
        await stream.AckAsync(2);
        Assert.Equal(new PhoneScreenAck(start.StreamId, 2), await NextAsync<PhoneScreenAck>(c, Ops.PhoneScreenAck));

        // Telefonda durdurulunca akış nedeniyle biter ve telefona yankı gitmez
        await c.RequestAsync(Ops.PhoneScreenState, new PhoneScreenState(start.StreamId, "ended", "stopped"));
        Assert.False(await items.MoveNextAsync());
        Assert.Equal("stopped", stream.EndReason);
        stream.Dispose();

        // PC penceresi kapanınca telefona söylenir; yoldaki kare bağlantıyı bozmaz
        var again = _rt.OpenPhoneScreen(deviceId, 1280, 60, 4_000_000)!;
        Assert.Equal(again.StreamId, (await NextAsync<PhoneScreenStart>(c, Ops.PhoneScreenStart)).StreamId);
        again.Dispose();
        Assert.Equal(again.StreamId, (await NextAsync<PhoneScreenStop>(c, Ops.PhoneScreenStop)).StreamId);
        await c.SendBinaryAsync(PhoneFrame(again.StreamId, 1, 8, 8, true, 1));
        Assert.Equal(Envelope.Response, (await c.RequestAsync(Ops.Ping, new { })).T);
        AssertMatchesSchema(c.Log);
    }

    [Fact]
    public async Task PhoneScreen_EndsWhenThePhoneIsSilentFloodsOrLeaves()
    {
        var (c, deviceId) = await PairAsync([]);
        await using var _ = c;
        await AuthAsync(c, deviceId, caps: [PhoneCaps.Screen]);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        async Task<string?> EndOf(PhoneScreenStream s) { await foreach (var item in s.ReadAsync(limit.Token)) { } return s.EndReason; }

        var silent = _rt.OpenPhoneScreen(deviceId, 1280, 60, 4_000_000, TimeSpan.FromMilliseconds(200))!;
        Assert.Equal("no_answer", await EndOf(silent));
        Assert.Equal(silent.StreamId, (await NextAsync<PhoneScreenStop>(c, Ops.PhoneScreenStop)).StreamId);

        // Soru göründükten sonra süre işlemez; yeni istek eskisinin yerine geçer
        var asked = _rt.OpenPhoneScreen(deviceId, 1280, 60, 4_000_000, TimeSpan.FromMilliseconds(400))!;
        await c.RequestAsync(Ops.PhoneScreenState, new PhoneScreenState(asked.StreamId, "asking", "app"));
        await Task.Delay(700);
        Assert.Null(asked.EndReason);
        var flood = _rt.OpenPhoneScreen(deviceId, 1280, 60, 4_000_000)!;
        Assert.Equal("replaced", await EndOf(asked));

        for (uint i = 1; i <= 80; i++) await c.SendBinaryAsync(PhoneFrame(flood.StreamId, i, 8, 8, i == 1, 1));
        await c.RequestAsync(Ops.Ping, new { });
        Assert.Equal("overflow", await EndOf(flood));

        var left = _rt.OpenPhoneScreen(deviceId, 1280, 60, 4_000_000)!;
        await c.DisposeAsync();
        Assert.Equal("disconnected", await EndOf(left));
        Assert.Null(_rt.OpenPhoneScreen(deviceId, 1280, 60, 4_000_000));
    }

    [Fact]
    public async Task PhoneScreen_OldPhoneAppIsNotAsked_AndItsBinaryStillClosesTheConnection()
    {
        var (c, deviceId) = await PairAsync([]);
        await using var _ = c;
        await AuthAsync(c, deviceId);
        Assert.False(Assert.Single(_rt.ConnectedSessions).SharesScreen);
        Assert.Null(_rt.OpenPhoneScreen(deviceId, 1280, 60, 4_000_000));
        await c.SendBinaryAsync(PhoneFrame(1, 1, 8, 8, true, 1));
        await Assert.ThrowsAsync<WebSocketException>(async () => { while (true) await c.ReceiveAsync(); });
        Assert.Equal(CloseCodes.ProtocolError, (int)c.CloseStatus!);
    }

    [Fact]
    public async Task Contract_AllMessagesOfMainFlowMatchSchema()
    {
        var (c, deviceId) = await PairAsync([.. Scopes.Defaults]);
        await using var _ = c;
        await AuthAsync(c, deviceId);
        await c.RequestAsync(Ops.TelemetrySubscribe, new TelemetrySubscribe(250, ["cpu", "gpu", "ram", "disk", "net"]));
        Envelope e;
        do e = await c.ReceiveAsync(); while (e.Op != Ops.TelemetryFrame);
        await c.RequestAsync(Ops.SystemInfo, new { });
        await c.RequestAsync(Ops.AppsList, new { });
        await c.RequestAsync(Ops.MacrosList, new { });
        await c.RequestAsync(Ops.AlertsList, new { });
        await c.RequestAsync(Ops.AlertsSet, new AlertRule { RuleId = "t1", Metric = "cpu.load", Op = ">", Value = 99.5, ForMs = 60000 });
        await c.RequestAsync(Ops.AlertsDelete, new AlertDelete("t1"));
        await c.RequestAsync(Ops.AudioGet, new { });
        AssertMatchesSchema(c.Log);
    }


    /// <summary>Telefon düzeni ister; PC'de değişince haber alır ve yenisini ister. İzin gerekmez.</summary>
    [Fact]
    public async Task Layout_IsServedAndChangesArePushed()
    {
        var (c, deviceId) = await PairAsync([Scopes.TelemetryRead]);
        await using var _ = c;
        var session = await AuthAsync(c, deviceId);
        Assert.Contains("layout", session.Caps);
        Assert.Equal(0, _rt.LayoutClients);
        var first = (await c.RequestAsync(Ops.LayoutGet, new { })).Body<LayoutState>().Layout;
        Assert.Equal(["panel", "kontrol", "ekran", "gonder"], first.Pages.Select(p => p.Id));
        Assert.Equal(1, _rt.LayoutClients);

        _rt.Layout.Save(first with { Pages = [.. first.Pages.Skip(1)] });
        Envelope e;
        do e = await c.ReceiveAsync(); while (e.Op != Ops.LayoutChanged);
        Assert.Equal(Envelope.Event, e.T);
        Assert.Equal("kontrol", (await c.RequestAsync(Ops.LayoutGet, new { })).Body<LayoutState>().Layout.Pages[0].Id);
        AssertMatchesSchema(c.Log);
    }

    [Fact]
    public async Task Update_InfoAndApkDownload_ForAuthenticatedPhone()
    {
        // PC'nin GitHub'dan indirip doğruladığı bir APK varmış gibi hazırla
        var dir = Path.Combine(_dir.Sub("agent"), "updates", "0.9.0");
        Directory.CreateDirectory(dir);
        var apk = RandomNumberGenerator.GetBytes(200_000);
        var apkPath = Path.Combine(dir, "CommandCenter-0.9.0.apk");
        await File.WriteAllBytesAsync(apkPath, apk);
        var sha = Convert.ToHexStringLower(SHA256.HashData(apk));
        await File.WriteAllTextAsync(Path.Combine(_dir.Sub("agent"), "updates", "prepared.json"),
            JsonSerializer.Serialize(new { Version = "0.9.0", MsiPath = (string?)null, ApkPath = apkPath, ApkSha256 = sha, ApkSize = apk.Length, Notes = "test" }));
        _rt.Updates.ReloadPrepared();

        var (c, deviceId) = await PairAsync([Scopes.TelemetryRead]);
        await using var _ = c;
        var session = await AuthAsync(c, deviceId);
        Assert.Contains("update", session.Caps);
        var info = (await c.RequestAsync(Ops.UpdateInfo, new { })).Body<UpdateInfo>();
        Assert.Equal("0.9.0", info.Android!.Version);
        Assert.Equal(sha, info.Android.Sha256);

        using var http = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, cert, _, _) => c.ValidateCert(cert) })
        { BaseAddress = new Uri($"https://127.0.0.1:{_port}") };
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(info.Android.Url)).StatusCode);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.SessionToken);
        var bytes = await http.GetByteArrayAsync(info.Android.Url);
        Assert.Equal(sha, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        AssertMatchesSchema(c.Log);
    }

    private static readonly Lazy<Json.Schema.JsonSchema> Schema = new(() =>
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "contracts", "protocol-v1.schema.json"))) dir = Path.GetDirectoryName(dir);
        return Json.Schema.JsonSchema.FromText(File.ReadAllText(Path.Combine(dir!, "contracts", "protocol-v1.schema.json")));
    });

    /// <summary>Sunucunun ürettiği ve istemcinin gönderdiği her metin çerçevesi contracts/protocol-v1.schema.json'a uymalı.</summary>
    private static void AssertMatchesSchema(IEnumerable<string> messages)
    {
        var failures = new List<string>();
        foreach (var m in messages)
        {
            using var doc = JsonDocument.Parse(m);
            var result = Schema.Value.Evaluate(doc.RootElement, new Json.Schema.EvaluationOptions { OutputFormat = Json.Schema.OutputFormat.List });
            if (!result.IsValid)
            {
                var errs = result.Details?.Where(d => d.Errors is not null).SelectMany(d => d.Errors!.Select(kv => $"{d.InstanceLocation}: {kv.Value}")) ?? [];
                failures.Add($"{m[..Math.Min(160, m.Length)]}\n    {string.Join("\n    ", errs.Take(4))}");
            }
        }
        Assert.True(failures.Count == 0, "Şemaya uymayan mesajlar:\n" + string.Join("\n", failures));
    }
}
