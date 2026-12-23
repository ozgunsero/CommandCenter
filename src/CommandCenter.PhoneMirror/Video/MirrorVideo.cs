namespace CommandCenter.PhoneMirror.Video;

/// <summary>
/// Akıştan ekrana: çözücü + çizici. Paketler oturumun iş parçacığından, boyut değişikliği arayüzden gelir; ikisi aynı kilitten geçer.
/// </summary>
public sealed unsafe class MirrorVideo : IMirrorSink, IDisposable
{
    private readonly Lock _gate = new();
    private readonly bool _hardware;
    private VideoRenderer? _renderer;
    private H264Decoder? _decoder;
    private (int W, int H) _size;
    private bool _shown;

    /// <param name="hardware">false: ekran kartıyla çözme denenmez (testler).</param>
    public MirrorVideo(bool hardware = true)
    {
        _hardware = hardware;
        try { _renderer = new VideoRenderer(); }
        catch (DllNotFoundException ex) { throw new MirrorException(MirrorFailure.NoDecoder, ex.Message, ex); }
        catch (Exception ex) { throw new MirrorException(MirrorFailure.Video, ex.Message, ex); }
    }

    /// <summary>IDXGISwapChain; SwapChainPanel'e verilir.</summary>
    public nint SwapChain { get { lock (_gate) return _renderer?.SwapChain ?? 0; } }

    /// <summary>Yeni boyutun ilk karesi çizildi (ilk bağlantıda ve her döndürmede). Arka plan iş parçacığından gelir.</summary>
    public event Action<int, int>? SizeShown;

    void IMirrorSink.Session(int width, int height)
    {
        lock (_gate)
        {
            if (_renderer is null) return;
            _decoder?.Dispose();
            _decoder = new H264Decoder(width, height, _hardware ? _renderer.Manager : null);
            _renderer.SetVisible(width, height);
            _size = (width, height);
            _shown = false;
        }
    }

    void IMirrorSink.Packet(ReadOnlySpan<byte> h264, long ptsMicroseconds)
    {
        bool first;
        lock (_gate)
        {
            if (_renderer is null || _decoder is null) return;
            _decoder.Decode(h264, ptsMicroseconds, _renderer);
            first = !_shown && _renderer.HasFrame;
            _shown |= first;
        }
        if (first) SizeShown?.Invoke(_size.W, _size.H);
    }

    public void Resize(int width, int height, float scaleX, float scaleY)
    {
        lock (_gate) _renderer?.Resize(width, height, scaleX, scaleY);
    }

    /// <summary>Son kare, panel boyutunda BGRA.</summary>
    public (byte[] Bgra, int Width, int Height)? Capture()
    {
        lock (_gate) return _renderer?.Capture(out var w, out var h) is { } px ? (px, w, h) : null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _decoder?.Dispose();
            _decoder = null;
            _renderer?.Dispose();
            _renderer = null;
        }
    }
}
