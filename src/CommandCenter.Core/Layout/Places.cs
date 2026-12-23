using System.Globalization;
using System.Text.Json;

namespace CommandCenter.Core.Layout;

/// <summary>Hava durumu widget'ının yeri. Seçenekte "enlem,boylam,ad" olarak durur; telefon bunu okur (Weather.kt).</summary>
/// <param name="Region">Aynı adlı yerleri ayıran il ve ülke; yalnızca seçerken görünür.</param>
public sealed record Place(double Lat, double Lon, string Name, string Region)
{
    /// <summary>İki basamak (yaklaşık 1 km) hava için yeter; daha kesin konum yazılmaz.</summary>
    public string Value => string.Create(CultureInfo.InvariantCulture, $"{Lat:0.##},{Lon:0.##},{Name}");
    public static string? NameOf(string? value) => value?.Split(',', 3) is [_, _, { Length: > 0 } name] ? name : null;
    public override string ToString() => Region.Length > 0 ? $"{Name} · {Region}" : Name;
}

/// <summary>Şehir ve ilçe arama (Open-Meteo.com; GeoNames verisi). İnternete yalnızca yazılan ad gider.</summary>
public static class Places
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<IReadOnlyList<Place>> FindAsync(string text, CancellationToken ct = default)
    {
        var name = text.Trim();
        if (name.Length < 2) return [];
        return Parse(await Http.GetStringAsync($"https://geocoding-api.open-meteo.com/v1/search?count=8&language=tr&format=json&name={Uri.EscapeDataString(name)}", ct));
    }

    public static IReadOnlyList<Place> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results)) return [];
        return [.. results.EnumerateArray().Select(r =>
        {
            string? Text(string key) => r.TryGetProperty(key, out var v) ? v.GetString() : null;
            var name = Text("name")!;
            return new Place(r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble(), name,
                string.Join(", ", new[] { Text("admin1"), Text("country") }.Where(x => !string.IsNullOrEmpty(x) && x != name)));
        }).DistinctBy(p => p.ToString())];
    }
}
