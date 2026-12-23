using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace CommandCenter.Agent.Controls;

[Flags]
public enum TileEdge { None = 0, Right = 1, Bottom = 2 }

/// <summary>Bir widget'ın telefon önizlemesindeki görünüşü.</summary>
/// <param name="Look">Türün birden çok görünümü varsa seçili olan; simge yerine onun resmi durur.</param>
public sealed record TileFace(string Icon, string Title, string? Detail, string Type = "", string? Look = null);

/// <summary>Telefon önizlemesindeki bir widget. Sürükleme ve klavye <see cref="PhoneCanvas"/>'ta işlenir.</summary>
public sealed partial class WidgetTile : UserControl
{
    private bool _hasDetail;

    public string WidgetId { get; }
    public bool Resizable { get; private set; }

    public WidgetTile(string id)
    {
        WidgetId = id;
        InitializeComponent();
        AutomationProperties.SetLocalizedControlType(this, "widget");
    }

    public void Show(TileFace face, bool resizable, string name)
    {
        var drawn = Look.Show(face.Type, face.Look);
        Look.Visibility = drawn ? Visibility.Visible : Visibility.Collapsed;
        Face.Visibility = drawn ? Visibility.Collapsed : Visibility.Visible;
        Icon.Icon = face.Icon;
        Title.Text = face.Title;
        Detail.Text = face.Detail ?? "";
        _hasDetail = !string.IsNullOrEmpty(face.Detail);
        Resizable = resizable;
        Handles.Visibility = resizable ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(this, name);
    }

    public bool IsSelected
    {
        get => Ring.Visibility == Visibility.Visible;
        set => Ring.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Boyu verir; yer daraldıkça önce ayrıntı, sonra ad gizlenir.</summary>
    public void Resize(double width, double height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        var row = height < 52;
        Face.Orientation = row ? Orientation.Horizontal : Orientation.Vertical;
        Face.Spacing = row ? 6 : 2;
        Title.Visibility = row && width < 84 ? Visibility.Collapsed : Visibility.Visible;
        Title.MaxWidth = Math.Max(0, width - (row ? 42 : 10));
        Detail.Visibility = _hasDetail && height >= 72 ? Visibility.Visible : Visibility.Collapsed;
        Detail.MaxWidth = Math.Max(0, width - 10);
    }

    public TileEdge EdgeAt(Point p, double reach)
    {
        if (!Resizable) return TileEdge.None;
        return (p.X >= ActualWidth - reach ? TileEdge.Right : 0) | (p.Y >= ActualHeight - reach ? TileEdge.Bottom : 0);
    }

    public void PointAt(TileEdge edge) => ProtectedCursor = InputSystemCursor.Create(edge switch
    {
        TileEdge.Right => InputSystemCursorShape.SizeWestEast,
        TileEdge.Bottom => InputSystemCursorShape.SizeNorthSouth,
        TileEdge.Right | TileEdge.Bottom => InputSystemCursorShape.SizeNorthwestSoutheast,
        _ => InputSystemCursorShape.SizeAll,
    });
}
