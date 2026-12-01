using System.Text.Json;
using CommandCenter.Core.Config;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Core.Devices;

public sealed record DeviceRecord
{
    public required string DeviceId { get; init; }
    public required string Name { get; init; }
    public required string Model { get; init; }
    public string? OsVersion { get; init; }
    /// <summary>EC P-256 SubjectPublicKeyInfo, base64url.</summary>
    public required string PublicKey { get; init; }
    public required IReadOnlyList<string> Scopes { get; init; }
    public DateTimeOffset PairedAt { get; init; }
    public DateTimeOffset? LastSeenAt { get; init; }
    public string? LastTransport { get; init; }
    public bool Revoked { get; init; }

    public bool Has(string scope) => !Revoked && Scopes.Contains(scope);
}

/// <summary>Eşleşmiş cihazlar (devices.json). Gizli veri içermez; yalnızca açık anahtarlar.</summary>
public sealed class DeviceRegistry
{
    private readonly string _path;
    private readonly Lock _gate = new();
    private Dictionary<string, DeviceRecord> _devices = [];

    public event Action? Changed;
    /// <summary>Bir cihaz iptal edildiğinde veya kapsamları değiştiğinde (açık oturumlar güncellenir).</summary>
    public event Action<DeviceRecord>? DeviceUpdated;

    public DeviceRegistry(string path)
    {
        _path = path;
        if (File.Exists(path))
        {
            var list = JsonSerializer.Deserialize<List<DeviceRecord>>(File.ReadAllText(path), ProtocolJson.Pretty) ?? [];
            _devices = list.ToDictionary(d => d.DeviceId);
        }
    }

    public IReadOnlyList<DeviceRecord> All
    {
        get { lock (_gate) return _devices.Values.Where(d => !d.Revoked).OrderByDescending(d => d.LastSeenAt ?? d.PairedAt).ToList(); }
    }

    public DeviceRecord? Get(string deviceId)
    {
        lock (_gate) return _devices.GetValueOrDefault(deviceId);
    }

    public void Add(DeviceRecord record)
    {
        lock (_gate)
        {
            _devices[record.DeviceId] = record;
            SaveLocked();
        }
        Changed?.Invoke();
    }

    public void Touch(string deviceId, string transport) =>
        Mutate(deviceId, d => d with { LastSeenAt = DateTimeOffset.UtcNow, LastTransport = transport }, notifyUpdate: false);

    public void SetScopes(string deviceId, IEnumerable<string> scopes) =>
        Mutate(deviceId, d => d with { Scopes = scopes.Where(Scopes_.IsKnown).Distinct().ToList() }, notifyUpdate: true);

    public void Revoke(string deviceId) => Mutate(deviceId, d => d with { Revoked = true, Scopes = [] }, notifyUpdate: true);

    public void Rename(string deviceId, string name) => Mutate(deviceId, d => d with { Name = name }, notifyUpdate: false);

    private void Mutate(string id, Func<DeviceRecord, DeviceRecord> f, bool notifyUpdate)
    {
        DeviceRecord updated;
        lock (_gate)
        {
            if (!_devices.TryGetValue(id, out var cur)) return;
            updated = f(cur);
            _devices[id] = updated;
            SaveLocked();
        }
        Changed?.Invoke();
        if (notifyUpdate) DeviceUpdated?.Invoke(updated);
    }

    private void SaveLocked() =>
        AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(_devices.Values.ToList(), ProtocolJson.Pretty));

    private static class Scopes_
    {
        public static bool IsKnown(string s) => Protocol.Scopes.IsKnown(s);
    }
}
