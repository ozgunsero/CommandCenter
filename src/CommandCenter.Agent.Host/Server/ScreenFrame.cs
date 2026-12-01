using System.Buffers.Binary;

namespace CommandCenter.Agent.Host.Server;

/// <summary>
/// İkili WS çerçevesi (little-endian, 04-protokol.md §8):
/// 0 u8 magic=0xCB · 1 u8 tür=0x01 · 2 u16 stream_id · 4 u32 seq · 8 u64 ts_ms · 16 u16 w · 18 u16 h ·
/// 20 u8 format (1=jpeg) · 21..23 ayrılmış · 24.. görüntü baytları
/// </summary>
public static class ScreenFrame
{
    public const int HeaderSize = 24;

    public static byte[] Encode(int streamId, uint seq, long tsMs, int width, int height, byte[] jpeg)
    {
        var buf = new byte[HeaderSize + jpeg.Length];
        var s = buf.AsSpan();
        s[0] = 0xCB; s[1] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(s[2..], (ushort)streamId);
        BinaryPrimitives.WriteUInt32LittleEndian(s[4..], seq);
        BinaryPrimitives.WriteUInt64LittleEndian(s[8..], (ulong)tsMs);
        BinaryPrimitives.WriteUInt16LittleEndian(s[16..], (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(s[18..], (ushort)height);
        s[20] = 1;
        jpeg.CopyTo(buf, HeaderSize);
        return buf;
    }
}
