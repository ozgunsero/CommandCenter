using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommandCenter.Core.Config;
using Microsoft.Win32;

namespace CommandCenter.Agent.Host.Desktop;

/// <summary>Bilgisayarda bulunan, eklenebilecek bir uygulama ya da oyun.</summary>
public sealed record InstalledApp(
    string Key,          // tekilleştirme anahtarı (AppsFolder kimliği, steam:<id>, epic:<ad>)
    string Name,
    string Source,       // "app" | "store" | "steam" | "epic"
    bool IsGame,
    AppEntry Entry)
{
    public string SourceLabel => Source switch { "store" => "Microsoft Store", "steam" => "Steam", "epic" => "Epic Games", _ => "Uygulama" };
}

/// <summary>
/// Yüklü uygulamaları ve oyunları tarar: Windows "Tüm uygulamalar" (shell:AppsFolder; masaüstü + Store),
/// Steam kütüphaneleri ve Epic Games. Sonuçlar doğrudan <see cref="AppEntry"/> olarak eklenebilir.
/// </summary>
public static partial class InstalledApps
{
    private static readonly string[] NoiseWords =
        ["uninstall", "kaldır", "readme", "help", "yardım", "documentation", "release notes", "website", "manual", "license", "setup", "update", "güncelle"];

    public static Task<IReadOnlyList<InstalledApp>> ScanAsync() => RunSta(() =>
    {
        var list = new List<InstalledApp>();
        list.AddRange(ScanSteam());
        list.AddRange(ScanEpic());
        var games = new HashSet<string>(list.Select(a => Normalize(a.Name)));
        foreach (var a in ScanAppsFolder())
            if (!games.Contains(Normalize(a.Name))) list.Add(a);   // Steam/Epic oyunları için launcher kısayolu tekrar listelenmez
        return (IReadOnlyList<InstalledApp>)list
            .GroupBy(a => a.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderByDescending(a => a.IsGame).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    });

    // ── Windows "Tüm uygulamalar" (masaüstü + Store) ──────────────────
    private static IEnumerable<InstalledApp> ScanAppsFolder()
    {
        var result = new List<InstalledApp>();
        var shellType = Type.GetTypeFromProgID("Shell.Application");
        if (shellType is null) return result;
        dynamic? shell = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            dynamic folder = shell!.NameSpace("shell:AppsFolder");
            foreach (dynamic item in folder.Items())
            {
                string name = item.Name;
                string id = item.Path;          // AUMID (Store) ya da bilinen klasör + yol (masaüstü)
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;
                if (NoiseWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))) continue;
                if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;      // web kısayolları
                var isStore = id.Contains('!') && !id.Contains('\\');
                var entry = new AppEntry
                {
                    Id = MakeId(name), Name = name, Kind = "shell", Target = id, Pinned = true,
                };
                result.Add(new InstalledApp("shell:" + id, name, isStore ? "store" : "app", IsXboxGame(id), entry));
            }
        }
        catch (COMException) { }
        finally { if (shell is not null) Marshal.FinalReleaseComObject(shell); }
        return result;
    }

    /// <summary>Xbox / Game Pass oyunları genellikle bu yayıncı önekleriyle gelir; kesin değil, yalnızca sıralama için.</summary>
    private static bool IsXboxGame(string aumid) =>
        aumid.Contains("Microsoft.Gaming", StringComparison.OrdinalIgnoreCase) && !aumid.Contains("GamingApp", StringComparison.OrdinalIgnoreCase);

    // ── Steam ─────────────────────────────────────────────────────────
    private static IEnumerable<InstalledApp> ScanSteam()
    {
        var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                    ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        if (string.IsNullOrEmpty(steam)) yield break;
        steam = steam.Replace('/', '\\');
        var libraries = new List<string> { Path.Combine(steam, "steamapps") };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (Match m in VdfPath().Matches(File.ReadAllText(vdf)))
                libraries.Add(Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"), "steamapps"));

        foreach (var lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
        {
            string[] manifests;
            try { manifests = Directory.GetFiles(lib, "appmanifest_*.acf"); } catch (IOException) { continue; }
            foreach (var acf in manifests)
            {
                string text;
                try { text = File.ReadAllText(acf); } catch (IOException) { continue; }
                var appId = VdfValue(text, "appid");
                var name = VdfValue(text, "name");
                if (appId is null || name is null) continue;
                // Steam araçları (redistributable, Proton, SDK) oyun değildir.
                if (name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Steamworks", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Proton", StringComparison.Ordinal) || appId == "228980") continue;
                var icon = SteamIcon(steam, appId);
                yield return new InstalledApp("steam:" + appId, name, "steam", true, new AppEntry
                {
                    Id = MakeId(name), Name = name, Kind = "url", Target = $"steam://rungameid/{appId}", IconSource = icon, Pinned = true,
                });
            }
        }
    }

    private static string? SteamIcon(string steam, string appId)
    {
        var cache = Path.Combine(steam, "appcache", "librarycache");
        var legacy = Path.Combine(cache, $"{appId}_icon.jpg");
        if (File.Exists(legacy)) return legacy;
        var dir = Path.Combine(cache, appId);
        if (!Directory.Exists(dir)) return null;
        // Yeni yapı: librarycache/<appid>/<sha>.jpg (simge 32x32 civarı küçük dosya)
        return Directory.EnumerateFiles(dir, "*.jpg").Select(f => new FileInfo(f)).Where(f => f.Length < 40_000)
            .OrderBy(f => f.Length).Select(f => f.FullName).FirstOrDefault();
    }

    private static string? VdfValue(string text, string key)
    {
        var m = Regex.Match(text, "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex VdfPath();

    // ── Epic Games ────────────────────────────────────────────────────
    private static IEnumerable<InstalledApp> ScanEpic()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.EnumerateFiles(dir, "*.item"))
        {
            JsonElement root;
            try { root = JsonDocument.Parse(File.ReadAllText(f)).RootElement; } catch (Exception) { continue; }
            string? S(string p) => root.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var name = S("DisplayName"); var app = S("AppName"); var ns = S("CatalogNamespace"); var item = S("CatalogItemId");
            if (name is null || app is null) continue;
            var exe = S("InstallLocation") is { } loc && S("LaunchExecutable") is { } le ? Path.Combine(loc, le) : null;
            var target = ns is not null && item is not null
                ? $"com.epicgames.launcher://apps/{Uri.EscapeDataString(ns)}%3A{Uri.EscapeDataString(item)}%3A{Uri.EscapeDataString(app)}?action=launch&silent=true"
                : $"com.epicgames.launcher://apps/{Uri.EscapeDataString(app)}?action=launch&silent=true";
            yield return new InstalledApp("epic:" + app, name, "epic", true, new AppEntry
            {
                Id = MakeId(name), Name = name, Kind = "url", Target = target, IconSource = exe is not null && File.Exists(exe) ? exe : null, Pinned = true,
            });
        }
    }

    // ── Simgeler ──────────────────────────────────────────────────────
    /// <summary>Windows kabuğundan (Store uygulamaları dahil) saydamlığı korunmuş simge.</summary>
    public static Bitmap? ShellIcon(string parsingName, int size = 64)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(parsingName, 0, ref iid, out var obj) != 0 || obj is not IShellItemImageFactory factory) return null;
        try
        {
            if (factory.GetImage(new SIZE { cx = size, cy = size }, 0x1 /* SIIGBF_BIGGERSIZEOK */ | 0x4 /* SIIGBF_ICONONLY */, out var hbmp) != 0) return null;
            try { return FromHBitmapWithAlpha(hbmp); }
            finally { DeleteObject(hbmp); }
        }
        finally { Marshal.ReleaseComObject(factory); }
    }

    private static Bitmap? FromHBitmapWithAlpha(nint hbmp)
    {
        using var bmp = Image.FromHbitmap(hbmp);
        var w = bmp.Width; var h = bmp.Height;
        var bmpData = new BITMAP();
        if (GetObject(hbmp, Marshal.SizeOf<BITMAP>(), ref bmpData) == 0 || bmpData.bmBits == 0 || bmpData.bmBitsPixel != 32)
            return new Bitmap(bmp);
        // DIB üstten-alta ya da alttan-üste olabilir; 32 bit BGRA, premultiplied.
        var result = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        var data = result.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var stride = bmpData.bmWidthBytes;
            var row = new byte[stride];
            for (var y = 0; y < h; y++)
            {
                var srcY = bmpData.bmHeight > 0 ? h - 1 - y : y;
                Marshal.Copy(bmpData.bmBits + srcY * stride, row, 0, stride);
                Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, Math.Min(stride, data.Stride));
            }
        }
        finally { result.UnlockBits(data); }
        return result;
    }

    // ── Yardımcılar ───────────────────────────────────────────────────
    private static string MakeId(string name)
    {
        var slug = Regex.Replace(name.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", "-").Trim('-');
        if (slug.Length > 24) slug = slug[..24].Trim('-');
        return slug.Length == 0 ? "app" : slug;
    }

    private static string Normalize(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{Nd}]", "");

    private static Task<T> RunSta<T>(Func<T> f)
    {
        var tcs = new TaskCompletionSource<T>();
        var t = new Thread(() => { try { tcs.SetResult(f()); } catch (Exception ex) { tcs.SetException(ex); } });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        return tcs.Task;
    }

    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public nint bmBits; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out nint phbm); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint pbc, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint h);
    [DllImport("gdi32.dll")] private static extern int GetObject(nint h, int size, ref BITMAP obj);
}
