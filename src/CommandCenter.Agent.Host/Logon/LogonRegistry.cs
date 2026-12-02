using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text.Json;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Agent.Host.Logon;

/// <summary>Açılış ekranında telefondan giriş için kayıtlı cihaz (yalnızca açık anahtar; "Kilit açma" izni olanlar).</summary>
public sealed record LogonDevice(string DeviceId, string Name, string PublicKey);

/// <summary>
/// Kullanıcı uygulamasının oturum açma hizmetine bıraktığı kayıt. Şifre içermez: PC kimliği, ağ ayarları ve
/// "Kilit açma" izni olan cihazların açık anahtarları.
/// </summary>
public sealed record LogonRegistration(
    string UserSid, string PcId, string PcName, int Port, bool AllowRemote, IReadOnlyList<string> ExtraCidrs,
    IReadOnlyList<LogonDevice> Devices, DateTimeOffset WrittenAt);

/// <summary>
/// %ProgramData%\CommandCenter\logon\&lt;SID&gt;.json + &lt;SID&gt;.pfx.
/// <list type="bullet">
/// <item>Dosyalar yalnızca SYSTEM ve kullanıcının kendisine açıktır (devralma kapalı ACL); başka yerel kullanıcılar okuyamaz.</item>
/// <item>TLS kimliği, kullanıcı uygulamasınınkiyle aynıdır (telefon aynı parmak izine sabitlenir); hizmet SYSTEM olarak
/// çalıştığından kullanıcının DPAPI anahtarına erişemez, bu yüzden kopya DPAPI LocalMachine ile korunur — okuma izni ACL'dedir.</item>
/// <item>Hizmet, dosyanın sahibinin dosya adındaki kullanıcı olduğunu doğrular: bir kullanıcı başkası adına kayıt bırakamaz.</item>
/// </list>
/// </summary>
public static class LogonRegistry
{
    private static readonly byte[] Entropy = "ccbridge-logon-tls-v1"u8.ToArray();

    public static string Dir { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CommandCenter", "logon");

    /// <summary>Oturum açma hizmetinin portu: ana portun bir eksiği (47820 → 47819). Telefon da böyle hesaplar.</summary>
    public static int PortFor(int mainPort) => mainPort - 1;

    // ── Kullanıcı uygulaması tarafı ────────────────────────────────────
    public static void Write(LogonRegistration reg, X509Certificate2 cert)
    {
        var sid = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("kullanıcı SID'i yok");
        if (reg.UserSid != sid.Value) throw new InvalidOperationException("kayıt başka bir kullanıcı adına yazılamaz");
        Directory.CreateDirectory(Dir);
        var pfx = cert.Export(X509ContentType.Pfx);
        try
        {
            WriteProtected(PfxPath(sid.Value), ProtectedData.Protect(pfx, Entropy, DataProtectionScope.LocalMachine), sid);
        }
        finally { CryptographicOperations.ZeroMemory(pfx); }
        WriteProtected(JsonPath(sid.Value), JsonSerializer.SerializeToUtf8Bytes(reg, ProtocolJson.Pretty), sid);
    }

    public static void Remove(string userSid)
    {
        foreach (var p in new[] { JsonPath(userSid), PfxPath(userSid) })
            try { File.Delete(p); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static bool Exists(string userSid) => File.Exists(JsonPath(userSid)) && File.Exists(PfxPath(userSid));

    /// <summary>Yalnızca SYSTEM + kullanıcı (devralma yok). Önce geçici dosyaya yazılır, sonra yerine taşınır.</summary>
    private static void WriteProtected(string path, byte[] data, SecurityIdentifier user)
    {
        var sec = new FileSecurity();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        var tmp = path + ".tmp";
        using (var fs = new FileInfo(tmp).Create(FileMode.Create, FileSystemRights.Write | FileSystemRights.ReadData, FileShare.None, 4096, FileOptions.None, sec))
            fs.Write(data);
        File.Move(tmp, path, overwrite: true);
    }

    // ── Hizmet tarafı ──────────────────────────────────────────────────
    public sealed record Loaded(LogonRegistration Registration, X509Certificate2 Certificate);

    /// <summary>
    /// Geçerli kayıtların en yenisi. Telefon PC'nin tek bir TLS kimliğine sabitlendiği için açılış ekranında aynı anda tek
    /// kullanıcıya hizmet verilir (birden çok kullanıcı kaydolduysa en son yazan).
    /// </summary>
    public static Loaded? LoadNewest(Action<string>? warn = null)
    {
        if (!Directory.Exists(Dir)) return null;
        Loaded? best = null;
        foreach (var json in Directory.EnumerateFiles(Dir, "S-*.json"))
        {
            var sid = Path.GetFileNameWithoutExtension(json);
            try
            {
                if (!OwnedBy(json, sid) || !OwnedBy(PfxPath(sid), sid)) { warn?.Invoke($"{sid}: dosya sahibi uyuşmuyor, yok sayıldı"); continue; }
                var reg = JsonSerializer.Deserialize<LogonRegistration>(File.ReadAllBytes(json), ProtocolJson.Pretty);
                if (reg is null || reg.UserSid != sid || reg.Devices.Count == 0) continue;
                if (best is not null && best.Registration.WrittenAt >= reg.WrittenAt) continue;
                var raw = ProtectedData.Unprotect(File.ReadAllBytes(PfxPath(sid)), Entropy, DataProtectionScope.LocalMachine);
                try
                {
                    var cert = X509CertificateLoader.LoadPkcs12(raw, null, X509KeyStorageFlags.Exportable);   // SChannel sunucu sertifikası geçici (Ephemeral) anahtarla çalışmaz
                    best?.Certificate.Dispose();
                    best = new Loaded(reg, cert);
                }
                finally { CryptographicOperations.ZeroMemory(raw); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or CryptographicException)
            {
                warn?.Invoke($"{sid}: okunamadı ({e.Message})");
            }
        }
        return best;
    }

    /// <summary>Dosyanın sahibi bu kullanıcı mı (ya da yönetici olarak çalışırken yazıldıysa Administrators).</summary>
    private static bool OwnedBy(string path, string sid)
    {
        var owner = new FileInfo(path).GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        return owner is not null && (owner.Value == sid || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
    }

    private static string JsonPath(string sid) => Path.Combine(Dir, sid + ".json");
    private static string PfxPath(string sid) => Path.Combine(Dir, sid + ".pfx");
}
