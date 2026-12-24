using System.Buffers.Binary;
using System.Threading.Channels;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Agent.Host.Server;

public abstract record PhoneScreenItem;
/// <summary>Telefon kullanıcısına soruyor. <paramref name="InNotification"/>: uygulama açık değil, soru bildirimde bekliyor.</summary>
public sealed record PhoneScreenAsking(bool InNotification) : PhoneScreenItem;
/// <summary>Bir H.264 erişim birimi (Annex B); anahtar karelerde başında SPS/PPS vardır.</summary>
public sealed record PhoneScreenFrame(uint Seq, long PtsMicroseconds, int Width, int Height, bool IsKeyFrame, ReadOnlyMemory<byte> H264) : PhoneScreenItem
{
    private const int HeaderSize = 24, MaxSide = 8192;

    /// <summary>
    /// İkili WS çerçevesi (little-endian, 04-protokol.md §8.1): 0 u8 0xCB · 1 u8 tür=0x02 · 2 u16 stream_id · 4 u32 seq · 8 u64 pts_us ·
    /// 16 u16 w · 18 u16 h · 20 u8 format (3=h264) · 21 u8 bayraklar (bit 0: anahtar kare) · 22..23 ayrılmış · 24.. veri
    /// </summary>
    internal static PhoneScreenFrame? Parse(ReadOnlyMemory<byte> data, out int streamId)
    {
        streamId = 0;
        var h = data.Span;
        if (h.Length <= HeaderSize || h[0] != 0xCB || h[1] != 0x02 || h[20] != 3) return null;
        streamId = BinaryPrimitives.ReadUInt16LittleEndian(h[2..]);
        var (w, y) = (BinaryPrimitives.ReadUInt16LittleEndian(h[16..]), BinaryPrimitives.ReadUInt16LittleEndian(h[18..]));
        if (w is 0 or > MaxSide || y is 0 or > MaxSide) return null;
        return new(BinaryPrimitives.ReadUInt32LittleEndian(h[4..]), (long)BinaryPrimitives.ReadUInt64LittleEndian(h[8..]), w, y, (h[21] & 1) != 0, data[HeaderSize..]);
    }
}

/// <summary>
/// Bağlı bir telefonun kendi ekranını, var olan bağlantısından göndermesi. <see cref="ReadAsync"/> bitince neden <see cref="EndReason"/>'dadır:
/// telefonun bildirdiği neden ya da "disconnected", "replaced", "no_answer", "overflow".
/// </summary>
public sealed class PhoneScreenStream : IDisposable
{
    private const int Capacity = 64;   // telefon en çok 8 onaysız kare yollar; dolarsa karşı taraf kurala uymuyordur
    private readonly Channel<PhoneScreenItem> _items = Channel.CreateBounded<PhoneScreenItem>(Capacity);
    private readonly Func<Envelope, Task> _send;
    private readonly Timer _answer;
    private readonly Lock _gate = new();

    public int StreamId { get; }
    /// <summary>İzin verildi; telefon artık en geç 3 saniyede bir mesaj gönderir.</summary>
    internal bool IsLive { get; private set; }
    public string? EndReason { get; private set; }
    /// <summary>Telefonun kendi hata iletisi.</summary>
    public string? EndMessage { get; private set; }

    internal PhoneScreenStream(int streamId, Func<Envelope, Task> send, TimeSpan answerLimit)
    {
        (StreamId, _send) = (streamId, send);
        _answer = new Timer(_ => End("no_answer", tellPhone: true), null, answerLimit, Timeout.InfiniteTimeSpan);
    }

    public IAsyncEnumerable<PhoneScreenItem> ReadAsync(CancellationToken ct) => _items.Reader.ReadAllAsync(ct);

    /// <summary>Kare işlendi. Telefon onaysız kareleri sınırladığı için her kare onaylanmalıdır.</summary>
    public Task AckAsync(uint seq) => _send(Envelope.Evt(Ops.PhoneScreenAck, new PhoneScreenAck(StreamId, seq)));

    internal void OnState(PhoneScreenState s)
    {
        if (s.StreamId != StreamId) return;
        Answered();
        if (s.State == "ended") End(s.Reason ?? "stopped", s.Message);
        else if (s.State == "live") IsLive = true;
        else if (s.State == "asking") Add(new PhoneScreenAsking(s.Reason == "notification"));
    }

    internal void Add(PhoneScreenItem item)
    {
        Answered();
        if (!_items.Writer.TryWrite(item)) End("overflow", tellPhone: true);
    }

    private void Answered()
    {
        lock (_gate) if (EndReason is null) _answer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    internal void End(string reason, string? message = null, bool tellPhone = false)
    {
        lock (_gate)
        {
            if (EndReason is not null) return;
            (EndReason, EndMessage) = (reason, message);
            _answer.Dispose();
        }
        _items.Writer.TryComplete();
        if (tellPhone) _ = _send(Envelope.Evt(Ops.PhoneScreenStop, new PhoneScreenStop(StreamId)));
    }

    /// <summary>PC'deki pencere kapandı: telefon paylaşımı durdurur.</summary>
    public void Dispose() => End("closed", tellPhone: true);
}
