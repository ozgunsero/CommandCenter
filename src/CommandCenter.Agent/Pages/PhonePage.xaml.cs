using System.ComponentModel;
using CommandCenter.Agent.Controls;
using CommandCenter.Agent.Services;
using CommandCenter.Core.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace CommandCenter.Agent.Pages;

/// <summary>Widget listesinin bir bölümü.</summary>
public sealed partial class PaletteGroup(string name, IEnumerable<PaletteItem> items) : List<PaletteItem>(items)
{
    public string Name { get; } = name;

    public string Icon { get; } = name switch
    {
        "Donanım" => "cat-hardware",
        "Saat ve hava" => "cat-clock",
        "Medya ve ses" => "cat-media",
        "Ekran" => "cat-screen",
        "Pano ve dosya" => "cat-share",
        "Hizmetler" => "cat-services",
        _ => "cat-control",
    };
}

/// <summary>Listedeki bir widget. Birden çok görünümü varsa satır açılır ve görünümler altında gruplu durur.</summary>
public sealed partial class PaletteItem(WidgetType type, LookSource? looks) : INotifyPropertyChanged
{
    private bool _open;

    public WidgetType Type { get; } = type;
    public bool HasLooks => looks is not null;
    public string Detail { get; } = type.Look is { } l ? $"{string.Join(" ve ", l.Choices.Select(c => c.Group).OfType<string>().Distinct())}, {l.Choices.Count} görünüm" : type.Description;
    /// <summary>Resimler satır ilk açılınca kurulur.</summary>
    public LookSource? Looks { get; private set; }
    public string Glyph => _open ? "\uE70E" : "\uE70D";
    public string Spoken => !HasLooks ? $"{Type.Title}. {Detail}" : $"{Type.Title}. {Detail}. {(_open ? "Açık" : "Kapalı")}";
    public bool Open
    {
        get => _open;
        set
        {
            if (!HasLooks || value == _open) return;
            _open = value;
            Looks = looks;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Telefonun sayfalarını dizme: solda widget'lar, ortada telefon, sağda seçilenin ayarları. Her değişiklik hemen kaydedilir.</summary>
public sealed partial class PhonePage : Page
{
    private const string Hint = "Taşımak için sürükleyin, boyutlandırmak için sağ ya da alt kenarından çekin. Klavye: ok tuşları, Shift+ok, Delete.";
    private const int MaxUndo = 50;

    /// <summary>Sayfadan çıkıp dönünce de geri alınabilsin diye sayfanın ömründen uzundur.</summary>
    private static readonly List<LayoutDoc> Undo = [];

    private readonly List<PaletteGroup> _palette;
    private readonly DispatcherTimer _linkTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private string? _pageId;
    private string? _selected;
    private PageGrid _grid;
    private bool _loading;
    private bool _saving;
    private string? _shownProperties;
    private NumberBox? _width, _height;

    public PhonePage()
    {
        InitializeComponent();
        _palette = WidgetTypes.All.GroupBy(w => w.Category).Select(g => new PaletteGroup(g.Key, g.Select(Item))).ToList();
        Palette.Source = _palette;
        Phone.Describe = Describe;
        Phone.Selected += id => { _selected = id; Say(null); RenderProperties(); };
        Phone.Committed += page => { _selected = Phone.SelectedId; Commit(LayoutRules.SetPage(Doc, page)); };
        Phone.RemoveRequested += Remove;
        Phone.PageRequested += OpenPage;
        Phone.FitChanged += fits => Say(fits ? null : "Buraya sığmıyor.");
        _linkTimer.Tick += (_, _) => RenderLink();
        ActualThemeChanged += (_, _) => RenderPages();
        _loading = true;
        GridBar.SelectedItem = TallItem;
        _loading = false;
        Say(null);
    }

    private static PhoneLayoutStore Store => App.Runtime.Layout;
    private static LayoutDoc Doc => Store.Current;
    private LayoutPage Current => Doc.Pages.FirstOrDefault(p => p.Id == _pageId) ?? Doc.Pages[0];

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        Store.Changed += OnStoreChanged;
        _linkTimer.Start();
        Render();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        Store.Changed -= OnStoreChanged;
        _linkTimer.Stop();
    }

    private void OnStoreChanged()
    {
        if (!_saving) DispatcherQueue.TryEnqueue(Render);
    }

    // ── Kaydetme ──────────────────────────────────────────────────────
    private void Commit(LayoutDoc next)
    {
        var before = Doc;
        if (!Save(() => Store.Save(next))) return;
        Undo.Add(before);
        if (Undo.Count > MaxUndo) Undo.RemoveAt(0);
        Say(null);
        Render();
    }

    private bool Save(Action write)
    {
        _saving = true;
        try { write(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Render();
            Say("Düzen kaydedilemedi: " + e.Message, problem: true);
            return false;
        }
        finally { _saving = false; }
    }

    private void OnUndoClick(object sender, RoutedEventArgs e) => UndoLast();

    private void OnUndoKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox) return;   // yazı alanında Ctrl+Z yazıyı geri alır
        args.Handled = true;
        UndoLast();
    }

    private void UndoLast()
    {
        if (Undo.Count == 0) return;
        var last = Undo[^1];
        if (!Save(() => { if (ReferenceEquals(last, WidgetTypes.DefaultLayout)) Store.Reset(); else Store.Save(last); })) return;
        Undo.RemoveAt(Undo.Count - 1);
        _shownProperties = null;   // seçili widget'ın eski ayarı da görünsün
        Render();
        Say("Son değişiklik geri alındı.");
    }

    private async void OnDefaultClick(object sender, RoutedEventArgs e)
    {
        if (!await Ui.ConfirmAsync(XamlRoot, "Hazır düzene dönülsün mü?", "Eklediğiniz sayfalar ve yaptığınız dizilim kaldırılır. Bu pencere açıkken Geri al ile dönebilirsiniz.", "Hazır düzene dön")) return;
        var before = Doc;
        if (!Save(Store.Reset)) return;
        Undo.Add(before);
        _selected = null;
        Render();
    }

    // ── Çizim ─────────────────────────────────────────────────────────
    private void Render()
    {
        var page = Current;
        _pageId = page.Id;
        if (_selected is not null && page.Widgets.FirstOrDefault(w => w.Id == _selected)?.Rect(_grid) is null) _selected = null;
        RenderPages();
        RenderLink();
        Phone.Show(Doc.Pages, page, _grid, _selected, App.Runtime.Config.PcName);
        Arrange();
        RenderProperties();
        UndoButton.IsEnabled = Undo.Count > 0;
        DefaultButton.IsEnabled = !Store.IsDefault;
        AddPageButton.IsEnabled = Doc.Pages.Count < LayoutRules.MaxPages;
    }

    private void RenderPages()
    {
        _loading = true;
        var pages = Doc.Pages;
        while (PageBar.Items.Count > pages.Count) PageBar.Items.RemoveAt(PageBar.Items.Count - 1);
        for (var i = 0; i < pages.Count; i++)
        {
            if (i == PageBar.Items.Count) PageBar.Items.Add(new SelectorBarItem());
            var (item, p) = (PageBar.Items[i], pages[i]);
            var look = (p.Icon, ActualTheme);
            item.Text = p.Title;
            if (item.Tag is not ValueTuple<string, ElementTheme> old || old != look) { var icon = BrandIcon.Element(p.Icon, ActualTheme); (icon.Width, icon.Height) = (18, 18); item.Icon = icon; item.Tag = look; }
            if (p.Id == _pageId) PageBar.SelectedItem = item;
        }
        _loading = false;
    }

    private void RenderLink()
    {
        var connected = App.Runtime.ConnectedSessions.Count;
        var live = App.Runtime.LayoutClients;
        if (connected == 0) Link.Set("neutral", "Telefon bağlı değil; değişiklikler bağlanınca görünür.");
        else if (live == 0) Link.Set("warn", "Bağlı telefondaki uygulama eski; bu düzeni görmek için onu güncelleyin.");
        else Link.Set("ok", $"{live} telefon bağlı; değişiklikler hemen görünür.");
    }

    private void Say(string? text, bool problem = false)
    {
        Message.Text = text ?? Hint;
        if (problem) Message.Foreground = ThemeBrushes.Status(this, "critical");
        else Message.ClearValue(TextBlock.ForegroundProperty);
    }

    private void OnBodySizeChanged(object sender, SizeChangedEventArgs e) => Arrange();

    /// <summary>Üç sütun; yer daralınca ayarlar telefonun altına iner, daha da daralınca her şey alt alta kayar.</summary>
    private void Arrange()
    {
        var (w, h) = (Scroller.ActualWidth, Scroller.ActualHeight);
        if (w == 0 || h == 0) return;
        // Dar pencerede düğmeler başlığın altına iner.
        var stacked = w < 560;
        Grid.SetRow(Actions, stacked ? 1 : 0);
        Grid.SetColumn(Actions, stacked ? 0 : 1);
        const double side = 240, props = 280, gap = 16, bars = 96, propsHeight = 330;
        var tall = _grid == PageGrid.Portrait;
        var columns = w >= (tall ? 780 : 1180) ? 3 : w >= 600 ? 2 : 1;
        if (Body.ColumnDefinitions.Count != columns)
        {
            Body.ColumnDefinitions.Clear();
            Body.RowDefinitions.Clear();
            if (columns > 1) Body.ColumnDefinitions.Add(new() { Width = new(side) });
            Body.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            if (columns == 3) Body.ColumnDefinitions.Add(new() { Width = new(props) });
            Body.RowDefinitions.Add(new() { Height = columns == 3 ? new(1, GridUnitType.Star) : GridLength.Auto });
            if (columns < 3) Body.RowDefinitions.Add(new() { Height = columns == 2 ? new(1, GridUnitType.Star) : GridLength.Auto });
            if (columns == 1) Body.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Put(CanvasPane, 0, columns == 1 ? 0 : 1);
            Put(PropertyPane, columns == 3 ? 0 : 1, columns == 3 ? 2 : columns - 1);
            Put(PalettePane, columns == 1 ? 2 : 0, 0, rowSpan: columns == 2 ? 2 : 1);
        }
        switch (columns)
        {
            case 3:
                Body.Height = Math.Max(h, 540);
                Phone.Fit(w - side - props - 2 * gap, Body.Height - bars);
                break;
            case 2:
                Phone.Fit(w - side - gap, tall ? 520 : 340);
                Body.Height = Math.Max(h, Phone.PhoneHeight + bars + propsHeight);
                break;
            default:
                Body.Height = double.NaN;
                Phone.Fit(w, 640);
                break;
        }

        static void Put(FrameworkElement e, int row, int column, int rowSpan = 1) { Grid.SetRow(e, row); Grid.SetColumn(e, column); Grid.SetRowSpan(e, rowSpan); }
    }

    // ── Sayfalar ──────────────────────────────────────────────────────
    private void OnPageSelected(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var i = sender.Items.IndexOf(sender.SelectedItem);
        if (!_loading && i >= 0 && i < Doc.Pages.Count) OpenPage(Doc.Pages[i].Id);
    }

    internal void OpenPage(string id)
    {
        if (id == _pageId) return;
        (_pageId, _selected) = (id, null);
        Say(null);
        Render();
    }

    private void OnGridSelected(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_loading) OpenGrid(sender.SelectedItem == WideItem ? PageGrid.Landscape : PageGrid.Portrait);
    }

    internal void OpenGrid(PageGrid grid)
    {
        if (grid == _grid) return;
        _grid = grid;
        _loading = true;
        GridBar.SelectedItem = grid == PageGrid.Portrait ? TallItem : WideItem;
        _loading = false;
        Say(null);
        Render();
    }

    private void OnAddPageClick(object sender, RoutedEventArgs e)
    {
        var page = LayoutRules.NewPage(Doc);
        (_pageId, _selected) = (page.Id, null);
        Commit(Doc with { Pages = Doc.Pages.Append(page).ToList() });
    }

    private void DeletePage()
    {
        var page = Current;
        var i = Math.Max(0, Doc.Pages.ToList().FindIndex(p => p.Id == page.Id) - 1);
        var rest = Doc.Pages.Where(p => p.Id != page.Id).ToList();
        if (rest.Count == 0) return;
        (_pageId, _selected) = (rest[i].Id, null);
        Commit(Doc with { Pages = rest });
        Say($"\"{page.Title}\" silindi. Geri al ile dönebilirsiniz.");
    }

    // ── Widget'lar ────────────────────────────────────────────────────
    /// <summary>Tek makro ya da uygulama gösteren widget'lar ilk öğe seçili gelir; boş kart eklenmesin.</summary>
    private Dictionary<string, string>? StartOptions(WidgetType type, string? look)
    {
        var picked = type.Options.Where(o => o.Source is not null).Select(o => (o.Key, Choices(o).FirstOrDefault()?.Value)).Where(o => o.Value is not null).ToDictionary(o => o.Key, o => o.Value!);
        // İkinci hava durumu widget'ında şehir yeniden aranmasın.
        if (type.Options.Any(o => o.Source == "places") && Doc.Pages.SelectMany(p => p.Widgets).Select(w => w.Option("place")).FirstOrDefault(v => Place.NameOf(v) is not null) is { } place) picked["place"] = place;
        if (look is not null) picked["look"] = look;
        return picked.Count > 0 ? picked : null;
    }

    private PaletteItem Item(WidgetType type) => new(type, type.Look is null ? null : new LookSource(type, null, look => AddWidget(type, look), look =>
    {
        if (look is null) EndDrag();
        else Phone.Dragging = (type.Sized(look), StartOptions(type, look));
    }));

    /// <summary>Görünümleri olan satır açılıp kapanır; ekleme görünüme tıklayınca olur.</summary>
    private void OnPaletteClick(object sender, ItemClickEventArgs e)
    {
        var item = (PaletteItem)e.ClickedItem;
        if (!item.HasLooks) { AddWidget(item.Type); return; }
        item.Open = !item.Open;
        if (!item.Open) return;
        // Satır listenin altındaysa görünümler ekran dışında kalmasın.
        PaletteList.UpdateLayout();
        (PaletteList.ContainerFromItem(item) as FrameworkElement)?.StartBringIntoView();
    }

    internal void AddWidget(WidgetType type, string? look = null)
    {
        if (LayoutRules.Add(Current, type.Sized(look), _grid, null, StartOptions(type, look)) is not { } added)
        {
            Say($"Bu sayfada {type.Title} için yer yok. Bir widget'ı küçültün, kaldırın ya da yeni sayfa ekleyin.", problem: true);
            return;
        }
        _selected = added.Id;
        Commit(LayoutRules.SetPage(Doc, added.Page));
    }

    private void OnPaletteDragStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (e.Items.FirstOrDefault() is not PaletteItem { Type: var type }) { e.Cancel = true; return; }
        Phone.Dragging = (type, StartOptions(type, null));
        e.Data.SetText(type.Title);
        e.Data.RequestedOperation = DataPackageOperation.Copy;
    }

    private void OnPaletteDragCompleted(ListViewBase sender, DragItemsCompletedEventArgs args) => EndDrag();

    private void EndDrag()
    {
        Phone.EndHover();
        Phone.Dragging = null;
    }

    private void Remove(string id)
    {
        var title = Current.Widgets.FirstOrDefault(w => w.Id == id) is { } w ? Describe(w).Title : "Widget";
        _selected = null;
        Commit(LayoutRules.SetPage(Doc, LayoutRules.Remove(Current, id)));
        Say($"{title} kaldırıldı. Geri al ile dönebilirsiniz.");
    }

    private static TileFace Describe(LayoutWidget w)
    {
        if (WidgetTypes.Find(w.Type) is not { } t) return new("apps", w.Type, "Bu sürümde tanınmıyor");
        string? Label(string key) => t.Options.FirstOrDefault(o => o.Key == key) is { } o ? Choices(o).FirstOrDefault(c => c.Value == w.Option(key))?.Label : null;
        return w.Type switch
        {
            "gauge" => new(w.Option("source") is "gpu" or "ram" or "disk" ? w.Option("source")! : "cpu", Label("source") ?? t.Title, t.Title),
            "macro" or "app" => new(t.Icon, Label("id") ?? "Seçilmedi", t.Title),
            "chart" => new(t.Icon, t.Title, Label("metric")),
            "volume" => new(t.Icon, t.Title, Label("target")),
            "metric" => new(t.Icon, Label("metric") ?? t.Title, t.Title),
            "topprocs" or "processes" => new(t.Icon, t.Title, Label("sort")),
            "quota" => new(t.Icon, t.Title, Label("provider")),
            "zelora-button" => new(w.Option("action") switch { "work" => "mode-work", "boost" => "boost", _ => "mode-game" }, Label("action") ?? t.Title, "Zelora Tune"),
            "weather" when Place.NameOf(w.Option("place")) is null => new(t.Icon, t.Title, "Şehir seçilmedi"),
            _ => new(t.Icon, t.Title, Label("look"), t.Type, t.Look is null ? null : w.Option("look")),
        };
    }

    private static IReadOnlyList<WidgetChoice> Choices(WidgetOption o) => o.Source switch
    {
        "macros" => App.Runtime.Config.Macros.Select(m => new WidgetChoice(m.Id, m.Name)).ToList(),
        "apps" => App.Runtime.Catalog.All().Select(a => new WidgetChoice(a.Id, a.Name)).ToList(),
        _ => o.Choices,
    };

    // ── Sağ bölme ─────────────────────────────────────────────────────
    private void RenderProperties()
    {
        var page = Current;
        var w = page.Widgets.FirstOrDefault(x => x.Id == _selected);
        var hidden = page.Widgets.Where(x => x.Rect(_grid) is null).ToList();
        // Yazarken ya da sayıya basarken denetimler yenilenip odağı kaybetmesin: yalnızca içerik değişince kurulur.
        var key = w is not null
            ? $"w|{page.Id}|{_grid}|{w.Id}|{w.Rect(_grid.Other()) is not null}"
            : $"p|{page.Id}|{page.Icon}|{_grid}|{string.Join(",", hidden.Select(x => x.Id))}|{string.Join(",", Doc.Pages.Select(p => p.Id))}";
        if (key != _shownProperties)
        {
            _shownProperties = key;
            Properties.Children.Clear();
            (_width, _height) = (null, null);
            if (w is not null) BuildWidget(w); else BuildPage(page, hidden);
        }
        if (w?.Rect(_grid) is { } r && _width is not null && _height is not null)
        {
            _loading = true;
            (_width.Value, _height.Value) = (r.W, r.H);
            _loading = false;
        }
    }

    private void BuildWidget(LayoutWidget w)
    {
        var type = WidgetTypes.Find(w.Type);
        Properties.Children.Add(Ui.Row(type?.Icon ?? "apps", type?.Title ?? w.Type, null));
        Properties.Children.Add(Ui.Label(type?.Description ?? "Bu widget, PC uygulamasının daha yeni bir sürümüyle eklenmiş."));
        if (type?.Scope is { } scope && App.Runtime.Devices.All.Where(d => !d.Has(scope)).Select(d => d.Name).ToList() is { Count: > 0 } without)
        {
            Properties.Children.Add(Ui.Body($"Çalışması için “{Format.ScopeLabel(scope)}” izni gerekir. Kapalı olduğu telefon: {string.Join(", ", without)}."));
            var open = new HyperlinkButton { Content = "Cihazlar sayfasında izin ver", Padding = new Thickness(0, 4, 0, 4) };
            open.Click += (_, _) => App.Current?.Window?.Navigate("devices");
            Properties.Children.Add(open);
        }
        if (type?.Category == "Hizmetler")
        {
            var services = new HyperlinkButton { Content = type.Type == "quota" ? "Hesapların durumu: Ayarlar → Hizmetler" : "Discord bağlantısı: Ayarlar → Hizmetler", Padding = new Thickness(0, 4, 0, 4) };
            services.Click += (_, _) => App.Current?.Window?.Navigate("settings", param: "services");
            Properties.Children.Add(services);
        }

        foreach (var o in type?.Options ?? [])
        {
            if (o == type!.Look)
            {
                Properties.Children.Add(new LookPicker { Source = new LookSource(type, w.Option(o.Key), look => Change(w.Id, x => With(x, o.Key, look))) });
                continue;
            }
            if (o.Source == "places") { BuildPlace(w, o); continue; }
            var choices = Choices(o);
            if (choices.Count == 0)
            {
                Properties.Children.Add(Ui.Label(o.Source == "macros" ? "Henüz makro yok. Uygulamalar ve makrolar sayfasından ekleyin." : "Henüz uygulama yok. Uygulamalar ve makrolar sayfasından ekleyin."));
                continue;
            }
            var box = new ComboBox
            {
                Header = o.Label, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = choices, DisplayMemberPath = nameof(WidgetChoice.Label),
                SelectedItem = choices.FirstOrDefault(c => c.Value == w.Option(o.Key)), PlaceholderText = "Seçin",
            };
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is not WidgetChoice c) return;
                Change(w.Id, x => With(x, o.Key, c.Value));
            };
            Properties.Children.Add(box);
        }

        if (type is not null)
        {
            _width = Number("Genişlik (sütun)", type.Min.W, _grid.Cols(), (r, v) => r with { W = v, X = Math.Min(r.X, _grid.Cols() - v) });
            _height = Number("Yükseklik (satır)", type.Min.H, _grid.Rows(), (r, v) => r with { H = v, Y = Math.Min(r.Y, _grid.Rows() - v) });
            var size = new Grid { ColumnSpacing = 8 };
            size.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            size.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            Grid.SetColumn(_height, 1);
            size.Children.Add(_width);
            size.Children.Add(_height);
            Properties.Children.Add(size);
            Properties.Children.Add(MoveButtons(w.Id));
        }

        var other = w.Rect(_grid.Other()) is not null;
        var hide = Wide(_grid == PageGrid.Portrait ? "Dikeyde gizle" : "Yatayda gizle", (_, _) => { _selected = null; Change(w.Id, x => x.At(_grid, null)); });
        hide.IsEnabled = other;
        Properties.Children.Add(Ui.Divider());
        Properties.Children.Add(hide);
        Properties.Children.Add(Ui.Label(other
            ? "Kaldırınca hem dikeyden hem yataydan gider."
            : _grid == PageGrid.Portrait ? "Bu widget yatayda görünmüyor; yatayda seçim yokken Göster ile ekleyebilirsiniz." : "Bu widget dikeyde görünmüyor; dikeyde seçim yokken Göster ile ekleyebilirsiniz."));
        Properties.Children.Add(Wide("Widget'ı kaldır", (_, _) => Remove(w.Id)));
        var settings = new HyperlinkButton { Content = "Sayfa ayarları", Padding = new Thickness(0, 4, 0, 4) };
        settings.Click += (_, _) => Phone.Select(null);
        Properties.Children.Add(settings);
    }

    /// <summary>Şehir araması: yazdıkça önerir, seçince ya da Enter'da kaydeder.</summary>
    private void BuildPlace(LayoutWidget w, WidgetOption o)
    {
        var box = new AutoSuggestBox { Header = o.Label, PlaceholderText = "Şehir ya da ilçe yazın", Text = Place.NameOf(w.Option(o.Key)) ?? "", QueryIcon = new SymbolIcon(Symbol.Find), HorizontalAlignment = HorizontalAlignment.Stretch, UpdateTextOnSelect = false };
        var status = Ui.Label("Havayı telefon internetten alır; PC kapalıyken de çalışır.");
        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        CancellationTokenSource? search = null;

        async Task<IReadOnlyList<Place>?> Find(string text, int delay)
        {
            search?.Cancel();
            var mine = search = new CancellationTokenSource();
            try
            {
                await Task.Delay(delay, mine.Token);
                var found = await Places.FindAsync(text, mine.Token);
                status.Text = found.Count == 0 && text.Trim().Length >= 2 ? $"\"{text.Trim()}\" bulunamadı. Başka bir ad deneyin." : "Listeden seçin.";
                return found;
            }
            catch (OperationCanceledException) when (mine.IsCancellationRequested) { return null; }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
            {
                status.Text = "Aranamadı. PC'nin internet bağlantısını denetleyin.";
                return null;
            }
        }
        void Pick(Place p)
        {
            search?.Cancel();
            box.ItemsSource = null;
            box.Text = p.Name;
            status.Text = $"Seçildi: {p}";
            Change(w.Id, x => With(x, o.Key, p.Value));
        }
        box.TextChanged += async (_, e) =>
        {
            if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput && await Find(box.Text, 300) is { } found) box.ItemsSource = found;
        };
        box.QuerySubmitted += async (_, e) =>
        {
            if (e.ChosenSuggestion is Place p) Pick(p);
            else if (await Find(e.QueryText, 0) is [var first, ..]) Pick(first);
        };
        Properties.Children.Add(box);
        Properties.Children.Add(status);
        Properties.Children.Add(new HyperlinkButton { Content = "Veri: Open-Meteo.com", NavigateUri = new("https://open-meteo.com/"), Padding = new Thickness(0, 4, 0, 4) });
    }

    private static LayoutWidget With(LayoutWidget w, string key, string value) =>
        w.Option(key) == value ? w : w with { Options = new Dictionary<string, string>(w.Options ?? new Dictionary<string, string>()) { [key] = value } };

    private NumberBox Number(string header, int min, int max, Func<CellRect, int, CellRect> set)
    {
        var box = new NumberBox { Header = header, Minimum = min, Maximum = max, SmallChange = 1, LargeChange = 1, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        box.ValueChanged += (_, e) =>
        {
            if (_loading || _selected is not { } id || Current.Widgets.FirstOrDefault(w => w.Id == id)?.Rect(_grid) is not { } r) return;
            var next = double.IsNaN(e.NewValue) ? null : LayoutRules.Arrange(Current, _grid, id, set(r, (int)Math.Round(e.NewValue)));
            if (next is not null) { Commit(LayoutRules.SetPage(Doc, next)); return; }
            RenderProperties();   // eski değere döner
            Say("Bu boy sayfaya sığmıyor.", problem: true);
        };
        return box;
    }

    /// <summary>Sürüklemeden taşıma: dokunmatikte ve tek tıkla çalışanlar için.</summary>
    private StackPanel MoveButtons(string id)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (glyph, label, dx, dy) in new[] { ("\uE72B", "Sola taşı", -1, 0), ("\uE74A", "Yukarı taşı", 0, -1), ("\uE74B", "Aşağı taşı", 0, 1), ("\uE72A", "Sağa taşı", 1, 0) })
            row.Children.Add(Ui.IconButton(glyph, label, (_, _) => Phone.Step(id, dx, dy, resize: false)));
        return row;
    }

    private static Button Wide(string text, RoutedEventHandler click)
    {
        var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch };
        b.Click += click;
        return b;
    }

    private void Change(string id, Func<LayoutWidget, LayoutWidget> f)
    {
        var next = LayoutRules.Set(Current, id, f);
        if (!next.Widgets.SequenceEqual(Current.Widgets)) Commit(LayoutRules.SetPage(Doc, next));
    }

    private void BuildPage(LayoutPage page, List<LayoutWidget> hidden)
    {
        var index = Doc.Pages.ToList().FindIndex(p => p.Id == page.Id);
        Properties.Children.Add(Ui.Strong("Sayfa ayarları"));

        var name = new TextBox { Header = "Sayfa adı", Text = page.Title, MaxLength = LayoutRules.MaxTitle };
        void Rename()
        {
            var title = name.Text.Trim();
            if (title.Length == 0) name.Text = Doc.Pages.FirstOrDefault(p => p.Id == page.Id)?.Title ?? page.Title;
            else if (Doc.Pages.FirstOrDefault(p => p.Id == page.Id) is { } now && now.Title != title) Commit(LayoutRules.SetPage(Doc, now with { Title = title }));
        }
        name.LostFocus += (_, _) => Rename();
        name.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Rename(); } };
        Properties.Children.Add(name);

        var icons = new GridView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 264, Margin = new Thickness(0, 4, 0, 0) };
        AutomationProperties.SetName(icons, "Sayfa simgesi");
        foreach (var icon in WidgetTypes.PageIcons)
        {
            var item = new GridViewItem { Content = new BrandIcon { Icon = icon, Size = 24 }, Tag = icon, Width = 36, Height = 36, MinWidth = 36, MinHeight = 36, Margin = new Thickness(0, 0, 4, 4) };
            var label = BrandIconSet.Labels[icon];
            AutomationProperties.SetName(item, label);
            ToolTipService.SetToolTip(item, label);
            icons.Items.Add(item);
            if (icon == page.Icon) icons.SelectedItem = item;
        }
        icons.SelectionChanged += (_, _) =>
        {
            if (icons.SelectedItem is GridViewItem { Tag: string icon } && Doc.Pages.FirstOrDefault(p => p.Id == page.Id) is { } now && now.Icon != icon)
                Commit(LayoutRules.SetPage(Doc, now with { Icon = icon }));
        };
        // Liste kendi içinde kayar; seçili simge görünür başlar.
        icons.Loaded += (_, _) => { if (icons.SelectedItem is { } chosen) icons.ScrollIntoView(chosen); };
        var iconBlock = new StackPanel();
        iconBlock.Children.Add(Ui.Body("Simge"));
        iconBlock.Children.Add(icons);
        Properties.Children.Add(iconBlock);

        var order = new Grid { ColumnSpacing = 8 };
        order.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        order.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        var (left, right) = (Wide("Sola al", (_, _) => Commit(LayoutRules.MovePage(Doc, page.Id, -1))), Wide("Sağa al", (_, _) => Commit(LayoutRules.MovePage(Doc, page.Id, 1))));
        (left.IsEnabled, right.IsEnabled) = (index > 0, index < Doc.Pages.Count - 1);
        Grid.SetColumn(right, 1);
        order.Children.Add(left);
        order.Children.Add(right);
        Properties.Children.Add(order);

        if (hidden.Count > 0)
        {
            Properties.Children.Add(Ui.Divider());
            Properties.Children.Add(Ui.Strong(_grid == PageGrid.Portrait ? "Dikeyde gizli olanlar" : "Yatayda gizli olanlar"));
            foreach (var w in hidden)
            {
                var face = Describe(w);
                var show = new Button { Content = "Göster" };
                AutomationProperties.SetName(show, $"{face.Title} widget'ını göster");
                show.Click += (_, _) => Reveal(w.Id);
                Properties.Children.Add(Ui.Row(face.Icon, face.Title, face.Detail, show));
            }
        }

        Properties.Children.Add(Ui.Divider());
        var delete = Wide("Sayfayı sil", (_, _) => DeletePage());
        delete.IsEnabled = Doc.Pages.Count > 1;
        Properties.Children.Add(delete);
    }

    /// <summary>Bu yönde gizli olan widget'ı boş yere koyar.</summary>
    private void Reveal(string id)
    {
        var page = Current;
        if (page.Widgets.FirstOrDefault(w => w.Id == id) is not { } w) return;
        if (WidgetTypes.Find(w.Type) is not { } type || LayoutRules.Space(page, _grid, type) is not { } r) { Say("Bu yönde boş yer yok. Önce bir widget'ı küçültün ya da kaldırın.", problem: true); return; }
        _selected = id;
        Commit(LayoutRules.SetPage(Doc, LayoutRules.Set(page, id, x => x.At(_grid, r))));
    }

    /// <summary>Snapshot modu: sürükleme, boyutlandırma ve listeden bırakmayı fareyle aynı koddan geçirir.</summary>
    internal async Task ExerciseAsync(Func<string, Task> shot)
    {
        Windows.Foundation.Point Cell(double x, double y) => new(Phone.CellSize.Width * x, Phone.CellSize.Height * y);
        Phone.Select("cpu");
        await shot("secili");
        Phone.BeginGesture("cpu", TileEdge.None, Cell(1.5, 1.5));
        Phone.MoveGesture(Cell(4.4, 4.6));
        await shot("tasirken");
        Phone.EndGesture();
        await shot("tasindi");
        Phone.BeginGesture("cpu", TileEdge.Right | TileEdge.Bottom, Cell(6, 6));
        Phone.MoveGesture(Cell(5.1, 5.1));
        await shot("boyutlandirirken");
        Phone.EndGesture();
        Phone.Dragging = (WidgetTypes.Find("clock")!, null);
        Phone.Hover(Cell(4, 11));
        await shot("listeden-birakirken");
        Phone.DropHovered();
        await shot("eklendi");
        Phone.Dragging = (WidgetTypes.Find("screen")!, null);
        Phone.Hover(Cell(3, 6));
        await shot("sigmiyor");
        Phone.EndHover();
        Phone.Dragging = null;
        AddWidget(WidgetTypes.Find("screen")!);
        await shot("yer-yok");
        while (Undo.Count > 0) UndoLast();
        OnAddPageClick(this, new RoutedEventArgs());
        AddWidget(WidgetTypes.Find("macro")!);
        AddWidget(WidgetTypes.Find("chart")!);
        await shot("yeni-sayfa");
        _selected = null;
        Commit(LayoutRules.SetPage(Doc, Current with { Icon = "discord" }));
        await shot("sayfa-simgesi");
        UndoLast();
        _selected = Current.Widgets[^1].Id;
        Change(_selected!, w => w.At(_grid, null));
        _selected = null;
        Render();
        await shot("gizli-widget");
        while (Undo.Count > 0) UndoLast();
        await shot("geri-alindi");
        var clock = _palette.SelectMany(g => g).First(i => i.HasLooks);
        clock.Open = true;
        OnAddPageClick(this, new RoutedEventArgs());
        PaletteList.UpdateLayout();
        PaletteList.ScrollIntoView(clock, ScrollIntoViewAlignment.Leading);
        await shot("gorunumler");
        foreach (var c in clock.Type.Look!.Choices) AddWidget(clock.Type, c.Value);
        await shot("gorunumler-eklendi");
        OpenGrid(PageGrid.Landscape);
        await shot("gorunumler-yatay");
        OpenGrid(PageGrid.Portrait);
        clock.Open = false;
        while (Undo.Count > 0) UndoLast();
        var weather = WidgetTypes.Find("weather")!;
        OnAddPageClick(this, new RoutedEventArgs());
        AddWidget(weather, "now");
        await shot("hava-yer-yok");
        // Şehir gerçek kutuya yazılır, arama düğmesine basılır.
        var search = Properties.Children.OfType<AutoSuggestBox>().First();
        Find<TextBox>(search)!.Text = "Berlin";
        for (var i = 0; i < 40 && search.ItemsSource is null; i++) await Task.Delay(100);
        await shot("hava-arama");
        new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(Find<Button>(search, "QueryButton")).Invoke();
        for (var i = 0; i < 40 && Doc.Pages.SelectMany(p => p.Widgets).First(w => w.Id == _selected).Option("place") is null or ""; i++) await Task.Delay(100);
        foreach (var look in weather.Look!.Choices.Skip(1)) AddWidget(weather, look.Value);
        await shot("hava");
        while (Undo.Count > 0) UndoLast();
    }

    private static T? Find<T>(DependencyObject root, string? name = null) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child is T t && (name is null || t.Name == name) ? t : Find<T>(child, name)) is { } found) return found;
        }
        return null;
    }
}
