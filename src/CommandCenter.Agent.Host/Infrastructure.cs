using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Security;

namespace CommandCenter.Agent.Host;

public sealed class AgentPaths(string root)
{
    public static AgentPaths Default() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CommandCenter"));

    public string Root { get; } = root;
    public string Config => Path.Combine(Root, "config.json");
    public string Devices => Path.Combine(Root, "devices.json");
    public string Layout => Path.Combine(Root, "phone-layout.json");
    public string Tls => Path.Combine(Root, "tls.pfx");
    public string Logs => Path.Combine(Root, "logs");
    public string Staging => Path.Combine(Root, "partial");
    public string IconCache => Path.Combine(Root, "icons");
}

/// <summary>Sunucu TLS kimliği: DPAPI (CurrentUser) ile şifrelenmiş PFX (03-guvenlik.md §2).</summary>
public static class IdentityStore
{
    public static X509Certificate2 LoadOrCreate(string path, string pcId)
    {
        if (File.Exists(path))
        {
            try
            {
                var raw = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
                return X509CertificateLoader.LoadPkcs12(raw, null, X509KeyStorageFlags.Exportable);
            }
            catch (CryptographicException)
            {
                File.Move(path, path + ".bad-" + DateTime.UtcNow.Ticks, true);
            }
        }
        return Reset(path, pcId);
    }

    /// <summary>Kimliği sıfırlar: tüm cihazların yeniden eşleşmesi gerekir.</summary>
    public static X509Certificate2 Reset(string path, string pcId)
    {
        var cert = TlsIdentityFactory.Create(pcId);
        var pfx = cert.Export(X509ContentType.Pfx);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, ProtectedData.Protect(pfx, Entropy, DataProtectionScope.CurrentUser));
        return cert;
    }

    private static readonly byte[] Entropy = "ccbridge-tls-v1"u8.ToArray();
}

/// <summary>Denetim günlüğü (logs/audit-YYYY-MM.jsonl). İçerik (pano metni, dosya içeriği) yazılmaz.</summary>
public sealed class AuditLog(string dir)
{
    private readonly Lock _gate = new();
    public event Action<AuditEntry>? Written;

    public void Write(string action, string? deviceId = null, string? detail = null, bool ok = true)
    {
        var e = new AuditEntry(DateTimeOffset.Now, action, deviceId, detail, ok);
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, $"audit-{e.At:yyyy-MM}.jsonl"),
                    JsonSerializer.Serialize(e, ProtocolJson.Options) + "\n");
            }
        }
        catch (IOException) { }
        Written?.Invoke(e);
    }
}

public sealed record AuditEntry(DateTimeOffset At, string Action, string? DeviceId, string? Detail, bool Ok);
