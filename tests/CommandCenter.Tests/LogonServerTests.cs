using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Principal;
using CommandCenter.Agent.Host;
using CommandCenter.Agent.Host.Desktop;
using CommandCenter.Agent.Host.Logon;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Security;

namespace CommandCenter.Tests;

/// <summary>Açılış ekranı sunucusu: yalnızca kayıtlı ("Kilit açma" izinli) cihaz, yalnızca session.unlock.</summary>
public class LogonServerTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cc-logon-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa _phone = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly ECDsa _stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private LogonServer _server = null!;
    private RemoteUnlock _unlock = null!;
    private string _fp = "";
    private int _port;

    public async Task InitializeAsync()
    {
        var cert = TlsIdentityFactory.Create("PCTEST");
        _fp = Base64Url.Encode(TlsIdentityFactory.SpkiSha256(cert));
        var reg = new LogonRegistration(WindowsIdentity.GetCurrent().User!.Value, "PCTEST", "TEST-PC", 47820, false, [],
            [new LogonDevice("d_phone", "Telefon", Base64Url.Encode(_phone.ExportSubjectPublicKeyInfo()))], DateTimeOffset.UtcNow);
        _unlock = new RemoteUnlock(() => true, session: 9999, assumeLocked: () => true);
        _server = new LogonServer(new LogonRegistry.Loaded(reg, cert), _unlock, new AuditLog(_dir));
        _port = FreePort();
        await _server.StartAsync(_port);
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        await _unlock.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private async Task<(TestClient Client, Envelope Res)> AuthAsync(ECDsa key, string deviceId)
    {
        var c = new TestClient(_fp);
        await c.ConnectAsync(_port);
        var nonce = RandomNumberGenerator.GetBytes(32);
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var sig = key.SignData(SignaturePayloads.Auth(c.ServerNonce, nonce, c.PinnedFp, deviceId, ts), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var res = await c.RequestAsync(Ops.AuthResponse, new AuthResponse(deviceId, Base64Url.Encode(nonce), ts, Base64Url.Encode(sig), ProtocolInfo.Version));
        return (c, res);
    }

    [Fact]
    public async Task RegisteredDeviceAuthenticatesWithUnlockScopeOnly()
    {
        var (c, res) = await AuthAsync(_phone, "d_phone");
        await using var _ = c;
        Assert.Contains(LogonServer.Cap, c.Hello!.Caps);
        Assert.Equal("PCTEST", c.Hello.PcId);
        Assert.Equal(Envelope.Response, res.T);
        var ready = res.Body<SessionReady>();
        Assert.Equal([Scopes.Unlock], ready.Scopes);

        // Kilit açma dışındaki her şey reddedilir.
        var other = await c.RequestAsync(Ops.AppsList, new Empty());
        Assert.Equal(Envelope.Error, other.T);
        Assert.Equal(ErrorCodes.Unsupported, other.Body<ErrorBody>().Code);
    }

    [Fact]
    public async Task UnknownDeviceIsRejected()
    {
        var (c, res) = await AuthAsync(_stranger, "d_stranger");
        await using var _ = c;
        Assert.Equal(Envelope.Error, res.T);
        Assert.Equal(ErrorCodes.Unauthenticated, res.Body<ErrorBody>().Code);
    }

    [Fact]
    public async Task StolenDeviceIdWithWrongKeyIsRejected()
    {
        var (c, res) = await AuthAsync(_stranger, "d_phone");
        await using var _ = c;
        Assert.Equal(Envelope.Error, res.T);
        Assert.Equal(ErrorCodes.Unauthenticated, res.Body<ErrorBody>().Code);
    }

    [Fact]
    public async Task RequestsBeforeAuthAreRejected()
    {
        await using var c = new TestClient(_fp);
        await c.ConnectAsync(_port);
        var res = await c.RequestAsync(Ops.SessionUnlock, new SessionUnlockReq("x"));
        Assert.Equal(Envelope.Error, res.T);
        Assert.Equal(ErrorCodes.Unauthenticated, res.Body<ErrorBody>().Code);
    }

    [Fact]
    public async Task RegistrationRoundTripsAndRejectsForeignOwner()
    {
        var old = LogonRegistry.Dir;
        LogonRegistry.Dir = Path.Combine(_dir, "reg");
        try
        {
            var sid = WindowsIdentity.GetCurrent().User!.Value;
            using var cert = TlsIdentityFactory.Create("PCREG");
            LogonRegistry.Write(new LogonRegistration(sid, "PCREG", "REG-PC", 47820, true, ["10.9.0.0/16"],
                [new LogonDevice("d1", "Tel", "AAAA")], DateTimeOffset.UtcNow), cert);
            var loaded = LogonRegistry.LoadNewest();
            Assert.NotNull(loaded);
            Assert.Equal("PCREG", loaded.Registration.PcId);
            Assert.Equal(TlsIdentityFactory.SpkiSha256(cert), TlsIdentityFactory.SpkiSha256(loaded.Certificate));

            // Kayıttan yüklenen sertifikayla gerçek TLS: SChannel geçici anahtarlı sertifikayı reddettiği için bu önemli.
            await using (var u = new RemoteUnlock(() => true, session: 9998, assumeLocked: () => true))
            await using (var srv = new LogonServer(loaded, u, new AuditLog(_dir)))
            {
                var port = FreePort();
                await srv.StartAsync(port);
                await using var c = new TestClient(Base64Url.Encode(TlsIdentityFactory.SpkiSha256(cert)));
                await c.ConnectAsync(port);
                Assert.Equal("PCREG", c.Hello!.PcId);
            }

            // Başka bir kullanıcı adına (dosya adı farklı SID) bırakılan kayıt kabul edilmez.
            File.Copy(Path.Combine(LogonRegistry.Dir, sid + ".json"), Path.Combine(LogonRegistry.Dir, "S-1-5-21-1-2-3-1001.json"));
            File.Copy(Path.Combine(LogonRegistry.Dir, sid + ".pfx"), Path.Combine(LogonRegistry.Dir, "S-1-5-21-1-2-3-1001.pfx"));
            var warnings = new List<string>();
            LogonRegistry.Remove(sid);
            Assert.Null(LogonRegistry.LoadNewest(warnings.Add));
            Assert.NotEmpty(warnings);
        }
        finally { LogonRegistry.Dir = old; }
    }
}
