using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using CommandCenter.Core.Config;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Agent.Host.Desktop;

/// <summary>
/// İstemciye sunulan uygulama listesi: PC'de elle eklenenler (sabitlenmiş) + isteğe bağlı Başlat menüsü kısayolları.
/// İstemci yalnızca bu listedeki kimlikleri çalıştırabilir.
/// </summary>
public sealed class AppCatalog(Func<AgentConfig> config, string iconCacheDir)
{
    private readonly ConcurrentDictionary<string, string> _iconFiles = new(); // hash → png yolu
    private List<AppEntry> _startMenu = [];
    private DateTimeOffset _scannedAt;

    public IReadOnlyList<AppEntry> All()
    {
        var cfg = config();
        var list = new List<AppEntry>(cfg.Apps);
        if (cfg.IncludeStartMenu)
        {
            if (DateTimeOffset.UtcNow - _scannedAt > TimeSpan.FromMinutes(10)) Rescan();
            var known = new HashSet<string>(list.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
            list.AddRange(_startMenu.Where(a => !known.Contains(a.Name)));
        }
        return list;
    }

    public AppEntry Find(string appId) =>
        All().FirstOrDefault(a => a.Id == appId) ?? throw new ProtocolException(ErrorCodes.NotFound, "uygulama bulunamadı");

    public IReadOnlyList<AppInfo> Describe()
    {
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses()) { try { running.Add(p.ProcessName); } catch (Exception) { } finally { p.Dispose(); } }

        return All().Select(a =>
        {
            var exe = ExecutableOf(a);
            var isRunning = exe is not null && running.Contains(Path.GetFileNameWithoutExtension(exe));
            var icon = IconHash(a);
            return new AppInfo(a.Id, a.Name, a.Kind, icon is null ? null : $"/v1/icons/{icon}.png", isRunning, a.Pinned, a.ArgsProfiles.Keys.ToList());
        })
        .OrderByDescending(a => a.Pinned).ThenByDescending(a => a.Running).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();
    }

    public void Rescan()
    {
        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        };
        var found = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in dirs.Where(Directory.Exists))
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories).ToList(); }
            catch (Exception) { continue; }
            foreach (var lnk in files)
            {
                var name = Path.GetFileNameWithoutExtension(lnk);
                if (Noise(name) || found.ContainsKey(name)) continue;
                var target = ShortcutResolver.TargetOf(lnk);
                if (target is null || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                found[name] = new AppEntry { Id = "sm_" + Hash(lnk)[..12], Name = name, Kind = "lnk", Target = lnk, Pinned = false };
            }
        }
        _startMenu = found.Values.ToList();
        _scannedAt = DateTimeOffset.UtcNow;
    }

    private static bool Noise(string n) =>
        n.Contains("uninstall", StringComparison.OrdinalIgnoreCase) || n.Contains("kaldır", StringComparison.OrdinalIgnoreCase) ||
        n.Contains("readme", StringComparison.OrdinalIgnoreCase) || n.Contains("help", StringComparison.OrdinalIgnoreCase);

    public static string? ExecutableOf(AppEntry a) => a.Kind switch
    {
        "exe" => a.Target,
        "lnk" => ShortcutResolver.TargetOf(a.Target),
        _ => null,
    };

    // ── Simgeler ──────────────────────────────────────────────────────
    private string? IconHash(AppEntry a)
    {
        string key;
        Func<Bitmap?> render;
        if (a.IconSource is { } src && File.Exists(src))
        {
            key = src;
            render = () => LoadIconFile(src);
        }
        else if (a.Kind is "uwp" or "shell")
        {
            key = "shell:" + a.Target;
            render = () => InstalledApps.ShellIcon(@"shell:AppsFolder\" + a.Target, 64);
        }
        else if (a.Kind is "exe" or "lnk")
        {
            var source = a.Kind == "lnk" ? (ShortcutResolver.TargetOf(a.Target) ?? a.Target) : a.Target;
            if (!File.Exists(source)) return null;
            key = source;
            render = () => LoadIconFile(source);
        }
        else return null;

        var hash = Hash(key)[..16];
        if (_iconFiles.ContainsKey(hash)) return hash;
        try
        {
            Directory.CreateDirectory(iconCacheDir);
            var png = Path.Combine(iconCacheDir, hash + ".png");
            if (!File.Exists(png))
            {
                using var bmp = render();
                if (bmp is null) return null;
                bmp.Save(png, ImageFormat.Png);
            }
            _iconFiles[hash] = png;
            return hash;
        }
        catch (Exception) { return null; }
    }

    private static Bitmap? LoadIconFile(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".jpg" or ".jpeg" or ".png" or ".bmp")
        {
            using var img = Image.FromFile(path);
            var b = new Bitmap(64, 64);
            using (var g = Graphics.FromImage(b)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(img, 0, 0, 64, 64); }
            return b;
        }
        // exe/dll/ico/lnk: kabuktan büyük simge, olmazsa ilişkili simge
        var shell = InstalledApps.ShellIcon(path, 64);
        if (shell is not null) return shell;
        using var icon = Icon.ExtractAssociatedIcon(path);
        return icon?.ToBitmap();
    }

    /// <summary>Arayüz için: verilen kayıt için PNG simge yolu (önbellekten).</summary>
    public string? IconFileFor(AppEntry a) => IconHash(a) is { } h ? IconPath(h) : null;

    public string? IconPath(string hash) => _iconFiles.TryGetValue(hash, out var p) && File.Exists(p) ? p : null;

    private static string Hash(string s) => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(s.ToLowerInvariant())));
}
