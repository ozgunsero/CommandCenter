using System.Reflection;
using System.Security.Cryptography;

namespace CommandCenter.PhoneMirror;

/// <param name="MaxSize">Uzun kenarın üst sınırı (piksel).</param>
/// <param name="BitRate">Bit/sn.</param>
public sealed record MirrorOptions(int MaxSize, int BitRate, int MaxFps = 60)
{
    /// <summary>Kabloda net, Wi-Fi'da akıcı.</summary>
    public static MirrorOptions For(PhoneLink link) => link == PhoneLink.Wifi ? new(1280, 4_000_000) : new(1920, 8_000_000);
}

/// <summary>Uygulamayla gelen, sürümü ve SHA-256 özeti csproj'da sabitlenmiş scrcpy sunucusu (Apache-2.0).</summary>
public static class ScrcpyServer
{
    public static string Version { get; } = Metadata("ScrcpyVersion");
    public static string Sha256 { get; } = Metadata("ScrcpyServerSha256");
    public static string DefaultPath { get; } = Path.Combine(AppContext.BaseDirectory, "scrcpy", "scrcpy-server");

    private static string Metadata(string key) =>
        typeof(ScrcpyServer).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value!;

    /// <summary>Telefona gitmeden önceki son denetim: dosya, derlemede sabitlenen dosyanın aynısı mı?</summary>
    public static async Task VerifyAsync(string path, CancellationToken ct = default)
    {
        string hash;
        try
        {
            await using var f = File.OpenRead(path);
            hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new MirrorException(MirrorFailure.ServerFile, ex.Message, ex); }
        if (hash != Sha256) throw new MirrorException(MirrorFailure.ServerFile, $"SHA-256 {hash}");
    }

    internal static string RemotePath(int scid) => $"/data/local/tmp/commandcenter-mirror-{scid:x8}.jar";
    internal static string SocketName(int scid) => $"localabstract:scrcpy_{scid:x8}";

    /// <summary>Yalnızca görüntü: kontrol ve ses kapalı. Boyut 8'in katına yuvarlanır (H.264 çözücüleri için güvenli).</summary>
    internal static string[] Command(int scid, MirrorOptions o) =>
    [
        "shell", $"CLASSPATH={RemotePath(scid)}", "app_process", "/", "com.genymobile.scrcpy.Server", Version,
        $"scid={scid:x8}", "log_level=info", "tunnel_forward=true", "audio=false", "control=false",
        $"max_size={o.MaxSize}", "min_size_alignment=8", $"video_bit_rate={o.BitRate}", $"max_fps={o.MaxFps}",
    ];
}
