using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace CommandCenter.Agent.Controls;

/// <summary>
/// Windows 11 ayarlar satırı: solda ikon kutusu, başlık ve açıklama; sağda denetim (Content).
/// İsteğe bağlı <see cref="Footer"/> satırın altında tam genişlikte gösterilir.
/// Dar pencerede denetim açıklamanın altına iner.
/// Görünüm Themes/Brand.xaml içindeki örtük stilde tanımlıdır.
/// </summary>
public sealed partial class SettingRow : ContentControl
{
    private const double NarrowWidth = 600;
    private ContentPresenter? _trailing;
    private TextBlock? _description;
    private ContentPresenter? _footer;

    public SettingRow()
    {
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Right;
        SizeChanged += (_, e) => Arrange(e.NewSize.Width);
    }

    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(string), typeof(SettingRow), new PropertyMetadata("settings"));

    public string Header { get => (string)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(string), typeof(SettingRow), new PropertyMetadata("", (d, e) =>
            AutomationProperties.SetName((SettingRow)d, e.NewValue as string ?? "")));

    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingRow), new PropertyMetadata("", (d, _) => ((SettingRow)d).UpdateParts()));

    public object? Footer { get => GetValue(FooterProperty); set => SetValue(FooterProperty, value); }
    public static readonly DependencyProperty FooterProperty =
        DependencyProperty.Register(nameof(Footer), typeof(object), typeof(SettingRow), new PropertyMetadata(null, (d, _) => ((SettingRow)d).UpdateParts()));

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _trailing = GetTemplateChild("Trailing") as ContentPresenter;
        _description = GetTemplateChild("DescriptionText") as TextBlock;
        _footer = GetTemplateChild("FooterHost") as ContentPresenter;
        UpdateParts();
        Arrange(ActualWidth);
    }

    private void UpdateParts()
    {
        if (_description is not null) _description.Visibility = string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible;
        if (_footer is not null) _footer.Visibility = Footer is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetHelpText(this, Description ?? "");
    }

    private void Arrange(double width)
    {
        if (_trailing is null || width <= 0) return;
        var narrow = width < NarrowWidth;
        Grid.SetRow(_trailing, narrow ? 1 : 0);
        Grid.SetColumn(_trailing, narrow ? 1 : 2);
        Grid.SetColumnSpan(_trailing, narrow ? 2 : 1);
        _trailing.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _trailing.Margin = narrow ? new Thickness(0, 10, 0, 0) : new Thickness(0);
    }
}
