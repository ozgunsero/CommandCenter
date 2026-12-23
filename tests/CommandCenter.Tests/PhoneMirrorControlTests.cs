using CommandCenter.PhoneMirror;
using CommandCenter.PhoneMirror.Audio;

namespace CommandCenter.Tests;

/// <summary>Beklenen baytlar scrcpy 5.2'nin ControlMessageReader.java'sından elle çıkarıldı.</summary>
public class PhoneMirrorControlMessageTests
{
    private static readonly MirrorPoint At = new(100, 200, 1080, 2400);

    private static void Is(string hex, byte[] message) => Assert.Equal(hex.Replace(" ", ""), Convert.ToHexString(message));

    [Fact]
    public void MessagesMatchTheServersFormat()
    {
        Is("00 00 00000003 00000000 00000000", ControlMessage.Key(3, true));
        Is("00 01 000000BB 00000000 00000000", ControlMessage.Key((int)PhoneKey.RecentApps, false));
        Is("02 00 FFFFFFFFFFFFFFFE 00000064 000000C8 0438 0960 FFFF 00000000 00000000", ControlMessage.Touch(TouchPhase.Down, -2, At));
        Is("02 01 0000000000000007 00000064 000000C8 0438 0960 0000 00000000 00000000", ControlMessage.Touch(TouchPhase.Up, 7, At));
        Is("03 00000064 000000C8 0438 0960 0000 0800 00000000", ControlMessage.Scroll(At, 0, 1));      // 1/16 × 0x8000
        Is("03 00000064 000000C8 0438 0960 F000 7FFF 00000000", ControlMessage.Scroll(At, -2, 99));    // aralığa sıkıştırılır
        Is("09 0000000000000000 01 00000003 61C49F", ControlMessage.Paste([0x61, 0xC4, 0x9F]));
        Is("0A 00", ControlMessage.ScreenPower(false));
        Is("0D 0001 0008 0200040000000000", ControlMessage.KeyboardReport([2, 0, 4, 0, 0, 0, 0, 0]));
    }

    [Fact]
    public void KeyboardIsAddedWithItsNameAndDescriptor()
    {
        var m = ControlMessage.AddKeyboard();
        Is("0C 0001 0000 0000 0D 436F6D6D616E6443656E746572 003F 05010906A101", m[..29]);
        Assert.Equal(23 + 63, m.Length);
        Assert.Equal(0xC0, m[^1]);
    }
}

public class PhoneMirrorKeyboardTests
{
    private const byte Ctrl = 0xE0, Shift = 0xE1, AltGr = 0xE6, A = 0x04, Q = 0x14;
    private readonly HidKeyboard _k = new();

    private string[] Press(byte usage, bool caps = false, bool num = false) => [.. _k.Press(usage, caps, num).Select(Convert.ToHexString)];
    private string? Release(byte usage) => _k.Release(usage) is { } r ? Convert.ToHexString(r) : null;

    [Theory]
    [InlineData(0x1E, false, A)]
    [InlineData(0x1A, false, 0x2F)]    // Türkçe Q'da ğ
    [InlineData(0x27, false, 0x33)]    // ş
    [InlineData(0x17, false, 0x0C)]    // ı
    [InlineData(0x56, false, 0x64)]    // <
    [InlineData(0x1C, true, 0x58)]     // sayı takımı Enter
    [InlineData(0x48, true, 0x52)]     // yukarı ok
    [InlineData(0x48, false, 0x60)]    // sayı takımı 8
    [InlineData(0x38, true, AltGr)]
    [InlineData(0x57, false, 0x44)]
    public void PlaceOnTheKeyboardIsKept(int scan, bool extended, int usage) => Assert.Equal((byte)usage, HidKeyboard.Usage(scan, extended));

    [Theory]
    [InlineData(0x38, false)]   // sol Alt: pencerenin kısayolları
    [InlineData(0x5B, true)]    // Windows tuşu
    [InlineData(0x30, true)]    // PC'nin sesini açma
    [InlineData(0x37, true)]    // Print Screen
    [InlineData(0, false)]
    [InlineData(0xFF, false)]
    public void KeysOfThePcStayOnThePc(int scan, bool extended) => Assert.Null(HidKeyboard.Usage(scan, extended));

    [Fact]
    public void KeysAreHeldUntilReleasedAndRepeatsAreNotSent()
    {
        Assert.Equal(["0200000000000000"], Press(Shift));
        Assert.Equal(["0200040000000000"], Press(A));
        Assert.Empty(Press(A));
        Assert.Equal("0000040000000000", Release(Shift));
        Assert.Equal("0000000000000000", Release(A));
        Assert.Null(Release(A));
        Assert.Null(_k.ReleaseAll());
        Press(Ctrl);
        Assert.Equal("0000000000000000", Convert.ToHexString(_k.ReleaseAll()!));
    }

    [Fact]
    public void AltGrIsNotSentAsCtrlAlt()
    {
        // Windows'un AltGr+Q sırası: sol Ctrl, sağ Alt, Q; basılı tutunca ilk ikisi yinelenir.
        Assert.Equal(["0100000000000000"], Press(Ctrl));
        Assert.Equal(["4000000000000000"], Press(AltGr));
        Assert.True(_k.AltGrDown);
        Assert.Empty(Press(Ctrl));
        Assert.Equal(["4000140000000000"], Press(Q));
        Assert.Null(Release(Ctrl));
        Assert.Equal("0000140000000000", Release(AltGr));
    }

    [Fact]
    public void LocksFollowThePc()
    {
        Assert.Equal(["0000390000000000", "0000000000000000", "0000530000000000", "0000000000000000", "0000040000000000"], Press(A, caps: true, num: true));
        Release(A);
        Assert.Equal(["0000040000000000"], Press(A, caps: true, num: true));
        Release(A);
        Assert.Equal(["0000390000000000", "0000000000000000"], Press(0x39, caps: false, num: true));   // Caps Lock'un kendisi: bir kez
    }

    [Fact]
    public void MoreThanSixKeysIsReportedAsTooMany()
    {
        for (byte k = 4; k < 10; k++) Press(k);
        Press(Shift);
        Assert.Equal(["0200010101010101"], Press(10));
    }
}

public class PhoneMirrorSoundTests
{
    private static byte[] Tone(byte value, int length) { var b = new byte[length]; Array.Fill(b, value); return b; }
    private static byte[] Read(JitterBuffer j, int n) { var b = Tone(0xEE, n); j.Read(b); return b; }

    [Fact]
    public void PlaysOnlyAfterEnoughHasArrivedAndAgainAfterAGap()
    {
        var j = new JitterBuffer(8);
        j.Write(Tone(1, 4));
        Assert.Equal(Tone(0, 4), Read(j, 4));
        j.Write(Tone(2, 4));
        Assert.Equal([1, 1, 1, 1], Read(j, 4));
        Assert.Equal([2, 2, 2, 2, 0, 0, 0, 0], Read(j, 8));   // bitti: kalan sessizlik
        j.Write(Tone(3, 4));
        Assert.Equal(Tone(0, 4), Read(j, 4));                 // yeniden biriktiriyor
        j.Write(Tone(4, 4));
        Assert.Equal([3, 3, 3, 3, 4, 4, 4, 4], Read(j, 8));
    }

    [Fact]
    public void DelayNeverGrows()
    {
        var j = new JitterBuffer(8);
        for (byte i = 1; i <= 100; i++) j.Write(Tone(i, 4));
        var heard = Read(j, 24);
        Assert.Contains((byte)100, heard);                    // en yeni ses atılmaz
        Assert.True(heard[0] >= 94, $"en eski {heard[0]}");   // en çok üç kat bekler
        Assert.Equal(heard.Where(b => b != 0).Order(), heard.Where(b => b != 0));

        j.Write(Tone(7, 40));                                 // tek seferde ara belleğin tamamından çok
        Assert.Equal(Tone(7, 8), Read(j, 8));
        j.Write(Tone(8, 8));
        j.Clear();
        Assert.Equal(Tone(0, 8), Read(j, 8));
    }
}
