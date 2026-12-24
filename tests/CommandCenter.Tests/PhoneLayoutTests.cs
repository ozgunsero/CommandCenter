using CommandCenter.Core.Layout;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Tests;

public class PhoneLayoutTests
{
    private static readonly PageGrid[] Grids = Enum.GetValues<PageGrid>();
    private static LayoutPage Page(string id) => WidgetTypes.DefaultLayout.Pages.Single(p => p.Id == id);
    private static CellRect? At(LayoutPage? p, string id, PageGrid g = PageGrid.Portrait) => p!.Widgets.Single(w => w.Id == id).Rect(g);
    private static LayoutPage Make(params (string Id, string Type, CellRect R)[] w) =>
        new("p", "P", "window", [.. w.Select(x => new LayoutWidget { Id = x.Id, Type = x.Type, Portrait = x.R })]);

    private static void AssertSound(LayoutPage p)
    {
        foreach (var g in Grids)
        {
            var rects = p.Widgets.Select(w => (w, R: w.Rect(g))).Where(x => x.R is not null).ToList();
            Assert.All(rects, x => Assert.True(x.R!.Fits(g), $"{x.w.Id} {x.R}"));
            for (var i = 0; i < rects.Count; i++)
                for (var j = i + 1; j < rects.Count; j++) Assert.False(rects[i].R!.Overlaps(rects[j].R!), $"{g}: {rects[i].w.Id} / {rects[j].w.Id}");
            Assert.All(rects, x => { var m = WidgetTypes.Find(x.w.Type)!.Min; Assert.True(x.R!.W >= m.W && x.R.H >= m.H, $"{x.w.Id} çok küçük: {x.R}"); });
        }
    }

    [Fact]
    public void DefaultLayoutIsSoundAndSurvivesCleaning()
    {
        Assert.Equal(33, WidgetTypes.All.Count);
        Assert.All(WidgetTypes.All, t => Assert.True(t.Scope is null || Scopes.IsKnown(t.Scope), t.Type));
        Assert.All(WidgetTypes.DefaultLayout.Pages, AssertSound);
        var clean = LayoutRules.Clean(WidgetTypes.DefaultLayout);
        Assert.Equal(WidgetTypes.DefaultLayout.Pages.SelectMany(p => p.Widgets).Select(w => (w.Id, w.Portrait, w.Landscape)),
            clean.Pages.SelectMany(p => p.Widgets).Select(w => (w.Id, w.Portrait, w.Landscape)));
        Assert.All(WidgetTypes.All, t => Assert.All(Grids, g => Assert.True(new CellRect(0, 0, t.Size.For(g).W, t.Size.For(g).H).Fits(g) && t.Size.For(g).W >= t.Min.W && t.Size.For(g).H >= t.Min.H, t.Type)));
        Assert.All(WidgetTypes.All.SelectMany(t => t.Options), o => Assert.True(o.Source is not null || o.Choices.Any(c => c.Value == o.Default), o.Key));
    }

    [Fact]
    public void LooksAreGroupedAndCarryTheirOwnSize()
    {
        var clock = WidgetTypes.Find("clock")!;
        Assert.Equal(["Dijital", "Analog"], clock.Look!.Choices.Select(c => c.Group).Distinct());
        Assert.All(WidgetTypes.All.Where(t => t.Look is not null), t => Assert.All(t.Look!.Choices, c =>
        {
            Assert.NotNull(c.Group);
            Assert.All(Grids, g => Assert.True(t.Sized(c.Value).Size.For(g) is var s && s.W >= t.Min.W && s.H >= t.Min.H && new CellRect(0, 0, s.W, s.H).Fits(g), c.Value));
        }));
        var added = LayoutRules.Add(new("p", "P", "apps", []), clock.Sized("analog"), PageGrid.Portrait, null, new Dictionary<string, string> { ["look"] = "analog" })!.Value;
        var w = added.Page.Widgets.Single();
        Assert.Equal(("analog", new CellRect(0, 0, 3, 3)), (w.Option("look"), w.Portrait));
        Assert.Same(clock, clock.Sized("yok"));
        Assert.Equal("digital", new LayoutWidget { Id = "a", Type = "clock" }.Option("look"));
    }

    [Fact]
    public void MovingOntoAnEqualWidgetSwapsThem()
    {
        var p = LayoutRules.Arrange(Page("panel"), PageGrid.Portrait, "cpu", new(3, 3, 3, 3));
        Assert.Equal(new(3, 3, 3, 3), At(p, "cpu"));
        Assert.Equal(new(0, 0, 3, 3), At(p, "disk"));
        Assert.Equal(new(0, 0, 3, 4), At(p, "cpu", PageGrid.Landscape));   // öbür yön değişmez
        AssertSound(p!);
    }

    [Fact]
    public void MovingAWideWidgetOverTwoSmallOnesSwapsTheGroup()
    {
        var p = LayoutRules.Arrange(Make(("net", "chart", new(0, 0, 6, 3)), ("a", "gauge", new(0, 3, 3, 3)), ("b", "gauge", new(3, 3, 3, 3))), PageGrid.Portrait, "net", new(0, 3, 6, 3));
        Assert.Equal((new(0, 0, 3, 3), new(3, 0, 3, 3)), (At(p, "a"), At(p, "b")));
    }

    [Fact]
    public void MovingPastADifferentSizedWidgetKeepsItsSize()
    {
        var p = LayoutRules.Arrange(Make(("net", "network", new(0, 6, 6, 2)), ("big", "apps", new(0, 8, 6, 4))), PageGrid.Portrait, "net", new(0, 10, 6, 2));
        Assert.Equal(new(0, 6, 6, 4), At(p, "big"));
    }

    [Fact]
    public void GrowingShrinksTheNeighbourInPlaceDownToItsMinimum()
    {
        var page = Page("panel");
        var p = LayoutRules.Arrange(page, PageGrid.Portrait, "cpu", new(0, 0, 4, 3));
        Assert.Equal(new(4, 0, 2, 3), At(p, "gpu"));
        AssertSound(p!);
        Assert.Null(LayoutRules.Arrange(page, PageGrid.Portrait, "cpu", new(0, 0, 5, 3)));       // GPU 1 sütuna iner, başka yer de yok
        Assert.Null(LayoutRules.Arrange(page, PageGrid.Portrait, "cpu", new(4, 0, 3, 3)));       // ızgaradan taşar
        Assert.Null(LayoutRules.Arrange(page, PageGrid.Portrait, "yok", new(0, 0, 3, 3)));
    }

    /// <summary>Hazır düzendeki her widget'ın her yere taşınması ve her boya getirilmesi ya sağlam bir sayfa verir ya da reddedilir.</summary>
    [Fact]
    public void EveryMoveAndResizeLeavesASoundPage()
    {
        var accepted = 0;
        foreach (var page in WidgetTypes.DefaultLayout.Pages)
            foreach (var g in Grids)
                foreach (var w in page.Widgets.Where(w => w.Rect(g) is not null))
                {
                    var min = WidgetTypes.Find(w.Type)!.Min; var now = w.Rect(g)!;
                    var targets = (from x in Enumerable.Range(0, g.Cols()) from y in Enumerable.Range(0, g.Rows()) select now with { X = x, Y = y })
                        .Concat(from ww in Enumerable.Range(min.W, g.Cols()) from h in Enumerable.Range(min.H, g.Rows()) select now with { W = ww, H = h });
                    foreach (var t in targets)
                        if (LayoutRules.Arrange(page, g, w.Id, t) is { } next)
                        {
                            accepted++;
                            Assert.Equal(t, At(next, w.Id, g));
                            Assert.Equal(page.Widgets.Select(x => x.Rect(g.Other())), next.Widgets.Select(x => x.Rect(g.Other())));
                            AssertSound(next);
                        }
                }
        Assert.True(accepted > 200, $"{accepted}");
    }

    [Fact]
    public void AddingUsesFreeSpaceInBothOrientations()
    {
        var gauge = WidgetTypes.Find("gauge")!;
        var (page, id) = LayoutRules.Add(new("p", "P", "window", []), gauge, PageGrid.Landscape)!.Value;
        Assert.Equal((new(0, 0, 3, 3), new(0, 0, 3, 3)), (At(page, id), At(page, id, PageGrid.Landscape)));
        var second = LayoutRules.Add(page, gauge, PageGrid.Portrait)!.Value;
        Assert.NotEqual(id, second.Id);
        Assert.Equal(new(3, 0, 3, 3), At(second.Page, second.Id));

        // Yatayda sistem widget'ı yok ama yer de yok: yalnızca bulunduğu yönde eklenir ve oradakiler kıpırdamaz.
        Assert.Null(LayoutRules.Add(Page("panel"), gauge, PageGrid.Portrait));
        var roomy = LayoutRules.Remove(Page("panel"), "system");
        var added = LayoutRules.Add(roomy, WidgetTypes.Find("clock")!, PageGrid.Portrait)!.Value;
        Assert.Equal(new(0, 10, 3, 2), At(added.Page, added.Id));
        Assert.Null(At(added.Page, added.Id, PageGrid.Landscape));
        AssertSound(added.Page);
    }

    [Fact]
    public void DroppingANewWidgetMakesRoomWhereItLands()
    {
        var p = Make(("a", "network", new(0, 0, 6, 2)));
        var at = LayoutRules.Centered(PageGrid.Portrait, new(3, 3), 1.2, 0.4);
        Assert.Equal(new(0, 0, 3, 3), at);
        var added = LayoutRules.Add(p, WidgetTypes.Find("gauge")!, PageGrid.Portrait, at)!.Value;
        Assert.Equal(at, At(added.Page, added.Id));
        AssertSound(added.Page);
        Assert.Equal(new(3, 9, 3, 3), LayoutRules.Centered(PageGrid.Portrait, new(3, 3), 6, 12));
    }

    [Fact]
    public void CleaningDropsWhatThePhoneCannotDraw()
    {
        var w = new LayoutWidget { Id = "a", Type = "gauge", Portrait = new(0, 0, 3, 3) };
        var doc = LayoutRules.Clean(new(7, [
            new("p", "  Çok ama çok uzun bir sayfa adı ", "yok-böyle-ikon", [w, w with { Portrait = new(3, 0, 3, 3) }, w with { Id = "over" }, w with { Id = "out", Portrait = new(5, 0, 3, 3), Landscape = new(0, 0, 3, 3) }, w with { Id = "future", Type = "touchpad", Portrait = new(0, 6, 6, 6) }]),
            new("p", "Yinelenen", "window", []),
        ]));
        var page = Assert.Single(doc.Pages);
        Assert.Equal(["a", "out", "future"], page.Widgets.Select(x => x.Id));
        Assert.Null(page.Widgets[1].Portrait);
        Assert.True(page.Title.Length <= LayoutRules.MaxTitle);
        Assert.Equal("window", page.Icon);
        Assert.Same(WidgetTypes.DefaultLayout, LayoutRules.Clean(new(1, [])));
        Assert.Same(WidgetTypes.DefaultLayout, LayoutRules.Clean(null));
    }

    [Fact]
    public void PagesMoveAndGetUniqueNames()
    {
        var d = WidgetTypes.DefaultLayout;
        Assert.Equal(["kontrol", "panel", "ekran", "gonder"], LayoutRules.MovePage(d, "panel", 1).Pages.Select(p => p.Id));
        Assert.Same(d, LayoutRules.MovePage(d, "panel", -1));
        var one = LayoutRules.NewPage(d);
        var two = LayoutRules.NewPage(d with { Pages = [.. d.Pages, one] });
        Assert.Equal(("Sayfa 1", "Sayfa 2"), (one.Title, two.Title));
        Assert.NotEqual(one.Id, two.Id);
    }

    [Fact]
    public void StoreKeepsTheLayoutAndSurvivesABrokenFile()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("cc-layout").FullName, "phone-layout.json");
        var store = new PhoneLayoutStore(path);
        Assert.True(store.IsDefault);
        var changes = 0;
        store.Changed += () => changes++;
        store.Save(LayoutRules.SetPage(store.Current, LayoutRules.Set(Page("panel"), "cpu", w => w with { Options = new Dictionary<string, string> { ["source"] = "ram", ["Key_Case"] = "x" } })));

        var again = new PhoneLayoutStore(path);
        Assert.False(again.IsDefault);
        var cpu = again.Current.Pages[0].Widgets[0];
        Assert.Equal(("ram", "load", "x"), (cpu.Option("source"), cpu.Option("mode"), cpu.Option("Key_Case")));

        store.Reset();
        Assert.True(store.IsDefault && !File.Exists(path) && changes == 2);

        File.WriteAllText(path, "{ bozuk");
        Assert.True(new PhoneLayoutStore(path).IsDefault);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Fact]
    public void PlacesAreReadAndWrittenForThePhone()
    {
        var found = Places.Parse("""{"results":[{"name":"Berlin","latitude":52.52437,"longitude":13.41053,"country":"Almanya","admin1":"Land Berlin"},{"name":"Berlin","latitude":44.46867,"longitude":-71.18508,"country":"Amerika Birleşik Devletleri","admin1":"New Hampshire"},{"name":"X","latitude":1,"longitude":2}]}""");
        Assert.Equal(["Berlin · Land Berlin, Almanya", "Berlin · New Hampshire, Amerika Birleşik Devletleri", "X"], found.Select(p => p.ToString()));
        Assert.Equal("52.52,13.41,Berlin", found[0].Value);
        Assert.Equal("Washington, D.C.", Place.NameOf("38.9,-77.04,Washington, D.C."));
        Assert.All(new[] { null, "", "Ankara", "1,2," }, v => Assert.Null(Place.NameOf(v)));
        Assert.Empty(Places.Parse("""{"generationtime_ms":0.2}"""));
    }
}
