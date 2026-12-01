using System.Runtime.InteropServices;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Agent.Host.Desktop;

/// <summary>
/// Windows panosu (yalnızca Unicode metin). İçerik günlüğe yazılmaz; yalnızca tür ve uzunluk denetlenir.
/// Değişiklikler GetClipboardSequenceNumber ile yoklanır (pencere gerektirmez).
/// </summary>
public sealed partial class ClipboardService : IDisposable
{
    public const int MaxTextLength = 256 * 1024;
    private const uint CF_UNICODETEXT = 13, CF_BITMAP = 2, CF_DIB = 8, CF_HDROP = 15;
    private const uint GMEM_MOVEABLE = 0x0002;

    private readonly CancellationTokenSource _cts = new();
    private uint _lastSeq;
    private int _watchers;

    /// <summary>İzleyen oturum varken pano değişince tetiklenir.</summary>
    public event Action<ClipboardChanged>? Changed;

    public ClipboardService()
    {
        _lastSeq = GetClipboardSequenceNumber();
        _ = Task.Run(PollAsync);
    }

    public void AddWatcher() => Interlocked.Increment(ref _watchers);
    public void RemoveWatcher() => Interlocked.Decrement(ref _watchers);

    public ClipboardContent Get()
    {
        using var _ = Open();
        if (IsClipboardFormatAvailable(CF_UNICODETEXT))
        {
            var text = ReadText();
            if (text is null) return new ClipboardContent("empty", null, 0);
            if (text.Length > MaxTextLength) text = text[..MaxTextLength];
            var kind = Uri.TryCreate(text.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? "url" : "text";
            return new ClipboardContent(kind, text, text.Length);
        }
        if (IsClipboardFormatAvailable(CF_BITMAP) || IsClipboardFormatAvailable(CF_DIB)) return new ClipboardContent("image", null, null);
        if (IsClipboardFormatAvailable(CF_HDROP)) return new ClipboardContent("files", null, null);
        return new ClipboardContent("empty", null, 0);
    }

    public void Set(string text)
    {
        if (text.Length > MaxTextLength) throw new ProtocolException(ErrorCodes.BadRequest, "metin çok uzun (en fazla 256 KB)");
        using var _ = Open();
        if (!EmptyClipboard()) throw new ProtocolException(ErrorCodes.Internal, "pano temizlenemedi");
        var bytes = (text.Length + 1) * 2;
        var h = GlobalAlloc(GMEM_MOVEABLE, (nuint)bytes);
        if (h == 0) throw new ProtocolException(ErrorCodes.Internal, "bellek ayrılamadı");
        var p = GlobalLock(h);
        try
        {
            Marshal.Copy(text.ToCharArray(), 0, p, text.Length);
            Marshal.WriteInt16(p, text.Length * 2, 0);
        }
        finally { GlobalUnlock(h); }
        if (SetClipboardData(CF_UNICODETEXT, h) == 0) throw new ProtocolException(ErrorCodes.Internal, "panoya yazılamadı");
        _lastSeq = GetClipboardSequenceNumber(); // kendi yazdığımız değişikliği yayınlama
    }

    private static string? ReadText()
    {
        var h = GetClipboardData(CF_UNICODETEXT);
        if (h == 0) return null;
        var p = GlobalLock(h);
        try { return p == 0 ? null : Marshal.PtrToStringUni(p); }
        finally { GlobalUnlock(h); }
    }

    private async Task PollAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try { await Task.Delay(600, _cts.Token); } catch (OperationCanceledException) { return; }
            if (Volatile.Read(ref _watchers) <= 0) { _lastSeq = GetClipboardSequenceNumber(); continue; }
            var seq = GetClipboardSequenceNumber();
            if (seq == _lastSeq) continue;
            _lastSeq = seq;
            try
            {
                var c = Get();
                var preview = c.Text is null ? null : (c.Text.Length > 120 ? c.Text[..120] + "…" : c.Text);
                Changed?.Invoke(new ClipboardChanged(c.Kind, preview, c.Length ?? 0));
            }
            catch (ProtocolException) { }
        }
    }

    /// <summary>Pano başka bir uygulama tarafından kısa süre kilitli olabilir; birkaç kez denenir.</summary>
    private static Closer Open()
    {
        for (var i = 0; i < 10; i++)
        {
            if (OpenClipboard(0)) return new Closer();
            Thread.Sleep(30);
        }
        throw new ProtocolException(ErrorCodes.Conflict, "pano başka bir uygulama tarafından kullanılıyor");
    }

    private readonly struct Closer : IDisposable { public void Dispose() => CloseClipboard(); }

    public void Dispose() => _cts.Cancel();

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenClipboard(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseClipboard();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EmptyClipboard();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsClipboardFormatAvailable(uint format);
    [LibraryImport("user32.dll")] private static partial nint GetClipboardData(uint format);
    [LibraryImport("user32.dll")] private static partial nint SetClipboardData(uint format, nint mem);
    [LibraryImport("user32.dll")] private static partial uint GetClipboardSequenceNumber();
    [LibraryImport("kernel32.dll")] private static partial nint GlobalAlloc(uint flags, nuint bytes);
    [LibraryImport("kernel32.dll")] private static partial nint GlobalLock(nint mem);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GlobalUnlock(nint mem);
}
