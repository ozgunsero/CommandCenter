using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace CommandCenter.Agent.Controls;

/// <summary>Durum rozeti: renk + şekil + metin (durum yalnızca renkle anlatılmaz).</summary>
public sealed partial class StatusBadge : Grid
{
    private readonly Ellipse _dot = new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _text = new() { Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private string _role = "neutral";

    public StatusBadge()
    {
        ColumnSpacing = 6;
        ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        ColumnDefinitions.Add(new());
        SetColumn(_text, 1);
        Children.Add(_dot);
        Children.Add(_text);
        ActualThemeChanged += (_, _) => _dot.Fill = ThemeBrushes.Status(this, _role);
        Loaded += (_, _) => _dot.Fill = ThemeBrushes.Status(this, _role);
    }

    public void Set(string role, string text)
    {
        _role = role;
        _text.Text = text;
        _dot.Fill = ThemeBrushes.Status(this, role);
    }
}

/// <summary>Telemetri kartı: ikon + başlık + durum, büyük değer, ikincil satır ve çizgi grafik.</summary>
public sealed partial class MetricTile : UserControl
{
    private readonly Border _card = new();
    private readonly TextBlock _value = new() { Style = (Style)Application.Current.Resources["MetricValueStyle"] };
    private readonly TextBlock _unit = new() { Style = (Style)Application.Current.Resources["LabelStyle"], VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _secondary = new() { Style = (Style)Application.Current.Resources["LabelStyle"], TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StatusBadge _badge = new();
    public Sparkline Chart { get; } = new();

    public MetricTile(string icon, string title)
    {
        _card.Style = (Style)Application.Current.Resources["CardStyle"];
        MinWidth = 220;
        Content = _card;
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var ic = new BrandIcon { Icon = icon, Size = 20 };
        var t = new TextBlock { Text = title, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(t, 1);
        Grid.SetColumn(_badge, 2);
        header.Children.Add(ic); header.Children.Add(t); header.Children.Add(_badge);

        var valueRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        valueRow.Children.Add(_value);
        valueRow.Children.Add(_unit);

        var root = new StackPanel { Spacing = 2 };
        root.Children.Add(header);
        root.Children.Add(valueRow);
        root.Children.Add(_secondary);
        Chart.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(Chart);
        _card.Child = root;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, title);
    }

    public void Update(string value, string unit, string secondary, string role, string status)
    {
        _value.Text = value;
        _unit.Text = unit;
        _secondary.Text = secondary;
        _badge.Set(role, status);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(this, $"{value} {unit}, {secondary}, {status}");
    }
}

public static class Ui
{
    public static TextBlock Label(string text) => new() { Text = text, Style = (Style)Application.Current.Resources["LabelStyle"], TextWrapping = TextWrapping.Wrap };
    public static TextBlock Body(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    public static TextBlock Strong(string text) => new() { Text = text, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextTrimming = TextTrimming.CharacterEllipsis };

    public static Border Card(UIElement child) => new() { Style = (Style)Application.Current.Resources["CardStyle"], Child = child };

    /// <summary>Liste satırı: ikon, başlık/alt satır, sağda içerik.</summary>
    public static Grid Row(string? icon, string title, string? subtitle, UIElement? trailing = null) =>
        RowWithLead(icon is null ? null : new BrandIcon { Icon = icon, Size = 20, VerticalAlignment = VerticalAlignment.Center }, title, subtitle, trailing);

    /// <summary>Başında özel bir öğe (ör. renkli şerit + simge) olan satır.</summary>
    public static Grid RowWithLead(UIElement? lead, string title, string? subtitle, UIElement? trailing = null)
    {
        var g = new Grid { ColumnSpacing = 12, MinHeight = 44, Padding = new Thickness(0, 6, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (lead is not null) g.Children.Add(lead);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Strong(title));
        if (!string.IsNullOrEmpty(subtitle)) text.Children.Add(new TextBlock { Text = subtitle, Style = (Style)Application.Current.Resources["LabelStyle"], TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(text, 1);
        g.Children.Add(text);
        if (trailing is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(fe, 2);
            g.Children.Add(fe);
        }
        return g;
    }

    public static Rectangle Divider() => new() { Height = 1, Fill = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"], HorizontalAlignment = HorizontalAlignment.Stretch };

    public static StackPanel List(IEnumerable<UIElement> rows)
    {
        var sp = new StackPanel();
        var first = true;
        foreach (var r in rows)
        {
            if (!first) sp.Children.Add(Divider());
            sp.Children.Add(r);
            first = false;
        }
        return sp;
    }

    public static Button IconButton(string glyph, string label, RoutedEventHandler click)
    {
        var b = new Button { Content = new FontIcon { Glyph = glyph, FontSize = 14 }, MinWidth = 36, MinHeight = 32, Padding = new Thickness(8, 4, 8, 4) };
        ToolTipService.SetToolTip(b, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, label);
        b.Click += click;
        return b;
    }

    public static async Task<bool> ConfirmAsync(XamlRoot root, string title, string body, string primary, bool destructive = true)
    {
        var d = new ContentDialog
        {
            XamlRoot = root, Title = title, Content = Body(body),
            PrimaryButtonText = primary, CloseButtonText = "Vazgeç",
            DefaultButton = destructive ? ContentDialogButton.Close : ContentDialogButton.Primary,
        };
        return await d.ShowAsync() == ContentDialogResult.Primary;
    }

    public static async Task InfoAsync(XamlRoot root, string title, string body)
    {
        await new ContentDialog { XamlRoot = root, Title = title, Content = Body(body), CloseButtonText = "Tamam" }.ShowAsync();
    }
}
