using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace CommandCenter.Core.Security;

public sealed record SessionInfo(string SessionId, string DeviceId, DateTimeOffset ExpiresAt);

/// <summary>Kısa ömürlü oturum token'ları (yalnızca bellekte). Token'ın kendisi değil SHA-256 özeti tutulur.</summary>
public sealed class SessionStore(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan CloseGrace = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, SessionInfo> _byHash = new();

    public (string Token, SessionInfo Info) Issue(string sessionId, string deviceId)
    {
        Sweep();
        var token = Ids.Random(32);
        var info = new SessionInfo(sessionId, deviceId, clock.GetUtcNow() + Lifetime);
        _byHash[Hash(token)] = info;
        return (token, info);
    }

    public SessionInfo? Validate(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        if (!_byHash.TryGetValue(Hash(token), out var info)) return null;
        if (info.ExpiresAt <= clock.GetUtcNow()) { _byHash.TryRemove(Hash(token), out _); return null; }
        return info;
    }

    /// <summary>WS kapanınca token'lar <see cref="CloseGrace"/> sonra geçersiz olur.</summary>
    public void EndSession(string sessionId)
    {
        var deadline = clock.GetUtcNow() + CloseGrace;
        foreach (var (k, v) in _byHash)
            if (v.SessionId == sessionId && v.ExpiresAt > deadline)
                _byHash[k] = v with { ExpiresAt = deadline };
    }

    public void RevokeDevice(string deviceId)
    {
        foreach (var (k, v) in _byHash)
            if (v.DeviceId == deviceId) _byHash.TryRemove(k, out _);
    }

    private void Sweep()
    {
        var now = clock.GetUtcNow();
        foreach (var (k, v) in _byHash)
            if (v.ExpiresAt <= now) _byHash.TryRemove(k, out _);
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

/// <summary>Kayan pencere hız sınırlayıcı (IP başına başarısız kimlik doğrulama).</summary>
public sealed class FailureLimiter(TimeProvider clock, int maxFailures, TimeSpan window, TimeSpan block)
{
    private readonly ConcurrentDictionary<string, (Queue<DateTimeOffset> Fails, DateTimeOffset? BlockedUntil)> _state = new();

    public bool IsBlocked(string key, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        if (!_state.TryGetValue(key, out var s) || s.BlockedUntil is not { } until) return false;
        var now = clock.GetUtcNow();
        if (until <= now) { _state.TryRemove(key, out _); return false; }
        retryAfter = until - now;
        return true;
    }

    public void RecordFailure(string key)
    {
        var now = clock.GetUtcNow();
        _state.AddOrUpdate(key,
            _ => (new Queue<DateTimeOffset>([now]), maxFailures <= 1 ? now + block : null),
            (_, s) =>
            {
                lock (s.Fails)
                {
                    s.Fails.Enqueue(now);
                    while (s.Fails.Count > 0 && now - s.Fails.Peek() > window) s.Fails.Dequeue();
                    return s.Fails.Count >= maxFailures ? (s.Fails, now + block) : s;
                }
            });
    }

    public void Reset(string key) => _state.TryRemove(key, out _);
}
