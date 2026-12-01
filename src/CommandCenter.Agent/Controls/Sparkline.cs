using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace CommandCenter.Agent.Controls;

/// <summary>
/// Hafif çizgi grafik: tek çizgi, %10 dolgu, isteğe bağlı turuncu kesikli eşik çizgisi.
/// Değer yalnızca renkle anlatılmaz; karta ait metin her zaman güncel değeri gösterir.
/// </summary>
public sealed partial class Sparkline : Canvas
{
    private readonly Polyline _line = new() { StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
    private readonly Polygon _fill = new();
    private readonly Line _threshold = new() { StrokeThickness = 1, StrokeDashArray = [3, 3], Visibility = Visibility.Collapsed };
    private IReadOnlyList<double?> _values = [];

    public Sparkline()
    {
        Height = 36;
        Children.Add(_fill);
        Children.Add(_threshold);
        Children.Add(_line);
        SizeChanged += (_, _) => Redraw();
        ActualThemeChanged += (_, _) => ApplyBrushes();
        Loaded += (_, _) => ApplyBrushes();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
    }

    public double Maximum { get; set; } = 100;
    public double? Threshold { get; set; }

    public void SetValues(IReadOnlyList<double?> values)
    {
        _values = values;
        Redraw();
    }

    private void ApplyBrushes()
    {
        _line.Stroke = ThemeBrushes.Get(this, "ChartLineBrush");
        _fill.Fill = ThemeBrushes.Get(this, "ChartFillBrush");
        _threshold.Stroke = ThemeBrushes.Get(this, "StatusWarnBrush");
        Redraw();
    }

    private void Redraw()
    {
        var w = ActualWidth; var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var max = Math.Max(Maximum, _values.Where(v => v is not null).Select(v => v!.Value).DefaultIfEmpty(0).Max());
        const int capacity = 60;
        var step = w / (capacity - 1);
        var start = Math.Max(0, _values.Count - capacity);
        var pts = new PointCollection();
        for (var i = start; i < _values.Count; i++)
        {
            if (_values[i] is not { } v) continue;
            pts.Add(new Point((i - start) * step, h - 1 - (Math.Clamp(v, 0, max) / max) * (h - 2)));
        }
        _line.Points = pts;
        var fill = new PointCollection();
        if (pts.Count > 1)
        {
            fill.Add(new Point(pts[0].X, h));
            foreach (var p in pts) fill.Add(p);
            fill.Add(new Point(pts[^1].X, h));
        }
        _fill.Points = fill;

        if (Threshold is { } t && t < max)
        {
            var y = h - 1 - t / max * (h - 2);
            (_threshold.X1, _threshold.X2, _threshold.Y1, _threshold.Y2) = (0, w, y, y);
            _threshold.Visibility = Visibility.Visible;
        }
        else _threshold.Visibility = Visibility.Collapsed;
    }
}
