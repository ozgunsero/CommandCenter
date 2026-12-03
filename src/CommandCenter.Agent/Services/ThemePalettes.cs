using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace CommandCenter.Agent.Services;

/// <summary>
/// Renk temaları: her birinin açık (gündüz) ve koyu (gece) çeşidi var; açık/koyu seçimi ayrıdır.
/// Android'deki Palettes (ui/theme/Theme.kt) ile aynı değerler. Durum renkleri (iyi/uyarı/kritik) temadan bağımsızdır.
/// </summary>
public static class ThemePalettes
{
    public sealed record Palette(string Id, string Name, Color LightPrimary, Color LightAccent, Color DarkPrimary, Color DarkAccent);

    public static readonly IReadOnlyList<Palette> All =
    [
        new("brand", "CommandCenter", Hex("#1A66D2"), Hex("#D9650B"), Hex("#5B9BFF"), Hex("#FF9A3D")),
        new("ocean", "Okyanus", Hex("#0B7285"), Hex("#B45309"), Hex("#3BC9DB"), Hex("#FBBF24")),
        new("forest", "Orman", Hex("#2B7A3D"), Hex("#9A5B00"), Hex("#6FCF7F"), Hex("#F2B24C")),
        new("sunset", "Gün batımı", Hex("#B83250"), Hex("#C05A00"), Hex("#FF7A93"), Hex("#FDBA74")),
        new("lavender", "Lavanta", Hex("#6D3FD0"), Hex("#C0267A"), Hex("#B39DFF"), Hex("#F48FC1")),
        new("graphite", "Grafit", Hex("#3A4656"), Hex("#0A6FA8"), Hex("#C3CCD8"), Hex("#4FC3F7")),
    ];

    public static Palette Of(string? id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    /// <summary>Temayı uygulama kaynaklarına yazar ve pencereyi yeniden çizer.</summary>
    public static void Apply(Window window, string? paletteId, string theme)
    {
        var p = Of(paletteId);
        foreach (var dict in ThemeDictionaryHosts(Application.Current.Resources))
        {
            if (dict.ThemeDictionaries.TryGetValue("Light", out var l) && l is ResourceDictionary light) Write(light, p.LightPrimary, Hex("#FFFFFF"));
            if (dict.ThemeDictionaries.TryGetValue("Dark", out var d) && d is ResourceDictionary dark) Write(dark, p.DarkPrimary, Hex("#202020"));
        }
        // ThemeResource bağlamaları yalnızca tema değişince yeniden çözülür: kısa bir gidip gelme yeterli.
        if (window.Content is FrameworkElement root)
        {
            var target = theme switch { "light" => ElementTheme.Light, "dark" => ElementTheme.Dark, _ => ElementTheme.Default };
            var actual = root.ActualTheme;
            root.RequestedTheme = actual == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
            root.RequestedTheme = target;
        }
    }

    private static void Write(ResourceDictionary d, Color primary, Color surface)
    {
        d["SystemAccentColor"] = primary;
        d["SystemAccentColorLight1"] = Mix(primary, Colors.White, 0.15);
        d["SystemAccentColorLight2"] = Mix(primary, Colors.White, 0.30);
        d["SystemAccentColorLight3"] = Mix(primary, Colors.White, 0.45);
        d["SystemAccentColorDark1"] = Mix(primary, Colors.Black, 0.15);
        d["SystemAccentColorDark2"] = Mix(primary, Colors.Black, 0.30);
        d["SystemAccentColorDark3"] = Mix(primary, Colors.Black, 0.45);
        // Fırçaların rengi yerinde değişir; onları kullanan öğeler hemen güncellenir.
        SetBrush(d, "StatusActiveBrush", primary);
        SetBrush(d, "StatusActiveBackgroundBrush", Mix(surface, primary, 0.12));
        SetBrush(d, "ChartLineBrush", primary);
        SetBrush(d, "ChartFillBrush", primary);
    }

    private static void SetBrush(ResourceDictionary d, string key, Color c)
    {
        if (d.TryGetValue(key, out var v) && v is SolidColorBrush b) b.Color = c;
        else d[key] = new SolidColorBrush(c);
    }

    private static IEnumerable<ResourceDictionary> ThemeDictionaryHosts(ResourceDictionary root)
    {
        if (root.ThemeDictionaries.ContainsKey("Light")) yield return root;
        foreach (var m in root.MergedDictionaries)
            foreach (var d in ThemeDictionaryHosts(m))
                yield return d;
    }

    private static class Colors
    {
        public static readonly Color White = Color.FromArgb(255, 255, 255, 255);
        public static readonly Color Black = Color.FromArgb(255, 0, 0, 0);
    }

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    public static Color Hex(string hex)
    {
        var h = hex.TrimStart('#');
        return Color.FromArgb(255, Convert.ToByte(h[..2], 16), Convert.ToByte(h[2..4], 16), Convert.ToByte(h[4..6], 16));
    }
}

/// <summary>Makro kartı renkleri: temadan bağımsız sabit tonlar ("Mavi" her temada mavi). Android'deki MacroColors ile aynı.</summary>
public static class MacroColors
{
    public static readonly (string Role, string Label)[] Roles =
        [("neutral", "Nötr"), ("active", "Mavi"), ("ok", "Yeşil"), ("warn", "Turuncu"), ("critical", "Kırmızı"), ("purple", "Mor")];

    public static Color? Of(string role, bool dark) => role switch
    {
        "active" => ThemePalettes.Hex(dark ? "#5B9BFF" : "#1A66D2"),
        "ok" => ThemePalettes.Hex(dark ? "#4CC26B" : "#1E8E3E"),
        "warn" => ThemePalettes.Hex(dark ? "#FF9A3D" : "#D9650B"),
        "critical" => ThemePalettes.Hex(dark ? "#FF6B6B" : "#C62828"),
        "purple" => ThemePalettes.Hex(dark ? "#B39DFF" : "#6D3FD0"),
        _ => null,
    };
}
