using CommandCenter.Core.Layout;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using VirtualKey = Windows.System.VirtualKey;
using Windows.UI.Core;

namespace CommandCenter.Agent.Controls;

/// <summary>
/// Telefonun küçültülmüş görünümü: widget'lar burada sürüklenip boyutlandırılır. Belgeyi kendisi saklamaz;
/// biten her işlem <see cref="Committed"/> ile yeni sayfayı bildirir. Yer bulma kuralları <see cref="LayoutRules"/>'tadır.
/// </summary>
public sealed partial class PhoneCanvas : UserControl
{
    // Ölçüler dp: 366×800'lük bir telefonda uygulamanın kendi yerleşimi.
    private sealed record Frame(double W, double H, Rect Header, Rect Grid, Rect Nav);
    private static readonly Frame Tall = new(366, 800, new(16, 28, 334, 46), new(12, 78, 342, 656), new(0, 736, 366, 56));
    private static readonly Frame Wide = new(800, 366, new(82, 22, 696, 48), new(76, 74, 712, 280), new(0, 22, 65, 332));
    private const double Gap = 4;
    private const double DragStart = 4;

    private sealed class Gesture
    {
        public required string Id;
        public required TileEdge Edge;
        public required Point Start;
        public required CellRect From;
        public required CellRect To;
        public LayoutPage? Next;
        public bool Active;
    }

    private readonly Dictionary<string, WidgetTile> _tiles = [];
    private readonly bool _animate = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
    private LayoutPage _page = new("", "", "window", []);
    private IReadOnlyList<LayoutPage> _pages = [];
    private PageGrid _grid;
    private double _scale = 1;
    private Gesture? _gesture;
    private CellRect? _hoverAt;
    private (LayoutPage Page, string Id)? _hover;

    public PhoneCanvas()
    {
        InitializeComponent();
        KeyDown += OnKeyDown;
    }

    public Func<LayoutWidget, TileFace> Describe { get; set; } = w => new("apps", w.Type, null);
    public string? SelectedId { get; private set; }

    /// <summary>Listeden sürüklenen widget türü ve seçenekleri; sürükleme bitince null.</summary>
    public (WidgetType Type, IReadOnlyDictionary<string, string>? Options)? Dragging { get; set; }

    /// <summary>Seçilen widget; null = sayfa.</summary>
    public event Action<string?>? Selected;
    public event Action<LayoutPage>? Committed;
    public event Action<string>? RemoveRequested;
    public event Action<string>? PageRequested;
    /// <summary>Bırakılmak istenen yere sığıyor mu (sürüklerken).</summary>
    public event Action<bool>? FitChanged;

    private Frame F => _grid == PageGrid.Portrait ? Tall : Wide;
    private double CellW => F.Grid.Width / _grid.Cols() * _scale;
    private double CellH => F.Grid.Height / _grid.Rows() * _scale;
    public double PhoneHeight => F.H * _scale + 4;
    internal Size CellSize => new(CellW, CellH);

    public void Show(IReadOnlyList<LayoutPage> pages, LayoutPage page, PageGrid grid, string? selected, string pcName)
    {
        CancelGesture();
        if (page.Id != _page.Id || grid != _grid)   // başka sayfanın widget'ları yerlerinden kayarak gelmesin
        {
            foreach (var t in _tiles.Values) Surface.Children.Remove(t);
            _tiles.Clear();
        }
        (_pages, _page, _grid, SelectedId) = (pages, page, grid, selected);
        PcName.Text = pcName;
        Draw();
    }

    /// <summary>Verilen alana sığan en büyük ölçek; yazılar okunur kalsın diye alt sınırı vardır.</summary>
    public void Fit(double maxWidth, double maxHeight)
    {
        // En küçük boy yalnızca yüksekliğe uygulanır (sayfa kayar); genişlikte taşan bölüme ulaşılamazdı.
        var s = Math.Min(Math.Clamp((maxHeight - 4) / F.H, _grid == PageGrid.Portrait ? 0.56 : 0.5, 1.1), Math.Max((maxWidth - 4) / F.W, 0.2));
        if (Math.Abs(s - _scale) < 0.001) return;
        _scale = s;
        Draw();
    }

    private void Draw()
    {
        Stage.Width = F.W * _scale;
        Stage.Height = F.H * _scale;
        Put(Header, F.Header);
        // Dar pencerede küçülen önizlemede üst bilgi kendi satırına sığsın.
        var small = F.Header.Height * _scale < 22;
        PcName.FontSize = PowerText.FontSize = small ? 9 : 12;
        PowerPill.Padding = small ? new(6, 0, 6, 1) : new(10, 2, 10, 3);
        Put(Cells, F.Grid);
        Put(Surface, F.Grid);
        Put(NavBar, F.Nav);
        DrawCells();
        DrawNav();
        DrawTiles(_page);
        EmptyHint.Visibility = _page.Widgets.All(w => w.Rect(_grid) is null) ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Width = Math.Min(200, F.Grid.Width * _scale - 24);
        Canvas.SetLeft(EmptyHint, (F.Grid.X + F.Grid.Width / 2) * _scale - EmptyHint.Width / 2);
        Canvas.SetTop(EmptyHint, (F.Grid.Y + F.Grid.Height / 2) * _scale - 24);
    }

    private void Put(FrameworkElement e, Rect r)
    {
        Canvas.SetLeft(e, r.X * _scale);
        Canvas.SetTop(e, r.Y * _scale);
        e.Width = r.Width * _scale;
        e.Height = r.Height * _scale;
    }

    private void DrawCells()
    {
        var count = _grid.Cols() * _grid.Rows();
        while (Cells.Children.Count < count) Cells.Children.Add(new Rectangle { Style = (Style)Resources["CellStyle"] });
        for (var i = 0; i < count; i++)
        {
            var c = (Rectangle)Cells.Children[i];
            Canvas.SetLeft(c, i % _grid.Cols() * CellW + Gap / 2);
            Canvas.SetTop(c, i / _grid.Cols() * CellH + Gap / 2);
            c.Width = Math.Max(1, CellW - Gap);
            c.Height = Math.Max(1, CellH - Gap);
        }
    }

    private void DrawNav()
    {
        NavBar.Children.Clear();
        var tall = _grid == PageGrid.Portrait;
        double length = tall ? F.Nav.Width : F.Nav.Height, all = tall ? 72 : 56, room = length - all;
        var size = NavExtent(room, _pages.Count, tall ? 56 : 52, tall ? double.MaxValue : 72);
        // Telefondaki gibi: sığmayan sayfalarda çubuk, açık olan ortada kalacak kadar kaymış durur.
        var index = _pages.ToList().FindIndex(p => p.Id == _page.Id);
        var shift = Math.Clamp(size * index - (room - size) / 2, 0, Math.Max(0, size * _pages.Count - room));
        for (var i = 0; i < _pages.Count; i++)
        {
            var p = _pages[i];
            if (size * i - shift + size <= 0 || size * i - shift >= room) continue;
            var item = NavItem(p.Icon, p.Title, i == index, size * i - shift, size);
            if (i != index) item.Tapped += (_, _) => PageRequested?.Invoke(p.Id);
        }
        NavItem("pages", "Tümü", false, room, all, "NavAllStyle");
        NavBar.Clip = new Microsoft.UI.Xaml.Media.RectangleGeometry { Rect = new(0, 0, F.Nav.Width * _scale, F.Nav.Height * _scale) };

        Border NavItem(string icon, string title, bool on, double at, double extent, string style = "NavItemStyle")
        {
            var glyph = Math.Clamp(28 * _scale, 12, 20);
            var item = new Border
            {
                Width = (tall ? extent : F.Nav.Width) * _scale, Height = (tall ? F.Nav.Height : extent) * _scale,
                Style = (Style)Resources[style],
                Child = new Border { Style = (Style)Resources[on ? "NavPillOnStyle" : "NavPillStyle"], Padding = new(glyph * 0.4, 2, glyph * 0.4, 2), Child = new BrandIcon { Icon = icon, Size = glyph } },
            };
            ToolTipService.SetToolTip(item, title);
            Canvas.SetLeft(item, tall ? at * _scale : 0);
            Canvas.SetTop(item, tall ? 0 : at * _scale);
            NavBar.Children.Add(item);
            return item;
        }
    }

    /// <summary>Telefondaki <c>navExtent</c> ile aynı kural (Shell.kt): sığıyorsa eşit paylaşım, sığmıyorsa son ikon yarım görünür.</summary>
    private static double NavExtent(double room, int count, double min, double max) =>
        count * min <= room ? Math.Min(room / count, max) : room / (Math.Max(1, (int)(room / min - 0.5)) + 0.5);

    // ── Widget'lar ────────────────────────────────────────────────────
    private void DrawTiles(LayoutPage page, string? skip = null)
    {
        foreach (var id in _tiles.Keys.Where(id => page.Widgets.FirstOrDefault(w => w.Id == id)?.Rect(_grid) is null).ToList())
        {
            Surface.Children.Remove(_tiles[id]);
            _tiles.Remove(id);
        }
        foreach (var w in page.Widgets)
        {
            if (w.Rect(_grid) is not { } r) continue;
            if (!_tiles.TryGetValue(w.Id, out var tile))
            {
                if (w.Id == _hover?.Id) continue;   // henüz bırakılmadı: yerini yalnızca hedef çerçevesi gösterir
                tile = Create(w.Id);
            }
            var face = Describe(w);
            tile.Show(face, WidgetTypes.Find(w.Type) is not null,
                $"{face.Title}{(face.Detail is null ? "" : ", " + face.Detail)}. {r.W} sütun, {r.H} satır; {r.X + 1}. sütun, {r.Y + 1}. satır");
            tile.IsSelected = w.Id == SelectedId;
            tile.TabIndex = r.Y * 100 + r.X;
            if (w.Id != skip) Place(tile, r);
        }
    }

    private void Place(FrameworkElement e, CellRect r)
    {
        Canvas.SetLeft(e, r.X * CellW + Gap / 2);
        Canvas.SetTop(e, r.Y * CellH + Gap / 2);
        var (w, h) = (r.W * CellW - Gap, r.H * CellH - Gap);
        if (e is WidgetTile t) t.Resize(w, h);
        else { e.Width = Math.Max(1, w); e.Height = Math.Max(1, h); }
    }

    private WidgetTile Create(string id)
    {
        var tile = new WidgetTile(id);
        tile.PointerPressed += OnTilePressed;
        tile.PointerMoved += OnTileMoved;
        tile.PointerReleased += (_, e) => { EndGesture(); tile.ReleasePointerCapture(e.Pointer); };
        tile.PointerCaptureLost += (_, _) => CancelGesture();
        tile.GotFocus += (_, _) => { if (_gesture is null) Select(id); };
        // İlk yerleşim animasyonsuzdur; sonraki yer değişimleri kayarak olur.
        if (_animate) tile.Loaded += (_, _) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => Slide(tile, true));
        _tiles[id] = tile;
        Surface.Children.Add(tile);
        return tile;
    }

    private void Slide(WidgetTile tile, bool on)
    {
        if (!_animate) return;
        var visual = ElementCompositionPreview.GetElementVisual(tile);
        visual.ImplicitAnimations = null;
        if (!on) return;
        var c = visual.Compositor;
        var move = c.CreateVector3KeyFrameAnimation();
        move.Target = nameof(Visual.Offset);
        move.InsertExpressionKeyFrame(1, "this.FinalValue");
        move.Duration = TimeSpan.FromMilliseconds(150);
        var set = c.CreateImplicitAnimationCollection();
        set[nameof(Visual.Offset)] = move;
        visual.ImplicitAnimations = set;
    }

    public void Select(string? id)
    {
        if (id == SelectedId) return;
        SelectedId = id;
        foreach (var t in _tiles.Values) t.IsSelected = t.WidgetId == id;
        Selected?.Invoke(id);
    }

    public void FocusWidget(string id)
    {
        if (_tiles.TryGetValue(id, out var t)) t.Focus(FocusState.Programmatic);
    }

    // ── Fare, dokunma, kalem ──────────────────────────────────────────
    private static double Reach(PointerRoutedEventArgs e) => e.Pointer.PointerDeviceType == PointerDeviceType.Touch ? 20 : 10;

    private void OnSurfacePressed(object sender, PointerRoutedEventArgs e) => Select(null);

    private void OnTilePressed(object sender, PointerRoutedEventArgs e)
    {
        var tile = (WidgetTile)sender;
        e.Handled = true;
        if (!e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed || _gesture is not null) return;
        tile.Focus(FocusState.Pointer);
        Select(tile.WidgetId);
        if (tile.CapturePointer(e.Pointer)) BeginGesture(tile.WidgetId, tile.EdgeAt(e.GetCurrentPoint(tile).Position, Reach(e)), e.GetCurrentPoint(Surface).Position);
    }

    private void OnTileMoved(object sender, PointerRoutedEventArgs e)
    {
        var tile = (WidgetTile)sender;
        if (_gesture is null) tile.PointAt(tile.EdgeAt(e.GetCurrentPoint(tile).Position, Reach(e)));
        else if (_gesture.Id == tile.WidgetId) MoveGesture(e.GetCurrentPoint(Surface).Position);
    }

    internal void BeginGesture(string id, TileEdge edge, Point at)
    {
        if (_page.Widgets.FirstOrDefault(w => w.Id == id)?.Rect(_grid) is not { } r) return;
        _gesture = new Gesture { Id = id, Edge = edge, Start = at, From = r, To = r };
    }

    internal void MoveGesture(Point at)
    {
        if (_gesture is not { } g || !_tiles.TryGetValue(g.Id, out var tile)) return;
        var (dx, dy) = (at.X - g.Start.X, at.Y - g.Start.Y);
        if (!g.Active)
        {
            if (Math.Abs(dx) < DragStart && Math.Abs(dy) < DragStart) return;
            g.Active = true;
            Slide(tile, false);
            Canvas.SetZIndex(tile, 2);
            tile.Opacity = 0.9;
        }
        var min = WidgetTypes.Find(_page.Widgets.First(w => w.Id == g.Id).Type)?.Min ?? new(g.From.W, g.From.H);
        var (left, top, width, height) = (g.From.X * CellW, g.From.Y * CellH, g.From.W * CellW, g.From.H * CellH);
        CellRect to;
        if (g.Edge == TileEdge.None)
        {
            left = Math.Clamp(left + dx, 0, _grid.Cols() * CellW - width);
            top = Math.Clamp(top + dy, 0, _grid.Rows() * CellH - height);
            to = g.From with { X = (int)Math.Round(left / CellW), Y = (int)Math.Round(top / CellH) };
        }
        else
        {
            if (g.Edge.HasFlag(TileEdge.Right)) width = Math.Clamp(width + dx, Math.Min(min.W, g.From.W) * CellW, (_grid.Cols() - g.From.X) * CellW);
            if (g.Edge.HasFlag(TileEdge.Bottom)) height = Math.Clamp(height + dy, Math.Min(min.H, g.From.H) * CellH, (_grid.Rows() - g.From.Y) * CellH);
            to = g.From with { W = (int)Math.Round(width / CellW), H = (int)Math.Round(height / CellH) };
        }
        Canvas.SetLeft(tile, left + Gap / 2);
        Canvas.SetTop(tile, top + Gap / 2);
        tile.Resize(width - Gap, height - Gap);

        if (to == g.To && Target.Visibility == Visibility.Visible) return;
        g.To = to;
        g.Next = to == g.From ? _page : LayoutRules.Arrange(_page, _grid, g.Id, to);
        DrawTiles(g.Next ?? _page, skip: g.Id);
        ShowTarget(to, g.Next is not null);
    }

    internal void EndGesture()
    {
        if (_gesture is not { } g) return;
        Release(g);
        if (g.Active && g.Next is { } next && g.To != g.From) Committed?.Invoke(next);
        else DrawTiles(_page);
    }

    private void CancelGesture()
    {
        if (_gesture is not { } g) return;
        Release(g);
        DrawTiles(_page);
    }

    private void Release(Gesture g)
    {
        _gesture = null;
        HideTarget();
        if (!g.Active || !_tiles.TryGetValue(g.Id, out var tile)) return;
        tile.Opacity = 1;
        Canvas.SetZIndex(tile, 0);
        Slide(tile, true);
    }

    private void ShowTarget(CellRect r, bool fits)
    {
        Place(Target, r);
        Target.Style = (Style)Resources[fits ? "TargetStyle" : "BlockedStyle"];
        BlockedMark.Visibility = fits ? Visibility.Collapsed : Visibility.Visible;
        Target.Visibility = Visibility.Visible;
        Canvas.SetZIndex(Target, 1);
        FitChanged?.Invoke(fits);
    }

    private void HideTarget()
    {
        if (Target.Visibility == Visibility.Collapsed) return;
        Target.Visibility = Visibility.Collapsed;
        FitChanged?.Invoke(true);
    }

    // ── Listeden bırakma ──────────────────────────────────────────────
    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (Dragging is null) return;
        e.AcceptedOperation = Hover(e.GetPosition(Surface)) ? DataPackageOperation.Copy : DataPackageOperation.None;
        e.DragUIOverride.IsCaptionVisible = false;
        e.DragUIOverride.IsGlyphVisible = false;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => EndHover();

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (Dragging is null) return;
        e.Handled = true;
        Hover(e.GetPosition(Surface));
        DropHovered();
    }

    /// <summary>Türü imlecin altına yerleştirmeyi dener; önce olağan boyuyla, sığmazsa en küçük boyuyla.</summary>
    internal bool Hover(Point at)
    {
        if (Dragging is not { } d) return false;
        CellRect Under(CellSize s) => LayoutRules.Centered(_grid, s, at.X / CellW, at.Y / CellH);
        var want = Under(d.Type.Size.For(_grid));
        if (want == _hoverAt) return _hover is not null;
        _hoverAt = want;
        _hover = LayoutRules.Add(_page, d.Type, _grid, want, d.Options) ?? LayoutRules.Add(_page, d.Type, _grid, Under(d.Type.Min), d.Options);
        DrawTiles(_hover?.Page ?? _page);
        ShowTarget(_hover is { } h ? h.Page.Widgets.First(w => w.Id == h.Id).Rect(_grid)! : want, _hover is not null);
        EmptyHint.Visibility = Visibility.Collapsed;
        return _hover is not null;
    }

    internal void DropHovered()
    {
        var added = _hover;
        ClearHover();
        if (added is not { } a) { Draw(); return; }
        SelectedId = a.Id;
        Committed?.Invoke(a.Page);
        Selected?.Invoke(a.Id);
    }

    /// <summary>Sürükleme telefonun dışına çıktı ya da bitti.</summary>
    public void EndHover()
    {
        if (_hoverAt is null) return;
        ClearHover();
        Draw();
    }

    private void ClearHover()
    {
        _hover = null;
        _hoverAt = null;
        HideTarget();
    }

    // ── Klavye ────────────────────────────────────────────────────────
    private static bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement) is not WidgetTile tile) return;
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            if (_gesture is not null) CancelGesture(); else Select(null);
            return;
        }
        if (_gesture is not null) return;
        if (e.Key == VirtualKey.Delete) { e.Handled = true; RemoveRequested?.Invoke(tile.WidgetId); return; }
        var (dx, dy) = e.Key switch { VirtualKey.Left => (-1, 0), VirtualKey.Right => (1, 0), VirtualKey.Up => (0, -1), VirtualKey.Down => (0, 1), _ => (0, 0) };
        if ((dx, dy) == (0, 0)) return;
        e.Handled = true;   // ok tuşları widget'ı taşır; odak Tab ile geçer
        Select(tile.WidgetId);
        Step(tile.WidgetId, dx, dy, resize: Down(VirtualKey.Shift));
    }

    /// <summary>Bir hücre taşır ya da boyutlandırır.</summary>
    internal bool Step(string id, int dx, int dy, bool resize)
    {
        if (_page.Widgets.FirstOrDefault(w => w.Id == id) is not { } w || w.Rect(_grid) is not { } r) return false;
        var to = resize ? r with { W = r.W + dx, H = r.H + dy } : r with { X = r.X + dx, Y = r.Y + dy };
        var min = WidgetTypes.Find(w.Type)?.Min ?? new(r.W, r.H);
        if (!to.Fits(_grid) || (resize && (to.W < Math.Min(min.W, r.W) || to.H < Math.Min(min.H, r.H)))) return false;   // kenar ya da en küçük boy
        var next = LayoutRules.Arrange(_page, _grid, id, to);
        FitChanged?.Invoke(next is not null);
        if (next is null) return false;
        Committed?.Invoke(next);
        return true;
    }
}
