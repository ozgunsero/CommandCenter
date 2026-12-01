using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Security;

namespace CommandCenter.Agent.Host.Desktop;

/// <summary>
/// Düşük FPS ekran önizleme ve tek kare yakalama (04-protokol.md §8). GDI ile yakalar, JPEG olarak kodlar.
/// Kaynaklar: monitörler ("m:0") ve üst düzey pencereler ("w:&lt;hwnd&gt;").
/// </summary>
public sealed partial class ScreenCapture
{
    private readonly WindowsDesktop _desktop;
    private readonly ConcurrentDictionary<string, (byte[] Jpeg, string DeviceId, DateTimeOffset Expires)> _store = new();
    private static readonly ImageCodecInfo Jpeg = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);

    public ScreenCapture(WindowsDesktop desktop) => _desktop = desktop;

    public IReadOnlyList<ScreenSource> Sources()
    {
        var list = new List<ScreenSource>();
        var index = 0;
        foreach (var m in Monitors())
            list.Add(new ScreenSource($"m:{index++}", "monitor", m.Primary ? $"Ekran {index} (ana)" : $"Ekran {index}", m.Bounds.Width, m.Bounds.Height, m.Primary));
        foreach (var w in _desktop.ListWindows().Where(w => !w.Minimized))
        {
            if (!TryWindowRect((nint)w.Hwnd, out var r) || r.Width < 80 || r.Height < 60) continue;
            list.Add(new ScreenSource($"w:{w.Hwnd}", "window", w.Title, r.Width, r.Height, false));
        }
        return list;
    }

    /// <summary>Kaynağı yakalar, en fazla <paramref name="maxW"/> genişliğe küçültür ve JPEG döndürür.</summary>
    public (byte[] Jpeg, int Width, int Height) Capture(string sourceId, int maxW, int quality)
    {
        using var raw = Grab(sourceId);
        var scale = Math.Min(1.0, Math.Clamp(maxW, 320, 3840) / (double)raw.Width);
        var w = Math.Max(1, (int)(raw.Width * scale));
        var h = Math.Max(1, (int)(raw.Height * scale));
        using var scaled = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(scaled))
        {
            g.InterpolationMode = scale < 1 ? InterpolationMode.HighQualityBilinear : InterpolationMode.NearestNeighbor;
            g.DrawImage(raw, 0, 0, w, h);
        }
        using var ms = new MemoryStream();
        using var p = new EncoderParameters(1);
        p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Math.Clamp(quality, 30, 90));
        scaled.Save(ms, Jpeg, p);
        return (ms.ToArray(), w, h);
    }

    /// <summary>Tek kareyi 60 sn boyunca HTTPS ile alınabilir kılar; yalnızca isteyen cihaz erişebilir.</summary>
    public string Store(byte[] jpeg, string deviceId)
    {
        foreach (var (k, v) in _store) if (v.Expires < DateTimeOffset.UtcNow) _store.TryRemove(k, out _);
        var id = Ids.Random(16);
        _store[id] = (jpeg, deviceId, DateTimeOffset.UtcNow.AddSeconds(60));
        return id;
    }

    public byte[]? Fetch(string id, string deviceId) =>
        _store.TryGetValue(id, out var v) && v.DeviceId == deviceId && v.Expires > DateTimeOffset.UtcNow ? v.Jpeg : null;

    private Bitmap Grab(string sourceId)
    {
        if (sourceId.StartsWith("m:") && int.TryParse(sourceId[2..], out var idx))
        {
            var mons = Monitors();
            if (idx < 0 || idx >= mons.Count) throw new ProtocolException(ErrorCodes.NotFound, "ekran bulunamadı");
            var b = mons[idx].Bounds;
            var bmp = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size, CopyPixelOperation.SourceCopy);
            return bmp;
        }
        if (sourceId.StartsWith("w:") && long.TryParse(sourceId[2..], out var hwndValue))
        {
            var hwnd = (nint)hwndValue;
            if (!Native.IsWindow(hwnd) || !Native.IsAppWindow(hwnd)) throw new ProtocolException(ErrorCodes.NotFound, "pencere bulunamadı");
            if (Native.IsIconic(hwnd)) throw new ProtocolException(ErrorCodes.Conflict, "pencere simge durumunda");
            if (!TryWindowRect(hwnd, out var r) || r.Width <= 0 || r.Height <= 0) throw new ProtocolException(ErrorCodes.NotFound, "pencere boyutu alınamadı");
            var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            var hdc = g.GetHdc();
            try { if (!PrintWindow(hwnd, hdc, 2 /* PW_RENDERFULLCONTENT */)) throw new ProtocolException(ErrorCodes.Internal, "pencere yakalanamadı"); }
            finally { g.ReleaseHdc(hdc); }
            return bmp;
        }
        throw new ProtocolException(ErrorCodes.BadRequest, "source_id geçersiz");
    }

    private sealed record Monitor(Rectangle Bounds, bool Primary);

    private static List<Monitor> Monitors()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(0, 0, (h, _, _, _) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(h, ref info))
                list.Add(new Monitor(Rectangle.FromLTRB(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom), (info.dwFlags & 1) != 0));
            return true;
        }, 0);
        return list.OrderByDescending(m => m.Primary).ThenBy(m => m.Bounds.Left).ToList();
    }

    private static bool TryWindowRect(nint hwnd, out Rectangle r)
    {
        // DWM sınırları gölgesiz gerçek pencere alanını verir.
        if (DwmGetWindowAttribute(hwnd, 9 /* EXTENDED_FRAME_BOUNDS */, out RECT rc, Marshal.SizeOf<RECT>()) != 0 && !GetWindowRect(hwnd, out rc))
        { r = default; return false; }
        if (!GetWindowRect(hwnd, out var wr)) { r = default; return false; }
        // PrintWindow pencerenin tamamını (gölge dahil) çizer; boyut GetWindowRect'ten alınır.
        r = Rectangle.FromLTRB(wr.Left, wr.Top, wr.Right, wr.Bottom);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    private delegate bool MonitorEnumProc(nint hMonitor, nint hdc, nint rect, nint data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorEnumProc cb, nint data);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd, nint hdc, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attr, out RECT value, int size);
}
