namespace CommandCenter.Core.Layout;

/// <summary>Widget dizme kuralları. Belgeler değişmezdir: her işlem yeni bir sayfa döndürür ya da (sığmıyorsa) null.</summary>
public static class LayoutRules
{
    public const int MaxPages = 12;
    public const int MaxTitle = 16;

    private static CellSize Min(LayoutWidget w, CellRect now) => WidgetTypes.Find(w.Type)?.Min ?? new(now.W, now.H);   // tanınmayan tür küçültülmez

    /// <summary>
    /// Widget'ı <paramref name="to"/> yerine koyar; üstüne geldiklerine yer bulur. Taşırken boşalan yere geçerler; sığmıyorlarsa en yakın
    /// boş yere alınır, o da yoksa küçültülürler. Boyutlandırırken komşu yerinde kalıp daralır. Hiçbiri olmuyorsa null.
    /// </summary>
    public static LayoutPage? Arrange(LayoutPage page, PageGrid g, string id, CellRect to)
    {
        if (!to.Fits(g) || page.Widgets.FirstOrDefault(w => w.Id == id) is not { } moved) return null;
        var from = moved.Rect(g);
        var resizing = from is not null && (from.W != to.W || from.H != to.H);
        var rects = new Dictionary<string, CellRect> { [id] = to };
        var displaced = new List<(LayoutWidget W, CellRect R)>();
        foreach (var w in page.Widgets.Where(w => w.Id != id))
        {
            if (w.Rect(g) is not { } r) continue;
            if (r.Overlaps(to)) displaced.Add((w, r)); else rects[w.Id] = r;
        }
        displaced = [.. displaced.OrderByDescending(d => d.R.W * d.R.H)];

        if (from is not null && !resizing && displaced.Count > 0)
        {
            var swapped = displaced.Select(d => (d.W, R: d.R with { X = d.R.X + from.X - to.X, Y = d.R.Y + from.Y - to.Y })).ToList();
            if (swapped.All(s => from.Contains(s.R) && Free(rects.Values, s.R)))   // boşalan yere sığıyorlar
            {
                foreach (var s in swapped) rects[s.W.Id] = s.R;
                displaced.Clear();
            }
        }
        foreach (var (w, r) in displaced)
        {
            var min = Min(w, r);
            CellRect? Trimmed() => Trim(r, to).Where(t => t.W >= min.W && t.H >= min.H && Free(rects.Values, t)).OrderByDescending(t => t.W * t.H).FirstOrDefault();
            CellRect? Same() => Nearest(rects.Values, g, new(r.W, r.H), r);
            var place = (resizing ? Trimmed() ?? Same() : Same() ?? Trimmed()) ?? Largest(rects.Values, g, new(r.W, r.H), min, r);
            if (place is null) return null;
            rects[w.Id] = place;
        }
        return page with { Widgets = [.. page.Widgets.Select(w => rects.TryGetValue(w.Id, out var r) ? w.At(g, r) : w)] };
    }

    /// <summary>
    /// Yeni widget ekler. <paramref name="at"/> verilirse oraya, verilmezse ilk boş yere konur; tercih edilen boy sığmazsa küçülür.
    /// Öbür yönde de boş yer varsa oraya yerleşir, oradaki widget'lar kıpırdamaz.
    /// </summary>
    public static (LayoutPage Page, string Id)? Add(LayoutPage page, WidgetType type, PageGrid g, CellRect? at = null, IReadOnlyDictionary<string, string>? options = null)
    {
        var id = NewId(type.Type, page.Widgets.Select(w => w.Id));
        var widget = new LayoutWidget { Id = id, Type = type.Type, Options = options };
        LayoutPage? next = null;
        if (at is not null) next = Arrange(page with { Widgets = [.. page.Widgets, widget] }, g, id, at);
        else if (Space(page, g, type) is { } r) next = page with { Widgets = [.. page.Widgets, widget.At(g, r)] };
        if (next is null) return null;
        return Space(next, g.Other(), type) is { } o ? (Set(next, id, w => w.At(g.Other(), o)), id) : (next, id);
    }

    /// <summary>Türün sığacağı ilk boş yer: önce tercih edilen boy, sonra küçülerek en küçük boya kadar.</summary>
    public static CellRect? Space(LayoutPage page, PageGrid g, WidgetType type) =>
        Largest([.. page.Widgets.Select(w => w.Rect(g)).OfType<CellRect>()], g, type.Size.For(g), type.Min, new(0, 0, 1, 1));

    /// <summary>Bırakılan noktanın altındaki widget yeri: tercih edilen boy ızgaranın içinde kalacak biçimde kaydırılır.</summary>
    public static CellRect Centered(PageGrid g, CellSize size, double col, double row) =>
        new(Math.Clamp((int)Math.Round(col - size.W / 2.0), 0, g.Cols() - size.W), Math.Clamp((int)Math.Round(row - size.H / 2.0), 0, g.Rows() - size.H), size.W, size.H);

    public static LayoutPage Set(LayoutPage page, string id, Func<LayoutWidget, LayoutWidget> f) =>
        page with { Widgets = [.. page.Widgets.Select(w => w.Id == id ? f(w) : w)] };

    public static LayoutPage Remove(LayoutPage page, string id) => page with { Widgets = [.. page.Widgets.Where(w => w.Id != id)] };

    public static LayoutDoc SetPage(LayoutDoc doc, LayoutPage page) => doc with { Pages = [.. doc.Pages.Select(p => p.Id == page.Id ? page : p)] };

    public static LayoutPage NewPage(LayoutDoc doc)
    {
        var n = 1;
        while (doc.Pages.Any(p => p.Title == $"Sayfa {n}")) n++;
        return new(NewId("sayfa", doc.Pages.Select(p => p.Id)), $"Sayfa {n}", "window", []);
    }

    public static LayoutDoc MovePage(LayoutDoc doc, string id, int by)
    {
        var pages = doc.Pages.ToList();
        var i = pages.FindIndex(p => p.Id == id);
        var to = Math.Clamp(i + by, 0, pages.Count - 1);
        if (i < 0 || to == i) return doc;
        var page = pages[i];
        pages.RemoveAt(i);
        pages.Insert(to, page);
        return doc with { Pages = pages };
    }

    /// <summary>Dosyadan gelen düzeni kullanılabilir kılar: ızgaraya sığmayan ya da üst üste binen yerler ve hiçbir yönde yeri kalmayan widget'lar atılır.</summary>
    public static LayoutDoc Clean(LayoutDoc? doc)
    {
        var pages = new List<LayoutPage>();
        foreach (var p in doc?.Pages ?? [])
        {
            if (p is null || pages.Count == MaxPages || string.IsNullOrWhiteSpace(p.Id) || pages.Any(o => o.Id == p.Id)) continue;
            var title = string.IsNullOrWhiteSpace(p.Title) ? "Sayfa" : p.Title.Trim();
            var widgets = new List<LayoutWidget>();
            foreach (var w in p.Widgets ?? [])
            {
                if (w is null || string.IsNullOrWhiteSpace(w.Id) || string.IsNullOrWhiteSpace(w.Type) || widgets.Any(o => o.Id == w.Id)) continue;
                var clean = w;
                foreach (var g in Enum.GetValues<PageGrid>())
                    if (w.Rect(g) is { } r && !(r.Fits(g) && Free(widgets.Select(o => o.Rect(g)).OfType<CellRect>(), r))) clean = clean.At(g, null);
                if (clean.Portrait is not null || clean.Landscape is not null) widgets.Add(clean);
            }
            pages.Add(new(p.Id, title.Length > MaxTitle ? title[..MaxTitle].TrimEnd() : title, WidgetTypes.PageIcons.Contains(p.Icon) ? p.Icon : "window", widgets));
        }
        return pages.Count == 0 ? WidgetTypes.DefaultLayout : new(1, pages);
    }

    private static bool Free(IEnumerable<CellRect> taken, CellRect r) => taken.All(t => !t.Overlaps(r));

    /// <summary>Üstüne binilen dikdörtgenin, <paramref name="cut"/> dışında kalan dört yanı.</summary>
    private static IEnumerable<CellRect> Trim(CellRect r, CellRect cut)
    {
        if (cut.X > r.X) yield return r with { W = cut.X - r.X };
        if (cut.X + cut.W < r.X + r.W) yield return r with { X = cut.X + cut.W, W = r.X + r.W - cut.X - cut.W };
        if (cut.Y > r.Y) yield return r with { H = cut.Y - r.Y };
        if (cut.Y + cut.H < r.Y + r.H) yield return r with { Y = cut.Y + cut.H, H = r.Y + r.H - cut.Y - cut.H };
    }

    private static CellRect? Nearest(IReadOnlyCollection<CellRect> taken, PageGrid g, CellSize size, CellRect near)
    {
        CellRect? best = null;
        var distance = int.MaxValue;
        for (var y = 0; y + size.H <= g.Rows(); y++)
            for (var x = 0; x + size.W <= g.Cols(); x++)
            {
                var d = Math.Abs(x - near.X) + Math.Abs(y - near.Y);
                var r = new CellRect(x, y, size.W, size.H);
                if (d < distance && Free(taken, r)) { best = r; distance = d; }
            }
        return best;
    }

    private static CellRect? Largest(IReadOnlyCollection<CellRect> taken, PageGrid g, CellSize max, CellSize min, CellRect near) =>
        (from w in Enumerable.Range(min.W, Math.Max(1, max.W - min.W + 1))
         from h in Enumerable.Range(min.H, Math.Max(1, max.H - min.H + 1))
         orderby w * h descending, w descending
         select Nearest(taken, g, new(w, h), near)).FirstOrDefault(r => r is not null);

    private static string NewId(string stem, IEnumerable<string> existing)
    {
        var used = existing.ToHashSet();
        for (var n = 1; ; n++) if (!used.Contains($"{stem}-{n}")) return $"{stem}-{n}";
    }
}
