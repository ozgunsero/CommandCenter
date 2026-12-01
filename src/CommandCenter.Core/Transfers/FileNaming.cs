using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CommandCenter.Core.Transfers;

public static partial class FileNameSanitizer
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly char[] Invalid = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>İstemciden gelen adı güvenli tek bir dosya adına çevirir (yol bileşeni içermez).</summary>
    public static string Sanitize(string? name, int maxLength = 120)
    {
        name ??= "";
        // Yalnızca son yol bileşeni (hem / hem \).
        var last = name.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        var sb = new StringBuilder(last.Length);
        foreach (var c in last.Normalize(NormalizationForm.FormC))
        {
            if (char.IsControl(c) || Invalid.Contains(c)) sb.Append('_');
            else sb.Append(c);
        }
        var s = sb.ToString().Trim().TrimEnd('.', ' ');
        s = s.TrimStart('.');
        if (s.Length == 0) s = "dosya";

        var ext = Path.GetExtension(s);
        var stem = Path.GetFileNameWithoutExtension(s);
        if (Reserved.Contains(stem)) stem = "_" + stem;
        if (ext.Length > 16) { stem += ext; ext = ""; }
        var maxStem = Math.Max(1, maxLength - ext.Length);
        if (stem.Length > maxStem) stem = stem[..maxStem];
        return stem + ext;
    }

    public static string Slug(string s, int max = 24)
    {
        var clean = SlugRegex().Replace(Sanitize(s, 64).Replace(' ', '-'), "");
        clean = clean.Trim('-', '_');
        if (clean.Length == 0) clean = "cihaz";
        return clean.Length > max ? clean[..max] : clean;
    }

    [GeneratedRegex(@"[^\p{L}\p{Nd}_\-]")]
    private static partial Regex SlugRegex();
}

public sealed record NamingContext(DateTimeOffset Date, string Device, string OriginalName, string Category);

public static partial class NamingTemplate
{
    /// <summary>
    /// Ad şablonu: {date:FORMAT}, {device}, {stem}, {ext}, {category}.
    /// Klasör şablonu ayrıca: {yyyy}, {MM}, {dd}, %ENV% değişkenleri.
    /// </summary>
    public static string RenderName(string template, NamingContext c)
    {
        var safe = FileNameSanitizer.Sanitize(c.OriginalName);
        var ext = Path.GetExtension(safe).ToLowerInvariant();
        var stem = Path.GetFileNameWithoutExtension(safe);
        var result = TokenRegex().Replace(template, m => m.Groups["name"].Value switch
        {
            "date" => c.Date.ToString(m.Groups["fmt"].Success ? m.Groups["fmt"].Value : "yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture),
            "device" => FileNameSanitizer.Slug(c.Device),
            "stem" => stem,
            "ext" => ext,
            "category" => c.Category,
            _ => m.Value,
        });
        return FileNameSanitizer.Sanitize(result, 160);
    }

    public static string RenderFolder(string template, NamingContext c)
    {
        var s = Environment.ExpandEnvironmentVariables(template);
        s = s.Replace("{yyyy}", c.Date.ToString("yyyy", CultureInfo.InvariantCulture))
             .Replace("{MM}", c.Date.ToString("MM", CultureInfo.InvariantCulture))
             .Replace("{dd}", c.Date.ToString("dd", CultureInfo.InvariantCulture))
             .Replace("{device}", FileNameSanitizer.Slug(c.Device))
             .Replace("{category}", c.Category);
        return Path.GetFullPath(s);
    }

    [GeneratedRegex(@"\{(?<name>[a-z]+)(:(?<fmt>[^}]+))?\}")]
    private static partial Regex TokenRegex();
}
