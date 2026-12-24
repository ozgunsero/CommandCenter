using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CommandCenter.Agent.Host.Updates;
using CommandCenter.Core.Updates;

namespace CommandCenter.Tests;

public class SemVerTests
{
    [Theory]
    [InlineData("v0.5.0", "0.4.9", 1)]
    [InlineData("0.5.0", "0.5.0", 0)]
    [InlineData("0.5.0-beta.1", "0.5.0", -1)]
    [InlineData("1.0", "0.9.9", 1)]
    [InlineData("0.10.0", "0.9.0", 1)]
    public void Compares(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(SemVer.Parse(a).CompareTo(SemVer.Parse(b))));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1")]
    [InlineData("1.x.0")]
    public void RejectsInvalid(string s) => Assert.False(SemVer.TryParse(s, out _));
}

/// <summary>GitHub API'sini taklit eder: /releases, /releases/assets/{id} (Accept: octet-stream).</summary>
public sealed class FakeGitHub : HttpMessageHandler
{
    public Dictionary<long, (string Name, byte[] Data)> Assets { get; } = [];
    public List<object> Releases { get; } = [];
    public List<HttpRequestMessage> Requests { get; } = [];
    public string? ExpectedToken { get; set; } = "ghp_test";
    /// <summary>/releases/latest yanıtı (GitHub'da liste önbellekten gelir; yeni sürüm yalnızca burada görünebilir).</summary>
    public object? Latest { get; set; }

    /// <summary>Gerçek bağlantıdaki gibi her okumada 4 KB verir.</summary>
    public bool SmallReads { get; set; }
    private sealed class Trickle(byte[] data) : MemoryStream(data)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) { await Task.Yield(); return Read(b.Span[..Math.Min(b.Length, 4096)]); }
    }

    public long AddAsset(string name, byte[] data) { var id = Assets.Count + 100; Assets[id] = (name, data); return id; }

    public void AddRelease(string tag, bool prerelease = false, string? sumsOverride = null, bool includeSums = true, params string[] assetNames)
    {
        var assets = Assets.Where(a => assetNames.Contains(a.Value.Name)).Select(a => new { id = a.Key, name = a.Value.Name, size = a.Value.Data.Length }).ToList();
        if (includeSums)
        {
            var sums = sumsOverride ?? string.Join("\n", assets.Select(a => $"{Convert.ToHexStringLower(SHA256.HashData(Assets[a.id].Data))}  {a.name}"));
            var sid = AddAsset("SHA256SUMS.txt", Encoding.UTF8.GetBytes(sums));
            assets.Add(new { id = sid, name = "SHA256SUMS.txt", size = sums.Length });
        }
        Releases.Add(new { tag_name = tag, body = $"Notlar {tag}", draft = false, prerelease, published_at = DateTimeOffset.UtcNow, assets });
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Requests.Add(req);
        if (req.Headers.Authorization?.Parameter != ExpectedToken) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("/releases/latest"))
            return Task.FromResult(Latest is null ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(Latest)) });
        if (path.EndsWith("/releases"))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(Releases)) });
        var idPart = path[(path.LastIndexOf('/') + 1)..];
        if (path.Contains("/releases/assets/") && long.TryParse(idPart, out var id) && Assets.TryGetValue(id, out var a))
        {
            Assert.Contains("application/octet-stream", req.Headers.Accept.ToString());
            HttpContent c = SmallReads ? new StreamContent(new Trickle(a.Data)) : new ByteArrayContent(a.Data);
            c.Headers.ContentLength = a.Data.Length;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = c });
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

public class UpdateServiceTests
{
    private static (UpdateService Svc, FakeGitHub Gh, TempDir Dir) Make(string current = "0.4.1")
    {
        var dir = new TempDir();
        var gh = new FakeGitHub();
        var svc = new UpdateService(dir.Path, () => "owner/repo", gh, SemVer.Parse(current));
        return (svc, gh, dir);
    }

    [Fact]
    public async Task NoToken_ReportsNoToken_AndSendsNothing()
    {
        var (svc, gh, dir) = Make();
        using var _ = dir;
        await svc.CheckAsync(download: true);
        Assert.Equal(UpdateState.NoToken, svc.State);
        Assert.Empty(gh.Requests);
    }

    private sealed class CountingContext : SynchronizationContext
    {
        public int Posts;
        public override void Post(SendOrPostCallback d, object? state) { Interlocked.Increment(ref Posts); base.Post(d, state); }
    }

    /// <summary>1.5.5'te "indiriliyor" ekranı kilitleniyordu: indirme arayüz iş parçacığında sürüyor, her parçada ekran yeniden çiziliyordu.</summary>
    [Fact]
    public async Task DownloadDoesNotFloodTheUi()
    {
        var (svc, gh, dir) = Make();
        using var _ = dir;
        gh.SmallReads = true;
        gh.AddAsset("CommandCenter-0.5.0-x64.msi", RandomNumberGenerator.GetBytes(6_000_000));
        gh.AddAsset("CommandCenter-0.5.0.apk", RandomNumberGenerator.GetBytes(2_000_000));
        gh.AddRelease("v0.5.0", assetNames: ["CommandCenter-0.5.0-x64.msi", "CommandCenter-0.5.0.apk"]);
        svc.SetToken("ghp_test");
        var changes = 0; var last = 0.0;
        svc.Changed += () => { Interlocked.Increment(ref changes); last = svc.DownloadProgress; };

        var ui = new CountingContext();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(ui);
        Task check;
        try { check = svc.CheckAsync(download: true); } finally { SynchronizationContext.SetSynchronizationContext(before); }
        await check;

        Assert.Equal(UpdateState.Ready, svc.State);
        Assert.Equal(1, last, 3);
        Assert.InRange(changes, 50, 110);
        Assert.Equal(0, ui.Posts);
    }

    [Fact]
    public async Task DownloadsNewest_VerifiesHashes_AndOffersApk()
    {
        var (svc, gh, dir) = Make();
        using var _ = dir;
        var msi = RandomNumberGenerator.GetBytes(300_000);
        var apk = RandomNumberGenerator.GetBytes(120_000);
        gh.AddAsset("CommandCenter-0.5.0-x64.msi", msi);
        gh.AddAsset("CommandCenter-0.5.0.apk", apk);
        gh.AddRelease("v0.5.0", assetNames: ["CommandCenter-0.5.0-x64.msi", "CommandCenter-0.5.0.apk"]);
        gh.AddRelease("v0.6.0-beta.1", prerelease: true);   // ön sürüm atlanır
        gh.AddRelease("v0.3.0");                             // eski sürüm
        svc.SetToken("ghp_test");

        await svc.CheckAsync(download: true);

        Assert.Equal(UpdateState.Ready, svc.State);
        Assert.Equal("0.5.0", svc.Latest!.Version.ToString());
        Assert.Equal(msi, await File.ReadAllBytesAsync(svc.Prepared!.MsiPath!));
        var info = svc.Info();
        Assert.True(info.Pc.UpdateAvailable);
        Assert.Equal("0.5.0", info.Android!.Version);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(apk)), info.Android.Sha256);
        Assert.Equal(apk.Length, info.Android.Size);
        // Token diskte düz metin olarak durmaz
        Assert.DoesNotContain("ghp_test", Encoding.UTF8.GetString(await File.ReadAllBytesAsync(Path.Combine(dir.Path, "github-token.bin"))));
        // Kullanıcı bilgisi değil, genel istemci adı gönderilir
        Assert.All(gh.Requests, r => Assert.Equal("CommandCenter-Updater/1.0", r.Headers.UserAgent.ToString()));

        // Yeniden başlatma: hazır güncelleme diskten yüklenir
        var again = new UpdateService(dir.Path, () => "owner/repo", gh, SemVer.Parse("0.4.1"));
        Assert.Equal(UpdateState.Ready, again.State);
        Assert.NotNull(again.AndroidUpdate());
        // Kurulduktan sonra (sürüm = 0.5.0) MSI tekrar önerilmez ama APK telefona sunulmaya devam eder
        var installed = new UpdateService(dir.Path, () => "owner/repo", gh, SemVer.Parse("0.5.0"));
        Assert.Null(installed.Prepared!.MsiPath);
        Assert.NotNull(installed.AndroidUpdate());
    }

    [Fact]
    public async Task FindsReleaseMissingFromCachedList()
    {
        using var dir = new TempDir();
        var gh = new FakeGitHub();
        gh.AddRelease("v0.4.0");
        gh.AddAsset("CommandCenter-0.5.0.apk", RandomNumberGenerator.GetBytes(500));
        gh.AddRelease("v0.5.0", assetNames: ["CommandCenter-0.5.0.apk"]);
        gh.Latest = gh.Releases[^1];
        gh.Releases.RemoveAt(gh.Releases.Count - 1);   // liste henüz güncellenmemiş
        var svc = new UpdateService(dir.Path, () => "owner/repo", gh, SemVer.Parse("0.4.1"));
        svc.SetToken("ghp_test");
        await svc.CheckAsync(download: false);
        Assert.Equal("0.5.0", svc.Latest!.Version.ToString());
    }

    [Fact]
    public async Task BundledApkWinsOverOlderDownloadedApk()
    {
        var (svc, gh, dir) = Make();
        using var _ = dir;
        gh.AddAsset("CommandCenter-0.5.0.apk", RandomNumberGenerator.GetBytes(500));
        gh.AddRelease("v0.5.0", assetNames: ["CommandCenter-0.5.0.apk"]);
        svc.SetToken("ghp_test");
        await svc.CheckAsync(download: true);
        Assert.Equal("0.5.0", svc.AndroidUpdate()!.Version);

        // PC daha sonra 0.6.0'a yükseltildi: MSI içindeki 0.6.0 APK, indirilmiş 0.5.0'ın önüne geçer.
        var bundled = Path.Combine(dir.Path, "bundled.apk");
        var bytes = RandomNumberGenerator.GetBytes(700);
        await File.WriteAllBytesAsync(bundled, bytes);
        var upgraded = new UpdateService(dir.Path, () => "owner/repo", gh, SemVer.Parse("0.6.0")) { BundledApkPath = bundled };
        var info = upgraded.AndroidUpdate()!;
        Assert.Equal("0.6.0", info.Version);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), info.Sha256);
        Assert.Equal(bundled, upgraded.ApkPath);
    }

    [Fact]
    public async Task HashMismatch_IsRejected()
    {
        var (svc, gh, dir) = Make();
        using var _ = dir;
        gh.AddAsset("CommandCenter-0.5.0-x64.msi", RandomNumberGenerator.GetBytes(1000));
        gh.AddRelease("v0.5.0", sumsOverride: new string('a', 64) + "  CommandCenter-0.5.0-x64.msi", assetNames: ["CommandCenter-0.5.0-x64.msi"]);
        svc.SetToken("ghp_test");
        await svc.CheckAsync(download: true);
        Assert.Equal(UpdateState.Error, svc.State);
        Assert.Contains("özeti uyuşmuyor", svc.Error);
        Assert.Null(svc.Prepared);
    }

    [Fact]
    public async Task MissingSums_IsRejected()
    {
        var (svc, gh, dir) = Make();
        using var _ = dir;
        gh.AddAsset("CommandCenter-0.5.0-x64.msi", RandomNumberGenerator.GetBytes(1000));
        gh.AddRelease("v0.5.0", includeSums: false, assetNames: ["CommandCenter-0.5.0-x64.msi"]);
        svc.SetToken("ghp_test");
        await svc.CheckAsync(download: true);
        Assert.Equal(UpdateState.Error, svc.State);
        Assert.Contains("SHA256SUMS", svc.Error);
    }

    [Fact]
    public async Task WrongToken_ExplainsAndUpToDateWhenNothingNewer()
    {
        var (svc, gh, dir) = Make("0.5.0");
        using var _ = dir;
        gh.AddRelease("v0.5.0");
        svc.SetToken("yanlis");
        await svc.CheckAsync(download: true);
        Assert.Equal(UpdateState.Error, svc.State);
        Assert.Contains("token", svc.Error);

        svc.SetToken("ghp_test");
        await svc.CheckAsync(download: true);
        Assert.Equal(UpdateState.UpToDate, svc.State);
    }

    [Fact]
    public void ParsesSumsFile() =>
        Assert.Equal("ab".PadRight(64, '0'), UpdateService.ParseSums("AB".PadRight(64, '0') + "  x.apk\r\n\r\nzz y")["x.apk"]);
}
