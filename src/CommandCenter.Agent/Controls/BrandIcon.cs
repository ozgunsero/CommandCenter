using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace CommandCenter.Agent.Controls;

/// <summary>
/// Marka ikon setinden (assets/icons/icons.json) bir ikon. Temaya göre açık/koyu resmini seçer.
/// Dekoratiftir: erişilebilir ad, ikonun yanındaki metinden gelmelidir.
/// </summary>
public sealed partial class BrandIcon : Control
{
    private readonly Image _image = new() { Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
    private readonly ContentPresenter _host = new();

    public BrandIcon()
    {
        _host.Content = _image;
        IsTabStop = false;
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        ActualThemeChanged += (_, _) => Update();
        Loaded += (_, _) => Update();
        Template = (ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Control'><ContentPresenter x:Name='Host' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'/></ControlTemplate>");
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("Host") is ContentPresenter cp) cp.Content = _image;
        Update();
    }

    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(string), typeof(BrandIcon), new PropertyMetadata("", (d, _) => ((BrandIcon)d).Update()));

    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public static readonly DependencyProperty SizeProperty =
        DependencyProperty.Register(nameof(Size), typeof(double), typeof(BrandIcon), new PropertyMetadata(20d, (d, _) => ((BrandIcon)d).Update()));

    private void Update()
    {
        _image.Width = _image.Height = Size;
        Width = Height = Size;
        if (string.IsNullOrEmpty(Icon)) { _image.Source = null; return; }
        _image.Source = Source(Icon, ActualTheme, Size);
    }

    /// <summary>Resim, ekrandaki boyda çözülür; böylece ince çizgiler düzgün küçülür.</summary>
    public static ImageSource Source(string icon, ElementTheme theme, double size) => new BitmapImage
    {
        DecodePixelType = DecodePixelType.Logical,
        DecodePixelWidth = (int)Math.Ceiling(size),
        UriSource = new Uri(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", theme == ElementTheme.Light ? "light" : "dark", icon + ".png")),
    };

    /// <summary>NavigationView vb. IconElement bekleyen yerler için.</summary>
    public static ImageIcon Element(string icon, ElementTheme theme) => new() { Source = Source(icon, theme, 24) };
}
