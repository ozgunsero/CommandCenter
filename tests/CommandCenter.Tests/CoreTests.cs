using System.Net;
using System.Security.Cryptography;
using CommandCenter.Core.Alerts;
using CommandCenter.Core.Config;
using CommandCenter.Core.Devices;
using CommandCenter.Core.Net;
using CommandCenter.Core.Pairing;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Security;
using CommandCenter.Core.Transfers;
using Microsoft.Extensions.Time.Testing;

namespace CommandCenter.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cc-test-" + Guid.NewGuid().ToString("N")[..8]);
    public TempDir() => Directory.CreateDirectory(Path);
    public string Sub(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}

public class EnvelopeTests
{
    [Fact]
    public void RoundTrip_UsesSnakeCaseAndKeepsTelemetryNulls()
    {
        var env = Envelope.Evt(Ops.TelemetryFrame, new TelemetryFrame { SubId = "tm1", Seq = 3, Cpu = new CpuMetrics { Load = 12.5 } });
        var json = env.ToJson();
        Assert.Contains("\"sub_id\":\"tm1\"", json);
        Assert.Contains("\"temp\":null", json);   // okunamayan değer null olarak gider
        Assert.DoesNotContain("\"id\":", json.Replace("\"sub_id\"", ""));    // olaylarda id yok
        var back = Envelope.Parse(json).Body<TelemetryFrame>();
        Assert.Equal(12.5, back.Cpu!.Load);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"t\":\"req\",\"op\":\"ping\"}")]          // id eksik
    [InlineData("{\"t\":\"zzz\",\"id\":1,\"op\":\"ping\"}")]  // tür geçersiz
    [InlineData("not json")]
    public void Parse_RejectsInvalid(string json) =>
        Assert.Equal(ErrorCodes.BadRequest, Assert.Throws<ProtocolException>(() => Envelope.Parse(json)).Code);
}

public class CryptoTests
{
    [Fact]
    public void VerifyCode_IsSixDigitsAndDeterministic()
    {
        var a = VerifyCode.Compute([1, 2, 3], [4, 5], [6]);
        Assert.Matches("^[0-9]{6}$", a);
        Assert.Equal(a, VerifyCode.Compute([1, 2, 3], [4, 5], [6]));
        Assert.NotEqual(a, VerifyCode.Compute([1, 2, 3], [4, 5], [7]));
    }

    [Fact]
    public void DeviceKeys_AcceptDerAndP1363_RejectTampered()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spki = key.ExportSubjectPublicKeyInfo();
        var payload = "hello"u8.ToArray();
        var der = key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var raw = key.SignData(payload, HashAlgorithmName.SHA256);
        Assert.True(DeviceKeys.Verify(spki, payload, der));
        Assert.True(DeviceKeys.Verify(spki, payload, raw));
        Assert.False(DeviceKeys.Verify(spki, "hellO"u8.ToArray(), der));
    }

    [Fact]
    public void TlsIdentity_FingerprintIsStable43Chars()
    {
        using var cert = TlsIdentityFactory.Create("TESTPC");
        var fp = TlsIdentityFactory.Fingerprint(cert);
        Assert.Equal(43, fp.Length);
        Assert.Equal(fp, TlsIdentityFactory.Fingerprint(cert));
        Assert.True(cert.HasPrivateKey);
    }

    [Fact]
    public void Ids_HaveExpectedShapes()
    {
        Assert.Matches("^[A-Z2-7]{16}$", Ids.PcId());
        Assert.Matches("^d_[0-9A-HJKMNP-TV-Z]{26}$", Ids.DeviceId());
    }
}

public class PairingTests
{
    [Fact]
    public async Task FullFlow_ApprovesOnce_AndBurnsToken()
    {
        using var dir = new TempDir();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var devices = new DeviceRegistry(dir.Sub("devices.json"));
        var pm = new PairingManager(devices, clock);
        var fp = RandomNumberGenerator.GetBytes(32);
        var ticket = pm.Open("PCID", "PC", ["192.168.1.2"], 47820, Base64Url.Encode(fp));
        var token = Base64Url.Decode(PairingUri.Parse(ticket.Uri)["t"]);

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var nonce = RandomNumberGenerator.GetBytes(32);
        var req = new PairRequest(Base64Url.Encode(token), Base64Url.Encode(key.ExportSubjectPublicKeyInfo()), "Pixel", "Pixel 9", "16",
            Base64Url.Encode(key.SignData(SignaturePayloads.Pair(nonce, fp, token), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)));

        string? shownCode = null;
        pm.ApprovalRequested += p => pm.Approve(p.Id, [Scopes.TelemetryRead, "bogus.scope"]);
        var (result, device) = await pm.HandleAsync(req, nonce, fp, "PC", "1.2.3.4", p => { shownCode = p.VerifyCode; return Task.CompletedTask; }, default);

        Assert.Matches("^[0-9]{6}$", shownCode!);
        Assert.Equal([Scopes.TelemetryRead], result.Scopes);         // bilinmeyen kapsam elendi
        Assert.NotNull(devices.Get(device.DeviceId));
        Assert.False(pm.IsOpen);                                      // token yakıldı
        await Assert.ThrowsAsync<PairingClosedException>(() =>
            pm.HandleAsync(req, nonce, fp, "PC", "1.2.3.4", _ => Task.CompletedTask, default));
    }

    [Fact]
    public async Task ExpiredWindow_IsClosed()
    {
        using var dir = new TempDir();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var pm = new PairingManager(new DeviceRegistry(dir.Sub("d.json")), clock);
        pm.Open("PCID", "PC", [], 1, "x");
        clock.Advance(TimeSpan.FromSeconds(121));
        var req = new PairRequest("AAAAAAAAAAAAAAAAAAAAAA", "", "a", "b", null, "");
        await Assert.ThrowsAsync<PairingClosedException>(() => pm.HandleAsync(req, [], [], "PC", "x", _ => Task.CompletedTask, default));
    }

    [Fact]
    public async Task WrongToken_FailsAndFiveFailuresCloseWindow()
    {
        using var dir = new TempDir();
        var pm = new PairingManager(new DeviceRegistry(dir.Sub("d.json")), TimeProvider.System);
        pm.Open("PCID", "PC", [], 1, "x");
        var req = new PairRequest(Base64Url.Encode(new byte[16]), "", "a", "b", null, "");
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<ProtocolException>(() => pm.HandleAsync(req, [], [], "PC", "x", _ => Task.CompletedTask, default));
        Assert.False(pm.IsOpen);
    }
}

public class AlertEngineTests
{
    private static Dictionary<string, double?> M(double? temp) => new() { ["cpu.temp"] = temp };

    [Fact]
    public void RequiresDuration_AndUsesHysteresis()
    {
        var t0 = DateTimeOffset.UtcNow;
        var e = new AlertEngine([new AlertRule { RuleId = "r", Metric = "cpu.temp", Op = ">", Value = 85, ForMs = 10_000, ClearBelow = 80 }]);

        Assert.Empty(e.Evaluate(M(90), t0));
        Assert.Empty(e.Evaluate(M(90), t0.AddSeconds(5)));
        Assert.IsType<AlertRaisedEvent>(Assert.Single(e.Evaluate(M(91), t0.AddSeconds(10))));
        Assert.Empty(e.Evaluate(M(82), t0.AddSeconds(11)));   // eşiğin altında ama clear_below üstünde
        Assert.Empty(e.Evaluate(M(null), t0.AddSeconds(12))); // okunamayan değer uyarıyı kapatmaz
        Assert.Single(e.Active);
        Assert.IsType<AlertClearedEvent>(Assert.Single(e.Evaluate(M(79), t0.AddSeconds(13))));
        Assert.Empty(e.Active);
    }

    [Fact]
    public void Spike_DoesNotRaise()
    {
        var t0 = DateTimeOffset.UtcNow;
        var e = new AlertEngine([new AlertRule { RuleId = "r", Metric = "cpu.temp", Op = ">", Value = 85, ForMs = 3000 }]);
        e.Evaluate(M(99), t0);
        Assert.Empty(e.Evaluate(M(60), t0.AddSeconds(1)));
        Assert.Empty(e.Evaluate(M(99), t0.AddSeconds(2)));
        Assert.Empty(e.Evaluate(M(99), t0.AddSeconds(4)));
    }

    [Fact]
    public void Flatten_ProducesPathsAndGpuShortcut()
    {
        var m = MetricPaths.Flatten(new TelemetryFrame
        {
            Ram = new RamMetrics { UsedMb = 8000, TotalMb = 16000 },
            Gpu = [new GpuMetrics { Id = "gpu0", Temp = 60 }, new GpuMetrics { Id = "gpu1", Temp = 70 }],
            Disk = [new DiskMetrics { Id = "C:", UsedPct = 50 }],
        });
        Assert.Equal(50, m["ram.used_pct"]);
        Assert.Equal(70, m["gpu.temp"]);
        Assert.Equal(60, m["gpu[gpu0].temp"]);
        Assert.Equal(50, m["disk[C:].used_pct"]);
        Assert.True(MetricPaths.IsValid("disk[C:].used_pct"));
        Assert.False(MetricPaths.IsValid("rm -rf.x"));
    }
}

public class FileNamingTests
{
    [Theory]
    [InlineData("../../Windows/System32/evil.dll", "evil.dll")]
    [InlineData(@"C:\x\y\photo.jpg", "photo.jpg")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("a:b*c?.png", "a_b_c_.png")]
    [InlineData("...", "dosya")]
    [InlineData("rapor.pdf:stream", "rapor.pdf_stream")]
    public void Sanitize_StripsPathsAndReservedNames(string input, string expected) =>
        Assert.Equal(expected, FileNameSanitizer.Sanitize(input));

    [Fact]
    public void Template_RendersDateDeviceStem()
    {
        var ctx = new NamingContext(new DateTimeOffset(2026, 12, 1, 9, 30, 12, TimeSpan.Zero), "Özgün'ün Pixel 9", "IMG_1.JPG", "image");
        Assert.Equal("2026-12-01_093012_Özgünün-Pixel-9_IMG_1.jpg",
            NamingTemplate.RenderName("{date:yyyy-MM-dd_HHmmss}_{device}_{stem}{ext}", ctx));
    }
}

public class TransferManagerTests
{
    private static (TransferManager M, TempDir Dir, List<string> Motw) Make()
    {
        var dir = new TempDir();
        var motw = new List<string>();
        var settings = new TransferSettings();
        foreach (var k in settings.Folders.Keys.ToList()) settings.Folders[k] = dir.Sub("out") + @"\{category}";
        return (new TransferManager(dir.Sub("staging"), () => settings, TimeProvider.System, motw.Add), dir, motw);
    }

    [Fact]
    public async Task ChunkedUpload_ResumesAfterRestart_AndVerifiesHash()
    {
        var (m, dir, motw) = Make();
        using var _ = dir;
        var data = RandomNumberGenerator.GetBytes(300_000);
        var req = new TransferCreate("ref-1", "../IMG 1.jpg", data.Length, "image/jpeg",
            Base64Url.Encode(SHA256.HashData(data)), "image", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), "camera");

        var t = m.Create(req, "d1", "Pixel", out var existing);
        Assert.False(existing);
        Assert.Equal(100_000, await m.AppendAsync(t.TransferId, "d1", 0, new MemoryStream(data, 0, 100_000), 100_000, default));

        // Yanlış ofset → 409 ve doğru ofset
        var ex = await Assert.ThrowsAsync<TransferException>(() => m.AppendAsync(t.TransferId, "d1", 0, new MemoryStream(data), null, default));
        Assert.Equal(409, ex.Status);
        Assert.Equal(100_000, ex.Offset);

        // Başka cihaz göremez
        Assert.Equal(404, Assert.Throws<TransferException>(() => m.Get(t.TransferId, "d2")).Status);

        // "Yeniden başlatma": yeni yönetici aynı staging klasöründen yükler; aynı client_ref idempotent.
        var settings = new TransferSettings();
        foreach (var k in settings.Folders.Keys.ToList()) settings.Folders[k] = dir.Sub("out") + @"\{category}";
        var m2 = new TransferManager(dir.Sub("staging"), () => settings, TimeProvider.System, motw.Add);
        var again = m2.Create(req, "d1", "Pixel", out existing);
        Assert.True(existing);
        Assert.Equal(100_000, again.Offset);

        await m2.AppendAsync(t.TransferId, "d1", 100_000, new MemoryStream(data, 100_000, 200_000), 200_000, default);
        var saved = await m2.CompleteAsync(t.TransferId, "d1", default);

        Assert.Equal(dir.Sub(@"out\image"), Path.GetDirectoryName(saved.FullPath));
        Assert.StartsWith("2026-01-02_", saved.SavedName);
        Assert.EndsWith("_Pixel_IMG 1.jpg", saved.SavedName);
        Assert.Equal(data, await File.ReadAllBytesAsync(saved.FullPath));
        Assert.Single(motw);
        Assert.Empty(Directory.GetFiles(dir.Sub("staging")));
    }

    [Fact]
    public async Task HashMismatch_Rejects_AndOverflowIsBlocked()
    {
        var (m, dir, _) = Make();
        using var _d = dir;
        var t = m.Create(new TransferCreate("r", "a.bin", 10, null, Base64Url.Encode(new byte[32]), "other", null, null), "d", "D", out _);
        await Assert.ThrowsAsync<TransferException>(() => m.AppendAsync(t.TransferId, "d", 0, new MemoryStream(new byte[11]), null, default));
        await m.AppendAsync(t.TransferId, "d", 0, new MemoryStream(new byte[10]), 10, default);
        Assert.Equal(422, (await Assert.ThrowsAsync<TransferException>(() => m.CompleteAsync(t.TransferId, "d", default))).Status);
    }

    [Fact]
    public void CollidingNames_GetSuffix()
    {
        var (m, dir, _) = Make();
        using var _d = dir;
        var a = m.Create(new TransferCreate("a", "x.txt", 0, null, null, "document", DateTimeOffset.UnixEpoch, null), "d", "D", out _);
        var b = m.Create(new TransferCreate("b", "x.txt", 0, null, null, "document", DateTimeOffset.UnixEpoch, null), "d", "D", out _);
        var s1 = m.CompleteAsync(a.TransferId, "d", default).Result;
        var s2 = m.CompleteAsync(b.TransferId, "d", default).Result;
        Assert.NotEqual(s1.FullPath, s2.FullPath);
        Assert.EndsWith("_2.txt", s2.SavedName);
    }
}

public class AddressFilterTests
{
    [Theory]
    [InlineData("127.0.0.1", false, true)]
    [InlineData("192.168.1.20", false, true)]
    [InlineData("10.1.2.3", false, true)]
    [InlineData("172.20.0.1", false, true)]
    [InlineData("172.32.0.1", false, false)]
    [InlineData("8.8.8.8", false, false)]
    [InlineData("100.92.14.7", false, false)]
    [InlineData("100.92.14.7", true, true)]
    [InlineData("::ffff:192.168.0.5", false, true)]
    public void Allows_PrivateRanges_AndCgnatOnlyWhenRemote(string ip, bool remote, bool allowed) =>
        Assert.Equal(allowed, new AddressFilter(remote, []).IsAllowed(IPAddress.Parse(ip)));

    [Fact]
    public void ExtraCidr_RequiresRemote()
    {
        Assert.False(new AddressFilter(false, ["203.0.113.0/24"]).IsAllowed(IPAddress.Parse("203.0.113.9")));
        Assert.True(new AddressFilter(true, ["203.0.113.0/24"]).IsAllowed(IPAddress.Parse("203.0.113.9")));
    }
}

/// <summary>Android (Kotlin) tarafıyla aynı test vektörleri — android/app/src/test/.../CrossPlatformVectorsTest.kt.</summary>
public class CrossPlatformVectorTests
{
    private static readonly byte[] Token = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
    private static readonly byte[] Pub = Enumerable.Repeat((byte)4, 65).ToArray();
    private static readonly byte[] Fp = Enumerable.Repeat((byte)0xAA, 32).ToArray();
    private static readonly byte[] ServerNonce = Enumerable.Repeat((byte)1, 32).ToArray();
    private static readonly byte[] ClientNonce = Enumerable.Repeat((byte)2, 32).ToArray();

    [Fact] public void VerifyCode_Vector() => Assert.Equal("995431", VerifyCode.Compute(Token, Pub, Fp));

    [Fact]
    public void AuthPayload_Vector() => Assert.Equal("13fb13c8250b84db8b6fad69879418c4e974687d174a99efcc4ed7ed7486c664",
        Convert.ToHexStringLower(SHA256.HashData(SignaturePayloads.Auth(ServerNonce, ClientNonce, Fp, "d_TEST", 1764590400123))));

    [Fact]
    public void PairPayload_Vector() => Assert.Equal("0c3a4a3b64d030bf46b78e287f377fd9f8336502c3c04497773d343271b4ce74",
        Convert.ToHexStringLower(SHA256.HashData(SignaturePayloads.Pair(ServerNonce, Fp, Token))));
}
