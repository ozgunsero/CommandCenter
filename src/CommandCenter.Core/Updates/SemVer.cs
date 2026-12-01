using System.Globalization;

namespace CommandCenter.Core.Updates;

/// <summary>Basit sürüm: "v0.4.2", "0.4.2", "0.4.2-beta.1". Ön sürüm etiketi, aynı sürümün kararlısından küçüktür.</summary>
public readonly record struct SemVer(int Major, int Minor, int Patch, string? Pre) : IComparable<SemVer>
{
    public static bool TryParse(string? text, out SemVer v)
    {
        v = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().TrimStart('v', 'V');
        var plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        string? pre = null;
        var dash = s.IndexOf('-');
        if (dash >= 0) { pre = s[(dash + 1)..]; s = s[..dash]; }
        var parts = s.Split('.');
        if (parts.Length is < 2 or > 4) return false;
        int P(int i) => i < parts.Length && int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : (i < parts.Length ? -1 : 0);
        var (a, b, c) = (P(0), P(1), P(2));
        if (a < 0 || b < 0 || c < 0) return false;
        v = new SemVer(a, b, c, string.IsNullOrEmpty(pre) ? null : pre);
        return true;
    }

    public static SemVer Parse(string text) => TryParse(text, out var v) ? v : throw new FormatException($"geçersiz sürüm: {text}");

    public int CompareTo(SemVer o)
    {
        var c = Major.CompareTo(o.Major);
        if (c == 0) c = Minor.CompareTo(o.Minor);
        if (c == 0) c = Patch.CompareTo(o.Patch);
        if (c != 0) return c;
        if (Pre is null && o.Pre is null) return 0;
        if (Pre is null) return 1;
        if (o.Pre is null) return -1;
        return string.CompareOrdinal(Pre, o.Pre);
    }

    public static bool operator >(SemVer a, SemVer b) => a.CompareTo(b) > 0;
    public static bool operator <(SemVer a, SemVer b) => a.CompareTo(b) < 0;
    public static bool operator >=(SemVer a, SemVer b) => a.CompareTo(b) >= 0;
    public static bool operator <=(SemVer a, SemVer b) => a.CompareTo(b) <= 0;

    public override string ToString() => Pre is null ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{Pre}";
}
