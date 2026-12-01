using System.Net;
using System.Net.Sockets;

namespace CommandCenter.Core.Net;

/// <summary>Kaynak IP filtresi (02-baglanti-eslestirme.md §5).</summary>
public sealed class AddressFilter
{
    private static readonly (IPAddress Net, int Bits)[] Private =
    [
        (IPAddress.Parse("10.0.0.0"), 8),
        (IPAddress.Parse("172.16.0.0"), 12),
        (IPAddress.Parse("192.168.0.0"), 16),
        (IPAddress.Parse("169.254.0.0"), 16),
        (IPAddress.Parse("fc00::"), 7),
        (IPAddress.Parse("fe80::"), 10),
    ];

    private static readonly (IPAddress Net, int Bits) Cgnat = (IPAddress.Parse("100.64.0.0"), 10);

    private readonly bool _allowRemote;
    private readonly List<(IPAddress Net, int Bits)> _extra = [];

    public AddressFilter(bool allowRemote, IEnumerable<string> extraCidrs)
    {
        _allowRemote = allowRemote;
        foreach (var c in extraCidrs)
            if (TryParseCidr(c, out var n)) _extra.Add(n);
    }

    public bool IsAllowed(IPAddress? ip)
    {
        if (ip is null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (Private.Any(n => InRange(ip, n))) return true;
        if (!_allowRemote) return false;
        return InRange(ip, Cgnat) || _extra.Any(n => InRange(ip, n));
    }

    public static bool TryParseCidr(string s, out (IPAddress Net, int Bits) result)
    {
        result = default;
        var parts = s.Trim().Split('/');
        if (!IPAddress.TryParse(parts[0], out var ip)) return false;
        var max = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        var bits = max;
        if (parts.Length == 2 && (!int.TryParse(parts[1], out bits) || bits < 0 || bits > max)) return false;
        result = (ip, bits);
        return true;
    }

    public static bool InRange(IPAddress ip, (IPAddress Net, int Bits) n)
    {
        if (ip.AddressFamily != n.Net.AddressFamily) return false;
        var a = ip.GetAddressBytes();
        var b = n.Net.GetAddressBytes();
        int full = n.Bits / 8, rem = n.Bits % 8;
        for (int i = 0; i < full; i++) if (a[i] != b[i]) return false;
        if (rem == 0) return true;
        var mask = (byte)(0xFF << (8 - rem));
        return (a[full] & mask) == (b[full] & mask);
    }
}
