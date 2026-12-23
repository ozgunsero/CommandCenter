using System.Buffers.Binary;
using System.Text;
using System.Threading.Channels;

namespace CommandCenter.PhoneMirror;

/// <summary>Görüntü üzerinde bir nokta. Boyut, telefonun o anki görüntü boyutuyla aynı değilse (dönerken) telefon olayı yok sayar.</summary>
public readonly record struct MirrorPoint(int X, int Y, int Width, int Height)
{
    /// <summary>Ortaya göre karşıdaki nokta: iki parmakla yakınlaştırmanın ikinci parmağı.</summary>
    public MirrorPoint Opposite => this with { X = Width - 1 - X, Y = Height - 1 - Y };
}

public enum TouchPhase : byte { Down = 0, Up = 1, Move = 2 }

/// <summary>Android KeyEvent kodları.</summary>
public enum PhoneKey { Home = 3, VolumeUp = 24, VolumeDown = 25, RecentApps = 187 }

/// <summary>
/// scrcpy 5.2 kontrol iletileri (ControlMessageReader.java). Sayılar büyük uçludur.
/// </summary>
internal static class ControlMessage
{
    /// <summary>Sunucunun ileti sınırı (256 KB) eksi başlık.</summary>
    public const int MaxText = (1 << 18) - 14;
    private const ushort KeyboardId = 1;

    public static byte[] Key(int keyCode, bool down)
    {
        var b = new byte[14];   // 0: INJECT_KEYCODE; yineleme ve değiştirici tuşlar 0
        b[1] = (byte)(down ? 0 : 1);
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(2), keyCode);
        return b;
    }

    public static byte[] Touch(TouchPhase phase, long pointer, MirrorPoint at)
    {
        var b = new byte[32];
        b[0] = 2;
        b[1] = (byte)phase;
        BinaryPrimitives.WriteInt64BigEndian(b.AsSpan(2), pointer);
        Position(b.AsSpan(10), at);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(22), phase == TouchPhase.Up ? (ushort)0 : ushort.MaxValue);   // basınç 0 ya da 1
        return b;   // düğme alanları 0: parmak
    }

    /// <summary>Tekerlek; bir çentik 1'dir, artı yukarı ve sağa.</summary>
    public static byte[] Scroll(MirrorPoint at, double horizontal, double vertical)
    {
        var b = new byte[21];
        b[0] = 3;
        Position(b.AsSpan(1), at);
        BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(13), Fixed(horizontal));
        BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(15), Fixed(vertical));
        return b;

        static short Fixed(double v) => (short)Math.Clamp(v / 16 * 0x8000, short.MinValue, short.MaxValue);   // [-16, 16] aralığı
    }

    public static byte[] BackOrWake(bool down) => [4, (byte)(down ? 0 : 1)];
    public static readonly byte[] Notifications = [5];
    public static byte[] Paste(byte[] utf8)
    {
        var b = new byte[14 + utf8.Length];   // sıra no 0: onay istenmez
        b[0] = 9;
        b[9] = 1;
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(10), utf8.Length);
        utf8.CopyTo(b, 14);
        return b;
    }
    public static byte[] ScreenPower(bool on) => [10, (byte)(on ? 1 : 0)];
    public static readonly byte[] Rotate = [11];
    public static readonly byte[] KeyboardSettings = [15];

    /// <summary>Sanal USB klavye ekler. Ad sabittir: telefon, seçilen klavye düzenini bu adla hatırlar.</summary>
    public static byte[] AddKeyboard()
    {
        var name = "CommandCenter"u8;
        var b = new byte[7 + 1 + name.Length + 2 + HidKeyboard.Descriptor.Length];
        b[0] = 12;
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(1), KeyboardId);
        b[7] = (byte)name.Length;
        name.CopyTo(b.AsSpan(8));
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(8 + name.Length), (ushort)HidKeyboard.Descriptor.Length);
        HidKeyboard.Descriptor.CopyTo(b.AsSpan(10 + name.Length));
        return b;
    }

    public static byte[] KeyboardReport(byte[] report)
    {
        var b = new byte[5 + report.Length];
        b[0] = 13;
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(1), KeyboardId);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(3), (ushort)report.Length);
        report.CopyTo(b, 5);
        return b;
    }

    private static void Position(Span<byte> b, MirrorPoint p)
    {
        BinaryPrimitives.WriteInt32BigEndian(b, p.X);
        BinaryPrimitives.WriteInt32BigEndian(b[4..], p.Y);
        BinaryPrimitives.WriteUInt16BigEndian(b[8..], (ushort)p.Width);
        BinaryPrimitives.WriteUInt16BigEndian(b[10..], (ushort)p.Height);
    }
}

/// <summary>
/// Bir oturumun telefona giden yolu. Çağrılar sıraya girer ve beklemez; oturum bitince sessizce yok sayılır.
/// Klavye durumu tek iş parçacığından (arayüz) kullanılmalıdır.
/// </summary>
public sealed class MirrorControl
{
    /// <summary>Fare ve ikinci (karşı) parmak; dokunmatik ekranın kendi parmak numaraları artıdır.</summary>
    private const long MouseFinger = -2, SecondFinger = -3;
    /// <summary>Bağlantı yetişemiyorsa ara hareketler atlanır; basma ve bırakma hiç atlanmaz.</summary>
    private const int MaxWaitingMoves = 60;

    private readonly Channel<byte[]> _out = Channel.CreateUnbounded<byte[]>(new() { SingleReader = true });
    private readonly HidKeyboard _keyboard = new();
    private readonly MirrorOptions _options;
    private int _waiting;

    /// <summary>Telefon sanal klavyeyi kabul ediyor mu? Etmiyorsa tuşlar gönderilmez, fare çalışır.</summary>
    public bool HasKeyboard { get; }

    internal MirrorControl(MirrorOptions options, bool keyboard)
    {
        _options = options;
        HasKeyboard = options.Control && keyboard;
        if (HasKeyboard) Send(ControlMessage.AddKeyboard());
    }

    // ── Dokunma ─────────────────────────────────────────────────────

    /// <param name="finger">Dokunmatik ekranda parmak numarası; farede null.</param>
    /// <param name="pinch">İkinci parmak karşıda, ters yönde hareket eder.</param>
    public void Touch(TouchPhase phase, MirrorPoint at, uint? finger = null, bool pinch = false)
    {
        if (!_options.Control || (phase == TouchPhase.Move && Volatile.Read(ref _waiting) > MaxWaitingMoves)) return;
        Send(ControlMessage.Touch(phase, finger ?? MouseFinger, at));
        if (pinch) Send(ControlMessage.Touch(phase, SecondFinger, at.Opposite));
    }

    public void Scroll(MirrorPoint at, double horizontal, double vertical) { if (_options.Control) Send(ControlMessage.Scroll(at, horizontal, vertical)); }

    // ── Telefon düğmeleri ───────────────────────────────────────────

    public void Press(PhoneKey key)
    {
        if (!_options.Control) return;
        Send(ControlMessage.Key((int)key, true));
        Send(ControlMessage.Key((int)key, false));
    }

    /// <summary>Geri; telefonun ekranı kapalıysa onu açar.</summary>
    public void Back()
    {
        if (!_options.Control) return;
        Send(ControlMessage.BackOrWake(true));
        Send(ControlMessage.BackOrWake(false));
    }

    public void ShowNotifications() { if (_options.Control) Send(ControlMessage.Notifications); }
    public void Rotate() { if (_options.Control) Send(ControlMessage.Rotate); }
    /// <summary>Yalnızca telefonun kendi ekranı kararır, yansıtma sürer. Oturum bitince ekran geri açılır.</summary>
    public void SetScreenPower(bool on) { if (_options.Control) Send(ControlMessage.ScreenPower(on)); }
    /// <summary>Telefonda fiziksel klavye ayarlarını açar (klavye düzeni seçimi).</summary>
    public void OpenKeyboardSettings() { if (HasKeyboard) Send(ControlMessage.KeyboardSettings); }

    // ── Klavye ──────────────────────────────────────────────────────

    /// <returns>false: bu tuş telefona gönderilmez.</returns>
    public bool KeyDown(int scanCode, bool extended, bool capsLock, bool numLock)
    {
        if (HidKeyboard.Usage(scanCode, extended) is not { } usage) return false;
        if (HasKeyboard) foreach (var r in _keyboard.Press(usage, capsLock, numLock)) Send(ControlMessage.KeyboardReport(r));
        return true;
    }

    public void KeyUp(int scanCode, bool extended)
    {
        if (HidKeyboard.Usage(scanCode, extended) is { } usage && _keyboard.Release(usage) is { } r) Send(ControlMessage.KeyboardReport(r));
    }

    /// <summary>Pencere odağı yitirince: telefonda basılı tuş kalmasın.</summary>
    public void ReleaseKeys() { if (_keyboard.ReleaseAll() is { } r) Send(ControlMessage.KeyboardReport(r)); }

    /// <summary>Sağ Alt (AltGr) basılıyken Alt birleşimleri telefonun karakterleridir, pencerenin kısayolu değil.</summary>
    public bool AltGrDown => _keyboard.AltGrDown;

    // ── Pano ────────────────────────────────────────────────────────

    /// <summary>Metni telefonun panosuna koyar ve odaktaki alana yapıştırır.</summary>
    /// <returns>false: metin 256 KB'tan uzun, gönderilmedi.</returns>
    public bool Paste(string text)
    {
        if (!_options.Clipboard) return false;
        var utf8 = Encoding.UTF8.GetBytes(text);
        if (utf8.Length > ControlMessage.MaxText) return false;
        Send(ControlMessage.Paste(utf8));
        return true;
    }

    // ── Kanal ───────────────────────────────────────────────────────

    private void Send(byte[] message)
    {
        if (_out.Writer.TryWrite(message)) Interlocked.Increment(ref _waiting);
    }

    /// <summary>Oturum süresince çalışır: sıradakileri yazar, telefonda kopyalanan metni <paramref name="copied"/> ile bildirir.</summary>
    internal async Task RunAsync(Stream s, Action<string> copied, CancellationToken ct)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task write = WriteAsync(s, end.Token), read = ReadAsync(s, copied, end.Token);
        try { await await Task.WhenAny(write, read); }
        finally
        {
            _out.Writer.TryComplete();
            await end.CancelAsync();
            try { await Task.WhenAll(write, read); } catch (Exception) { }   // asıl neden yukarıda
        }
    }

    private async Task WriteAsync(Stream s, CancellationToken ct)
    {
        await foreach (var m in _out.Reader.ReadAllAsync(ct))
        {
            Interlocked.Decrement(ref _waiting);
            await s.WriteAsync(m, ct);
        }
    }

    /// <summary>DeviceMessageWriter.java: 0 pano, 1 pano onayı (istemiyoruz), 2 klavye ışıkları (gerekmiyor).</summary>
    private static async Task ReadAsync(Stream s, Action<string> copied, CancellationToken ct)
    {
        var head = new byte[8];
        while (true)
        {
            await s.ReadExactlyAsync(head.AsMemory(0, 1), ct);
            switch (head[0])
            {
                case 0:
                    await s.ReadExactlyAsync(head.AsMemory(0, 4), ct);
                    var length = BinaryPrimitives.ReadUInt32BigEndian(head);
                    if (length > 1 << 18) throw ScrcpyStream.Bad($"pano {length}");
                    var text = new byte[length];
                    await s.ReadExactlyAsync(text, ct);
                    copied(Encoding.UTF8.GetString(text));
                    break;
                case 1:
                    await s.ReadExactlyAsync(head, ct);
                    break;
                case 2:
                    await s.ReadExactlyAsync(head.AsMemory(0, 4), ct);
                    await s.ReadExactlyAsync(new byte[BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(2))], ct);
                    break;
                default: throw ScrcpyStream.Bad($"ileti {head[0]}");
            }
        }
    }
}
