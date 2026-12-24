namespace CommandCenter.PhoneMirror;

/// <summary>
/// Telefona eklenen sanal USB klavyenin durumu. Tuşun yeri gönderilir, karakteri telefon kendi klavye düzeninden bulur;
/// böylece ğ, ş, ı gibi harfler, kısayollar ve basılı tutma gerçek klavyedeki gibi çalışır.
/// </summary>
internal sealed class HidKeyboard
{
    private const byte LeftCtrl = 0xE0, LeftAlt = 0xE2, AltGr = 0xE6, CapsLock = 0x39, NumLock = 0x53, RollOver = 1;

    /// <summary>Standart 8 baytlık klavye raporu (USB HID 1.11, ek B.1): değiştiriciler, boş bayt, 6 tuş.</summary>
    public static ReadOnlySpan<byte> Descriptor =>
    [
        0x05, 0x01, 0x09, 0x06, 0xA1, 0x01,                                                         // Generic Desktop, Keyboard, Collection
        0x05, 0x07, 0x19, 0xE0, 0x29, 0xE7, 0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x08, 0x81, 0x02,   // 8 değiştirici
        0x75, 0x08, 0x95, 0x01, 0x81, 0x01,                                                         // boş bayt
        0x05, 0x08, 0x19, 0x01, 0x29, 0x05, 0x75, 0x01, 0x95, 0x05, 0x91, 0x02, 0x75, 0x03, 0x95, 0x01, 0x91, 0x01,   // ışıklar
        0x05, 0x07, 0x19, 0x00, 0x29, 0x65, 0x15, 0x00, 0x25, 0x65, 0x75, 0x08, 0x95, 0x06, 0x81, 0x00,   // 6 tuş
        0xC0,
    ];

    /// <summary>PC tarama kodu (set 1) → HID kullanım kodu; 0 yok demektir.</summary>
    private static ReadOnlySpan<byte> Plain =>
    [
        //      0     1     2     3     4     5     6     7     8     9     A     B     C     D     E     F
        /*0*/ 0x00, 0x29, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x2D, 0x2E, 0x2A, 0x2B,
        /*1*/ 0x14, 0x1A, 0x08, 0x15, 0x17, 0x1C, 0x18, 0x0C, 0x12, 0x13, 0x2F, 0x30, 0x28, 0xE0, 0x04, 0x16,
        /*2*/ 0x07, 0x09, 0x0A, 0x0B, 0x0D, 0x0E, 0x0F, 0x33, 0x34, 0x35, 0xE1, 0x31, 0x1D, 0x1B, 0x06, 0x19,
        /*3*/ 0x05, 0x11, 0x10, 0x36, 0x37, 0x38, 0xE5, 0x55, 0xE2, 0x2C, 0x39, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E,
        /*4*/ 0x3F, 0x40, 0x41, 0x42, 0x43, 0x00, 0x47, 0x5F, 0x60, 0x61, 0x56, 0x5C, 0x5D, 0x5E, 0x57, 0x59,
        /*5*/ 0x5A, 0x5B, 0x62, 0x63, 0x00, 0x00, 0x64, 0x44, 0x45,
    ];

    private readonly HashSet<byte> _down = [];
    private bool _capsLock, _numLock;

    public bool AltGrDown => _down.Contains(AltGr);

    public static byte? Usage(int scanCode, bool extended)
    {
        byte usage = 0;   // Windows tuşu, ses ve medya tuşları PC'nindir
        if (!extended) { if (scanCode > 0 && scanCode < Plain.Length) usage = Plain[scanCode]; }
        else usage = scanCode switch
        {
            0x1C => 0x58, 0x1D => 0xE4, 0x35 => 0x54, 0x36 => 0xE5, 0x38 => AltGr, 0x45 => NumLock,
            0x47 => 0x4A, 0x48 => 0x52, 0x49 => 0x4B, 0x4B => 0x50, 0x4D => 0x4F, 0x4F => 0x4D, 0x50 => 0x51, 0x51 => 0x4E, 0x52 => 0x49, 0x53 => 0x4C,
            0x5D => 0x65,
            _ => 0,
        };
        return usage is 0 or LeftAlt ? null : usage;   // sol Alt pencerenin kısayollarıdır
    }

    /// <summary>
    /// Tuşa basıldı; gönderilecek raporlar. <paramref name="capsLock"/> ve <paramref name="numLock"/> PC'nin o anki kilitleridir:
    /// telefondaki farklıysa önce kilit tuşuna basılır. Basılı tutmada yinelemeyi telefon yapar.
    /// </summary>
    public IReadOnlyList<byte[]> Press(byte usage, bool capsLock, bool numLock)
    {
        var reports = new List<byte[]>();
        if (capsLock != _capsLock) { Tap(CapsLock); _capsLock = capsLock; }
        if (numLock != _numLock) { Tap(NumLock); _numLock = numLock; }
        if (usage is CapsLock or NumLock) return reports;
        // Windows, AltGr'yi "sol Ctrl + sağ Alt" diye bildirir; telefona yalnızca sağ Alt gitmeli.
        if (usage == LeftCtrl && AltGrDown) return reports;
        if (usage == AltGr) _down.Remove(LeftCtrl);
        if (_down.Add(usage)) reports.Add(Report());
        return reports;

        void Tap(byte key) { _down.Add(key); reports.Add(Report()); _down.Remove(key); reports.Add(Report()); }
    }

    public byte[]? Release(byte usage) => _down.Remove(usage) ? Report() : null;

    public byte[]? ReleaseAll()
    {
        if (_down.Count == 0) return null;
        _down.Clear();
        return Report();
    }

    private byte[] Report()
    {
        var r = new byte[8];
        foreach (var k in _down) if (k >= LeftCtrl) r[0] |= (byte)(1 << (k - LeftCtrl));
        var keys = _down.Where(k => k < LeftCtrl).ToArray();
        if (keys.Length > 6) r.AsSpan(2).Fill(RollOver);
        else keys.CopyTo(r, 2);
        return r;
    }
}
