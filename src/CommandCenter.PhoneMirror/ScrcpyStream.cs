using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace CommandCenter.PhoneMirror;

/// <summary>Görüntü akışını alan taraf. Çağrılar tek sıradan gelir.</summary>
public interface IMirrorSink
{
    /// <summary>Yeni yakalama oturumu: ilk bağlantıda ve telefon her döndüğünde.</summary>
    void Session(int width, int height);
    /// <summary>Bir H.264 erişim birimi (gerekliyse başında SPS/PPS ile). Veri yalnızca çağrı süresince geçerlidir.</summary>
    void Packet(ReadOnlySpan<byte> h264, long ptsMicroseconds);
}

internal readonly record struct ScrcpyHeader(bool IsSession, int Width, int Height, bool IsConfig, bool IsKeyFrame, long Pts, uint Size)
{
    public const int Length = 12;

    /// <summary>scrcpy 5.2 başlığı (doc/develop.md → "Video and audio"; demuxer.c). İlk bit 1 ise oturum, 0 ise kare.</summary>
    public static ScrcpyHeader Parse(ReadOnlySpan<byte> h)
    {
        if ((h[0] & 0x80) != 0)
            return new(true, BinaryPrimitives.ReadInt32BigEndian(h[4..]), BinaryPrimitives.ReadInt32BigEndian(h[8..]), false, false, 0, 0);
        var flags = BinaryPrimitives.ReadUInt64BigEndian(h);
        return new(false, 0, 0, (flags & 1UL << 62) != 0, (flags & 1UL << 61) != 0, (long)(flags & ((1UL << 61) - 1)), BinaryPrimitives.ReadUInt32BigEndian(h[8..]));
    }
}

/// <summary>scrcpy görüntü soketinin okuyucusu.</summary>
internal static class ScrcpyStream
{
    private const uint H264 = 0x68323634;      // "h264"
    private const uint MaxPacket = 64 << 20;   // scrcpy istemcisindeki sınır
    private const int MaxSide = 8192;
    private const int NameLength = 64;

    /// <returns>Telefonun bildirdiği ad.</returns>
    public static async Task<string> ReadStartAsync(Stream s, CancellationToken ct)
    {
        var buf = new byte[NameLength + 4];
        await s.ReadExactlyAsync(buf, ct);
        var codec = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(NameLength));
        if (codec != H264) throw new MirrorException(MirrorFailure.ServerFailed, $"codec 0x{codec:x8}");   // 0/1: sunucu akışı kapattı
        var name = buf.AsSpan(0, NameLength);
        var end = name.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? name : name[..end]);
    }

    /// <summary>Akış bitene kadar okur. Bağlantı kapanınca <see cref="EndOfStreamException"/> atar.</summary>
    public static async Task PumpAsync(Stream s, IMirrorSink sink, CancellationToken ct)
    {
        var header = new byte[ScrcpyHeader.Length];
        var pool = ArrayPool<byte>.Shared;
        var buf = pool.Rent(256 << 10);
        var config = 0;          // buf'ın başında bekleyen SPS/PPS
        var started = false;
        try
        {
            while (true)
            {
                await s.ReadExactlyAsync(header, ct);
                var h = ScrcpyHeader.Parse(header);
                if (h.IsSession)
                {
                    if (h.Width is <= 0 or > MaxSide || h.Height is <= 0 or > MaxSide) throw Bad($"boyut {h.Width}×{h.Height}");
                    sink.Session(h.Width, h.Height);
                    started = true;
                    config = 0;
                    continue;
                }
                if (!started) throw Bad("oturumdan önce kare");
                if (h.Size is 0 or > MaxPacket) throw Bad($"paket {h.Size}");
                var size = (int)h.Size;
                if (config + size > buf.Length)
                {
                    var bigger = pool.Rent(config + size);
                    buf.AsSpan(0, config).CopyTo(bigger);
                    pool.Return(buf);
                    buf = bigger;
                }
                await s.ReadExactlyAsync(buf.AsMemory(config, size), ct);
                // SPS/PPS tek başına kare değildir; çözücüye bir sonraki kareyle birlikte gider (scrcpy packet_merger).
                if (h.IsConfig) { config += size; continue; }
                sink.Packet(buf.AsSpan(0, config + size), h.Pts);
                config = 0;
            }
        }
        finally { pool.Return(buf); }

        static MirrorException Bad(string what) => new(MirrorFailure.ServerFailed, $"Beklenmeyen akış: {what}");
    }
}
