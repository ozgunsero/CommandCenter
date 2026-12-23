using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CommandCenter.Agent.Controls;

/// <summary>Bir widget görünümünün küçük resmi. Yeni görünümün resmi LookPreview.xaml'e "tür.görünüm" adıyla eklenir.</summary>
public sealed partial class LookPreview : UserControl
{
    public LookPreview() => InitializeComponent();

    /// <summary>Resmi gösterir; tanınmayan görünümde false döner (çağıran simgeyi gösterir).</summary>
    public bool Show(string type, string? look)
    {
        var template = look is not null && Resources.TryGetValue($"{type}.{look}", out var t) ? t as DataTemplate : null;
        if (Face.ContentTemplate != template) Face.ContentTemplate = template;
        return template is not null;
    }
}
