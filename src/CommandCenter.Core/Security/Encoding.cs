using System.Security.Cryptography;
using System.Text;

namespace CommandCenter.Core.Security;

public static class Base64Url
{
    public static string Encode(ReadOnlySpan<byte> data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Decode(string s)
    {
        if (string.IsNullOrEmpty(s)) return [];
        var b = s.Replace('-', '+').Replace('_', '/');
        b += (b.Length % 4) switch { 2 => "==", 3 => "=", 0 => "", _ => throw new FormatException("geçersiz base64url") };
        return Convert.FromBase64String(b);
    }

    public static bool TryDecode(string? s, out byte[] bytes)
    {
        try { bytes = Decode(s ?? ""); return s is not null; }
        catch (FormatException) { bytes = []; return false; }
    }
}

public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }
}

public static class Ids
{
    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>ULID (26 karakter, Crockford base32), zamana göre sıralanabilir.</summary>
    public static string Ulid()
    {
        Span<byte> b = stackalloc byte[16];
        var ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        for (int i = 5; i >= 0; i--) { b[i] = (byte)(ms & 0xFF); ms >>= 8; }
        RandomNumberGenerator.Fill(b[6..]);
        var value = new System.Numerics.BigInteger(b, isUnsigned: true, isBigEndian: true);
        var chars = new char[26];
        for (int i = 25; i >= 0; i--)
        {
            chars[i] = Crockford[(int)(value % 32)];
            value /= 32;
        }
        return new string(chars);
    }

    public static string DeviceId() => "d_" + Ulid();
    public static string TransferId() => "tr_" + Ulid();
    public static string SessionId() => "s_" + Ulid();
    public static string PcId() => Base32.Encode(RandomNumberGenerator.GetBytes(10)); // 80 bit → 16 karakter
    public static string Random(int bytes) => Base64Url.Encode(RandomNumberGenerator.GetBytes(bytes));
}
