using CommandCenter.Core.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace CommandCenter.Agent.Controls;

/// <summary>Bir widget'ın görünümleri. <paramref name="Dragging"/> verilirse kutular telefona sürüklenebilir; bırakınca null ile çağrılır.</summary>
public sealed record LookSource(WidgetType Type, string? Selected, Action<string> Picked, Action<string?>? Dragging = null);

/// <summary>Görünüm seçimi: her grup (örn. Dijital, Analog) kendi başlığı altında, küçük resimli kutularla. Widget listesinde ve ayarlarda aynıdır.</summary>
public sealed partial class LookPicker : StackPanel
{
    private readonly List<GridView> _groups = [];
    private bool _syncing;

    public LookPicker() => Spacing = 4;

    public LookSource? Source { get => (LookSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(LookSource), typeof(LookPicker), new PropertyMetadata(null, (d, _) => ((LookPicker)d).Build()));

    private void Build()
    {
        Children.Clear();
        _groups.Clear();
        if (Source is not { Type.Look: { } option } s) return;
        var choosing = s.Dragging is null;
        foreach (var group in option.Choices.GroupBy(c => c.Group ?? option.Label))
        {
            Children.Add(new TextBlock { Text = group.Key, Style = (Style)Application.Current.Resources["LabelStyle"], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new(0, 4, 0, 0) });
            var view = new GridView
            {
                SelectionMode = choosing ? ListViewSelectionMode.Single : ListViewSelectionMode.None,
                IsItemClickEnabled = !choosing, CanDragItems = !choosing, Margin = new(0, 0, -4, 0),
            };
            // İçinde durduğu liste kaysın; kendi kaydırması yoktur.
            ScrollViewer.SetVerticalScrollMode(view, ScrollMode.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(view, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(view, $"{s.Type.Title} görünümleri: {group.Key}");
            foreach (var c in group) view.Items.Add(Item(s.Type, group.Key, c));
            view.SelectedItem = choosing ? view.Items.FirstOrDefault(i => Look(i) == s.Selected) : null;
            view.ItemClick += (_, e) => { if (Look(e.ClickedItem) is { } look) s.Picked(look); };
            view.SelectionChanged += (_, _) => OnSelected(view, s);
            view.DragItemsStarting += (_, e) =>
            {
                if (Look(e.Items.FirstOrDefault()) is not { } look) { e.Cancel = true; return; }
                s.Dragging?.Invoke(look);
                e.Data.SetText(s.Type.Title);
                e.Data.RequestedOperation = DataPackageOperation.Copy;
            };
            view.DragItemsCompleted += (_, _) => s.Dragging?.Invoke(null);
            _groups.Add(view);
            Children.Add(view);
        }
    }

    /// <summary>Seçim bütün gruplarda tektir ve boş bırakılamaz.</summary>
    private void OnSelected(GridView view, LookSource s)
    {
        if (_syncing || s.Dragging is not null) return;
        _syncing = true;
        try
        {
            if (Look(view.SelectedItem) is { } look)
            {
                foreach (var other in _groups.Where(g => g != view)) other.SelectedItem = null;
                s.Picked(look);
            }
            else if (_groups.All(g => g.SelectedItem is null)) view.SelectedItem = view.Items.FirstOrDefault(i => Look(i) == s.Selected);
        }
        finally { _syncing = false; }
    }

    /// <summary>Seçimde kutunun kendisi, tıklamada içeriği gelir; ad ikisinde de yazar.</summary>
    private static string? Look(object? item) => (item as FrameworkElement)?.Tag as string;

    private static GridViewItem Item(WidgetType type, string group, WidgetChoice c)
    {
        var preview = new LookPreview { Height = 48, HorizontalAlignment = HorizontalAlignment.Center };
        preview.Show(type.Type, c.Value);
        var box = new StackPanel { Width = 88, Spacing = 4, Padding = new(4, 8, 4, 6) };
        box.Children.Add(preview);
        box.Children.Add(new TextBlock { Text = c.Label, FontSize = 12, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var frame = new Border { Child = box, Tag = c.Value, BorderThickness = new(1), CornerRadius = new(4), Style = (Style)Application.Current.Resources["LookBoxStyle"] };
        var item = new GridViewItem { Content = frame, Tag = c.Value, Margin = new(0, 0, 4, 4), Padding = new(0), MinWidth = 0, MinHeight = 0 };
        AutomationProperties.SetName(item, $"{type.Title}, {group}: {c.Label}");
        return item;
    }
}
