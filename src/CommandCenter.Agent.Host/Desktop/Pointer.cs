using System.Runtime.InteropServices;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Agent.Host.Desktop;

/// <summary>Bir monitörün masaüstündeki yeri (fiziksel piksel). Birincinin solundaki ya da üstündeki ekran eksi koordinattadır.</summary>
public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
    public (int X, int Y) Nearest(int x, int y) => (Math.Clamp(x, Left, Right - 1), Math.Clamp(y, Top, Bottom - 1));
}

/// <summary>Fare girdisinin Windows'a bakan yüzü; testler yerine sahtesini koyar.</summary>
public interface IPointerDevice
{
    IReadOnlyList<ScreenRect> Screens();
    /// <summary>İmlecin yeri; kilit ya da UAC ekranındayken null.</summary>
    (int X, int Y)? Position();
    void MoveTo(int x, int y);
    void Button(string button, bool down);
    void Wheel(int dx, int dy);
    /// <summary>İmlecin altındaki pencere yönetici yetkisiyle çalışıyor: Windows, normal yetkili bir programın tıklamasını ona iletmez.</summary>
    bool Blocked();
}

/// <summary>
/// Telefondaki touchpad. Hareketi Windows'a "göreli" olarak vermez: hedef, bütün monitörlerin yerleşiminden burada
/// hesaplanır ve imleç oraya konur. Böylece imleç hangi ekranda olursa olsun aynı çalışır ve ekranlar arasında takılmaz.
/// Touchpad davranışı PhoneBox'tan uyarlanmıştır (MIT, © 2026 Ersin KOÇ; THIRD-PARTY-NOTICES.md).
/// </summary>
public sealed class PointerControl(IPointerDevice device, Func<bool>? locked = null) : IDisposable
{
    /// <summary>Basılı düğmeyi tutan telefon saniyede bir haber verir; bu süre ses çıkmazsa düğme bırakılır.</summary>
    internal static readonly TimeSpan HoldTimeout = TimeSpan.FromSeconds(3);
    private const int MaxMove = 2000, MaxWheel = 2400;
    private static readonly string[] Buttons = ["left", "right"];

    private readonly Lock _gate = new();
    private readonly Dictionary<string, object> _held = [];   // düğme → basan oturum
    private Timer? _watchdog;

    public PointerState Handle(PointerInput r, object owner)
    {
        if (!Buttons.Contains(r.Button)) throw new ProtocolException(ErrorCodes.BadRequest, "bilinmeyen düğme");
        lock (_gate)
        {
            // Bırakma her durumda işlenir: PC araya kilitlense de düğme basılı kalmasın.
            if (r.Action == "up") Release(r.Button, owner);
            else if (locked?.Invoke() == true) throw new ProtocolException(ErrorCodes.Unavailable, "PC kilitli");
            else if (device.Position() is not { } at) throw new ProtocolException(ErrorCodes.Unavailable, "PC'de güvenli ekran açık (kilit ya da yönetici onayı)");
            else switch (r.Action)
            {
                case "move":
                    if (r.Dx != 0 || r.Dy != 0)
                    {
                        var (x, y) = Step(device.Screens(), at, Math.Clamp(r.Dx, -MaxMove, MaxMove), Math.Clamp(r.Dy, -MaxMove, MaxMove));
                        device.MoveTo(x, y);
                    }
                    break;
                case "scroll": device.Wheel(Math.Clamp(r.Dx, -MaxWheel, MaxWheel), Math.Clamp(r.Dy, -MaxWheel, MaxWheel)); break;
                case "down":
                    if (_held.TryAdd(r.Button, owner)) device.Button(r.Button, true);
                    break;
                case "click":
                    if (_held.ContainsKey(r.Button)) break;
                    device.Button(r.Button, true);
                    device.Button(r.Button, false);
                    break;
                default: throw new ProtocolException(ErrorCodes.BadRequest, $"bilinmeyen hareket: {r.Action}");
            }
            if (_held.ContainsValue(owner))
            {
                _watchdog ??= new Timer(_ => ReleaseAll(null));
                _watchdog.Change(HoldTimeout, Timeout.InfiniteTimeSpan);
            }
            return State();
        }
    }

    private PointerState State()
    {
        var screens = device.Screens();
        var on = device.Position() is { } p ? screens.ToList().FindIndex(s => s.Contains(p.X, p.Y)) : -1;
        return new PointerState(on + 1, screens.Count, device.Blocked());
    }

    private void Release(string button, object owner)
    {
        if (!_held.TryGetValue(button, out var by) || !ReferenceEquals(by, owner)) return;
        _held.Remove(button);
        device.Button(button, false);
    }

    /// <summary>Bağlantısı kopan (ya da izni kaldırılan) telefonun bastığı düğmeleri bırakır; <paramref name="owner"/> null ise hepsini.</summary>
    public void ReleaseAll(object? owner)
    {
        lock (_gate)
            foreach (var (button, by) in _held.ToList())
                if (owner is null || ReferenceEquals(by, owner))
                {
                    _held.Remove(button);
                    try { device.Button(button, false); } catch (InvalidOperationException) { }
                }
    }

    public void Dispose() { ReleaseAll(null); _watchdog?.Dispose(); }

    /// <summary>
    /// İmlecin gideceği nokta. Hedef bir ekranın içindeyse orasıdır. Değilse ve gidilen yönde yan yana bir ekran varsa oraya
    /// geçilir (ekranların boyu farklıysa kenarın bir bölümünün karşısı boştur; imleç orada takılmaz, en yakın satıra kayar).
    /// Hiçbiri yoksa bulunduğu ekranın kenarında durur.
    /// </summary>
    internal static (int X, int Y) Step(IReadOnlyList<ScreenRect> screens, (int X, int Y) from, int dx, int dy)
    {
        int x = from.X + dx, y = from.Y + dy;
        if (screens.Count == 0) return (x, y);
        if (screens.Any(s => s.Contains(x, y))) return (x, y);
        var here = screens.OrderBy(s => { var (nx, ny) = s.Nearest(from.X, from.Y); return Math.Abs((long)nx - from.X) + Math.Abs((long)ny - from.Y); }).First();

        ScreenRect? Beyond(Func<ScreenRect, bool> side, Func<ScreenRect, long> gap) =>
            screens.Where(side).OrderBy(gap).Select(s => (ScreenRect?)s).FirstOrDefault();
        long Off(ScreenRect s) { var (nx, ny) = s.Nearest(x, y); return Math.Abs((long)nx - x) + Math.Abs((long)ny - y); }
        bool Beside(ScreenRect s) => s.Top < here.Bottom && s.Bottom > here.Top;
        bool Stacked(ScreenRect s) => s.Left < here.Right && s.Right > here.Left;

        var next = x < here.Left ? Beyond(s => s.Right <= here.Left && Beside(s), Off)
            : x >= here.Right ? Beyond(s => s.Left >= here.Right && Beside(s), Off) : null;
        next ??= y < here.Top ? Beyond(s => s.Bottom <= here.Top && Stacked(s), Off)
            : y >= here.Bottom ? Beyond(s => s.Top >= here.Bottom && Stacked(s), Off) : null;
        return (next ?? here).Nearest(x, y);
    }
}

/// <summary>Gerçek fare. Bütün ölçüler fiziksel pikseldir: ekranların ölçeği (%100, %150) farklı olsa da imleç doğru yere gider.</summary>
internal sealed partial class WindowsPointer : IPointerDevice
{
    private const uint Move = 0x0001, LeftDown = 0x0002, LeftUp = 0x0004, RightDown = 0x0008, RightUp = 0x0010, WheelV = 0x0800, WheelH = 0x1000, VirtualDesk = 0x4000, Absolute = 0x8000;

    public IReadOnlyList<ScreenRect> Screens() => Physical(() =>
    {
        var list = new List<ScreenRect>();
        EnumDisplayMonitors(0, 0, (nint _, nint _, ref ScreenRect r, nint _) => { list.Add(r); return true; }, 0);
        return list;
    });

    public (int X, int Y)? Position() => Physical(() => GetCursorPos(out var p) ? (p.X, p.Y) : ((int, int)?)null);

    public void MoveTo(int x, int y) => Physical(() =>
    {
        // Olay olarak gönderilir (ekran koruyucu ve sürükleme bunu bekler), sonra tam pikselde olduğu denetlenir.
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = Math.Max(GetSystemMetrics(78), 2), height = Math.Max(GetSystemMetrics(79), 2);
        Send((int)Math.Round((x - left) * 65535.0 / (width - 1)), (int)Math.Round((y - top) * 65535.0 / (height - 1)), 0, Move | Absolute | VirtualDesk);
        if (GetCursorPos(out var p) && (p.X != x || p.Y != y)) SetCursorPos(x, y);
        return true;
    });

    // Fare düğmeleri Windows'ta yer değiştirilmişse SendInput da değiştirir; telefondaki "sol" ve "sağ" adıyla çalışmalı.
    public void Button(string button, bool down)
    {
        var left = button == "left" ^ GetSystemMetrics(23) != 0;
        Send(0, 0, 0, left ? down ? LeftDown : LeftUp : down ? RightDown : RightUp);
    }

    public void Wheel(int dx, int dy)
    {
        if (dy != 0) Send(0, 0, dy, WheelV);
        if (dx != 0) Send(0, 0, dx, WheelH);
    }

    private nint _root;
    private bool _elevated;
    public bool Blocked() => Physical(() =>
    {
        if (Environment.IsPrivilegedProcess || !GetCursorPos(out var p)) return false;
        var root = GetAncestor(WindowFromPoint(p), 2);
        if (root == _root) return _elevated;
        _root = root;
        return _elevated = root != 0 && IsElevated(root);
    });

    private static bool IsElevated(nint window)
    {
        Native.GetWindowThreadProcessId(window, out var pid);
        var process = OpenProcess(0x1000, false, pid);
        if (process == 0) return false;
        try
        {
            if (!OpenProcessToken(process, 8, out var token)) return Marshal.GetLastWin32Error() == 5;   // erişim yok: yetkisi bizden yüksek
            try { return GetTokenInformation(token, 20, out var on, sizeof(int), out _) && on != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    private static void Send(int dx, int dy, int data, uint flags) =>
        Native.SendInput(1, [new() { Type = 0, U = new() { Mi = new() { Dx = dx, Dy = dy, MouseData = (uint)data, Flags = flags } } }], Marshal.SizeOf<Native.Input>());

    private static T Physical<T>(Func<T> f)
    {
        var old = SetThreadDpiAwarenessContext(-4);
        try { return f(); }
        finally { if (old != 0) SetThreadDpiAwarenessContext(old); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Pt { public int X, Y; }
    private delegate bool MonitorProc(nint monitor, nint dc, ref ScreenRect r, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc cb, nint data);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out Pt p);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetCursorPos(int x, int y);
    [LibraryImport("user32.dll")] private static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] private static partial nint SetThreadDpiAwarenessContext(nint context);
    [LibraryImport("user32.dll")] private static partial nint WindowFromPoint(Pt p);
    [LibraryImport("user32.dll")] private static partial nint GetAncestor(nint window, uint kind);
    [LibraryImport("kernel32.dll")] private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint h);
    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenProcessToken(nint process, uint access, out nint token);
    [LibraryImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetTokenInformation(nint token, int kind, out int value, int length, out int needed);
}
