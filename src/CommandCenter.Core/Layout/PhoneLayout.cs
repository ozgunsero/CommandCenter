using System.Text.Json;
using CommandCenter.Core.Config;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Core.Layout;

/// <summary>Sayfa kaydırılmaz: her yönün ızgarası ekrana sığar (dikey 6×12, yatay 12×6 hücre).</summary>
public enum PageGrid { Portrait, Landscape }

public static class PageGrids
{
    public static int Cols(this PageGrid g) => g == PageGrid.Portrait ? 6 : 12;
    public static int Rows(this PageGrid g) => g == PageGrid.Portrait ? 12 : 6;
    public static PageGrid Other(this PageGrid g) => g == PageGrid.Portrait ? PageGrid.Landscape : PageGrid.Portrait;
}

public sealed record CellSize(int W, int H);

/// <summary>Izgaradaki yer (hücre): sütun, satır, genişlik, yükseklik.</summary>
public sealed record CellRect(int X, int Y, int W, int H)
{
    public bool Overlaps(CellRect o) => X < o.X + o.W && o.X < X + W && Y < o.Y + o.H && o.Y < Y + H;
    public bool Contains(CellRect o) => o.X >= X && o.Y >= Y && o.X + o.W <= X + W && o.Y + o.H <= Y + H;
    public bool Fits(PageGrid g) => X >= 0 && Y >= 0 && W > 0 && H > 0 && X + W <= g.Cols() && Y + H <= g.Rows();
}

/// <summary>Sayfadaki bir widget. Yeri verilmeyen yönde görünmez.</summary>
public sealed record LayoutWidget
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public CellRect? Portrait { get; init; }
    public CellRect? Landscape { get; init; }
    public IReadOnlyDictionary<string, string>? Options { get; init; }

    public CellRect? Rect(PageGrid g) => g == PageGrid.Portrait ? Portrait : Landscape;
    public LayoutWidget At(PageGrid g, CellRect? r) => g == PageGrid.Portrait ? this with { Portrait = r } : this with { Landscape = r };
    public string? Option(string key) => Options is not null && Options.TryGetValue(key, out var v) ? v : WidgetTypes.Find(Type)?.Options.FirstOrDefault(o => o.Key == key)?.Default;
}

public sealed record LayoutPage(string Id, string Title, string Icon, IReadOnlyList<LayoutWidget> Widgets);

/// <summary>Telefonun sayfaları ve widget'ları; bu PC'ye bağlanan bütün telefonlarda aynıdır.</summary>
public sealed record LayoutDoc(int Version, IReadOnlyList<LayoutPage> Pages);

/// <param name="Group">Seçimin altında durduğu başlık (örn. Dijital, Analog).</param>
/// <param name="Size">Bu görünüm eklenirken türün boyu yerine denenen boy.</param>
public sealed record WidgetChoice(string Value, string Label, string? Group = null, WidgetSizes? Size = null);

/// <param name="Source">Seçenekler PC'den gelir: "macros", "apps" ya da "places" (şehir araması). Boşsa <paramref name="Choices"/> kullanılır.</param>
public sealed record WidgetOption(string Key, string Label, string Default, IReadOnlyList<WidgetChoice> Choices, string? Source = null);

public sealed record WidgetSizes(CellSize Portrait, CellSize Landscape)
{
    public CellSize For(PageGrid g) => g == PageGrid.Portrait ? Portrait : Landscape;
}

/// <summary>Bir widget türü. <paramref name="Min"/> dokunma hedeflerinin 48 dp kaldığı en küçük boy, <paramref name="Size"/> eklenirken denenen boydur.</summary>
/// <param name="Scope">Telefonda çalışması için cihaza verilmesi gereken izin.</param>
public sealed record WidgetType(string Type, string Title, string Description, string Icon, string Category, CellSize Min, WidgetSizes Size, IReadOnlyList<WidgetOption> Options, string? Scope = null)
{
    /// <summary>Widget'ın görünümleri; "look" adlı seçenektir. Tek görünümlü türlerde yoktur.</summary>
    public WidgetOption? Look => Options.FirstOrDefault(o => o.Key == "look");
    public WidgetType Sized(string? look) => Look?.Choices.FirstOrDefault(c => c.Value == look)?.Size is { } s ? this with { Size = s } : this;
}

/// <summary>contracts/widgets-v1.json: telefonun bildiği widget türleri, sayfa ikonları ve hazır düzen.</summary>
public static class WidgetTypes
{
    private sealed record Contract(IReadOnlyList<string> PageIcons, IReadOnlyList<WidgetType> Widgets, LayoutDoc DefaultLayout);
    private static readonly Contract Doc = Read();

    public static IReadOnlyList<WidgetType> All => Doc.Widgets;
    public static IReadOnlyList<string> PageIcons => Doc.PageIcons;
    public static LayoutDoc DefaultLayout => Doc.DefaultLayout;
    public static WidgetType? Find(string type) => All.FirstOrDefault(w => w.Type == type);

    private static Contract Read()
    {
        using var s = typeof(WidgetTypes).Assembly.GetManifestResourceStream("widgets-v1.json") ?? throw new InvalidOperationException("widgets-v1.json gömülü değil");
        return JsonSerializer.Deserialize<Contract>(s, ProtocolJson.Options)!;
    }
}

/// <summary>
/// Düzenin PC'deki kaydı. Kendi dosyasındadır: bozulursa PC kimliği ve eşleşmeler etkilenmez, her sürüklemede de
/// ağ ve uyarı ayarları yeniden uygulanmaz. Dosya yoksa hazır düzen geçerlidir.
/// </summary>
public sealed class PhoneLayoutStore
{
    private readonly Lock _gate = new();
    private readonly string _path;

    public LayoutDoc Current { get; private set; } = WidgetTypes.DefaultLayout;
    public bool IsDefault => ReferenceEquals(Current, WidgetTypes.DefaultLayout);
    public event Action? Changed;

    public PhoneLayoutStore(string path)
    {
        _path = path;
        if (!File.Exists(path)) return;
        try { Current = LayoutRules.Clean(JsonSerializer.Deserialize<LayoutDoc>(File.ReadAllText(path), ProtocolJson.Pretty)); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            try { File.Copy(path, path + ".bad", true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Save(LayoutDoc doc)
    {
        lock (_gate)
        {
            var clean = LayoutRules.Clean(doc);
            AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(clean, ProtocolJson.Pretty));
            Current = clean;
        }
        Changed?.Invoke();
    }

    /// <summary>Hazır düzene döner.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            File.Delete(_path);
            Current = WidgetTypes.DefaultLayout;
        }
        Changed?.Invoke();
    }
}
