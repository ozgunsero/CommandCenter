using System.Security.Cryptography;
using CommandCenter.Core.Devices;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Security;

namespace CommandCenter.Core.Pairing;

public sealed record PairingTicket(string Uri, DateTimeOffset ExpiresAt, IReadOnlyList<string> Hosts, int Port);

/// <summary>PC'deki onay diyaloğuna gösterilen bekleyen istek.</summary>
public sealed class PendingPairing
{
    internal PendingPairing(string id, PairRequest req, string verifyCode, string remote, byte[] pubkey)
    {
        Id = id; Request = req; VerifyCode = verifyCode; RemoteAddress = remote; PublicKey = pubkey;
    }

    public string Id { get; }
    public PairRequest Request { get; }
    public string VerifyCode { get; }
    public string RemoteAddress { get; }
    internal byte[] PublicKey { get; }
    internal TaskCompletionSource<IReadOnlyList<string>?> Decision { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

/// <summary>QR eşleştirme penceresi ve onay akışı (02-baglanti-eslestirme.md §3).</summary>
public sealed class PairingManager(DeviceRegistry devices, TimeProvider clock)
{
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromSeconds(120);
    public static readonly TimeSpan ApprovalTimeout = TimeSpan.FromSeconds(60);
    private const int MaxFailuresPerWindow = 5;

    private readonly Lock _gate = new();
    private byte[]? _tokenHash;
    private DateTimeOffset _expiresAt;
    private int _failures;
    private PendingPairing? _pending;

    public bool IsOpen { get { lock (_gate) return _tokenHash is not null && clock.GetUtcNow() < _expiresAt; } }

    /// <summary>Yeni QR üretildiğinde (yenileme dahil).</summary>
    public event Action<PairingTicket?>? TicketChanged;
    /// <summary>Doğrulanmış bir istek PC kullanıcısının onayını bekliyor.</summary>
    public event Action<PendingPairing>? ApprovalRequested;
    public event Action<PendingPairing>? ApprovalFinished;

    public PairingTicket Open(string pcId, string pcName, IReadOnlyList<string> hosts, int port, string certFp)
    {
        var token = RandomNumberGenerator.GetBytes(16);
        PairingTicket ticket;
        lock (_gate)
        {
            _tokenHash = SHA256.HashData(token);
            _expiresAt = clock.GetUtcNow() + TokenLifetime;
            _failures = 0;
            ticket = new PairingTicket(
                PairingUri.Build(pcId, pcName, hosts, port, certFp, Base64Url.Encode(token), _expiresAt),
                _expiresAt, hosts, port);
        }
        TicketChanged?.Invoke(ticket);
        return ticket;
    }

    public void Close()
    {
        lock (_gate) { _tokenHash = null; }
        TicketChanged?.Invoke(null);
    }

    /// <summary>
    /// pair.request'i doğrular, token'ı yakar ve PC kullanıcısının onayını bekler.
    /// Onaylanırsa cihaz kaydedilir ve sonuç döner; aksi halde ProtocolException.
    /// </summary>
    public async Task<(PairResult Result, DeviceRecord Device)> HandleAsync(
        PairRequest req, byte[] serverNonce, byte[] certFp, string pcName, string remote,
        Func<PendingPairing, Task> sendPending, CancellationToken ct)
    {
        PendingPairing pending;
        lock (_gate)
        {
            if (_tokenHash is null || clock.GetUtcNow() >= _expiresAt)
                throw new PairingClosedException();
            if (_pending is not null)
                throw new ProtocolException(ErrorCodes.Conflict, "başka bir eşleştirme onay bekliyor");

            if (!Base64Url.TryDecode(req.PairingToken, out var token) || token.Length != 16 ||
                !CryptographicOperations.FixedTimeEquals(SHA256.HashData(token), _tokenHash))
            {
                Fail();
                throw new ProtocolException(ErrorCodes.Unauthenticated, "geçersiz eşleştirme kodu");
            }

            if (!Base64Url.TryDecode(req.DevicePubkey, out var pubkey) || !DeviceKeys.IsValidP256Spki(pubkey) ||
                !Base64Url.TryDecode(req.Sig, out var sig) ||
                !DeviceKeys.Verify(pubkey, SignaturePayloads.Pair(serverNonce, certFp, token), sig))
            {
                Fail();
                throw new ProtocolException(ErrorCodes.Unauthenticated, "imza doğrulanamadı");
            }

            // Token tek kullanımlık: doğrulanır doğrulanmaz yakılır.
            _tokenHash = null;
            pending = new PendingPairing(Ids.Ulid(), Sanitize(req), VerifyCode.Compute(token, pubkey, certFp), remote, pubkey);
            _pending = pending;
        }
        TicketChanged?.Invoke(null);

        try
        {
            await sendPending(pending);
            ApprovalRequested?.Invoke(pending);
            IReadOnlyList<string>? scopes;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(ApprovalTimeout);
                try { scopes = await pending.Decision.Task.WaitAsync(timeout.Token); }
                catch (OperationCanceledException) { scopes = null; }
            }

            if (scopes is null)
                throw new ProtocolException(ErrorCodes.Unauthenticated, "eşleştirme PC'de onaylanmadı");

            var device = new DeviceRecord
            {
                DeviceId = Ids.DeviceId(),
                Name = pending.Request.DeviceName,
                Model = pending.Request.DeviceModel,
                OsVersion = pending.Request.OsVersion,
                PublicKey = Base64Url.Encode(pending.PublicKey),
                Scopes = scopes.Where(Scopes.IsKnown).Distinct().ToList(),
                PairedAt = clock.GetUtcNow(),
            };
            devices.Add(device);
            return (new PairResult(device.DeviceId, device.Scopes, pcName, []), device);
        }
        finally
        {
            lock (_gate) { if (_pending == pending) _pending = null; }
            ApprovalFinished?.Invoke(pending);
        }
    }

    public void Approve(string pendingId, IReadOnlyList<string> scopes) => Decide(pendingId, scopes);
    public void Reject(string pendingId) => Decide(pendingId, null);

    private void Decide(string pendingId, IReadOnlyList<string>? scopes)
    {
        PendingPairing? p;
        lock (_gate) p = _pending?.Id == pendingId ? _pending : null;
        p?.Decision.TrySetResult(scopes);
    }

    private void Fail()
    {
        if (++_failures >= MaxFailuresPerWindow) _tokenHash = null;
    }

    private static PairRequest Sanitize(PairRequest r) => r with
    {
        DeviceName = Clip(r.DeviceName, 64),
        DeviceModel = Clip(r.DeviceModel, 64),
        OsVersion = r.OsVersion is null ? null : Clip(r.OsVersion, 32),
    };

    private static string Clip(string s, int max)
    {
        var clean = new string(s.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > max ? clean[..max] : clean;
    }
}

public sealed class PairingClosedException() : Exception("eşleştirme penceresi kapalı");

public static class PairingUri
{
    public static string Build(string pcId, string pcName, IReadOnlyList<string> hosts, int port, string fp, string token, DateTimeOffset exp)
    {
        var name = pcName.Length > 32 ? pcName[..32] : pcName;
        return "ccbridge://pair?v=" + ProtocolInfo.Version +
               "&id=" + pcId +
               "&n=" + Uri.EscapeDataString(name) +
               "&h=" + string.Join(",", hosts.Take(4)) +
               "&p=" + port +
               "&fp=" + fp +
               "&t=" + token +
               "&e=" + exp.ToUnixTimeSeconds();
    }

    /// <summary>Yalnızca uç nokta güncelleme QR'ı (token içermez).</summary>
    public static string BuildEndpoint(string pcId, string pcName, IReadOnlyList<string> hosts, int port, string fp) =>
        "ccbridge://endpoint?v=" + ProtocolInfo.Version + "&id=" + pcId + "&n=" + Uri.EscapeDataString(pcName) +
        "&h=" + string.Join(",", hosts.Take(4)) + "&p=" + port + "&fp=" + fp;

    public static IReadOnlyDictionary<string, string> Parse(string uri)
    {
        var q = uri[(uri.IndexOf('?') + 1)..];
        return q.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => p.Length > 1 ? Uri.UnescapeDataString(p[1]) : "");
    }
}
