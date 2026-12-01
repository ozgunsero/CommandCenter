using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace CommandCenter.Agent.Controls;

/// <summary>Kod içinden, öğenin gerçek temasına göre Brand.xaml fırçası çözümler.</summary>
public static class ThemeBrushes
{
    public static Brush Get(FrameworkElement element, string key)
    {
        var themeKey = element.ActualTheme == ElementTheme.Light ? "Light" : "Dark";
        foreach (var dict in Application.Current.Resources.MergedDictionaries)
        {
            if (dict.ThemeDictionaries.TryGetValue(themeKey, out var td) && td is ResourceDictionary rd && rd.TryGetValue(key, out var v) && v is Brush b)
                return b;
        }
        return (Brush)Application.Current.Resources[key];
    }

    public static Brush Status(FrameworkElement e, string role) => Get(e, role switch
    {
        "ok" => "StatusOkBrush",
        "active" => "StatusActiveBrush",
        "warn" => "StatusWarnBrush",
        "critical" => "StatusCriticalBrush",
        _ => "StatusNeutralBrush",
    });
}
