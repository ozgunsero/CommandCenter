using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.Dxgi;
using Windows.Win32.Graphics.Dxgi.Common;
using Windows.Win32.Media.MediaFoundation;
using Windows.Win32.System.Com;

namespace CommandCenter.PhoneMirror.Video;

/// <summary>
/// NV12 kareyi ekran kartının video işlemcisiyle BGRA'ya çevirip ölçekler ve bileşim takas zincirine basar.
/// Son kareyi saklar: telefon ekranı durağanken pencere boyutu değişirse aynı kare yeniden çizilir. İş parçacığı güvenli değildir.
/// </summary>
internal sealed unsafe class VideoRenderer : IFrameTarget, IDisposable
{
    private ID3D11Device* _device;
    private ID3D11DeviceContext* _context;
    private ID3D11VideoDevice* _videoDevice;
    private ID3D11VideoContext1* _video;
    private IMFDXGIDeviceManager* _manager;
    private IDXGISwapChain2* _swapChain;
    private ID3D11VideoProcessorEnumerator* _enumerator;
    private ID3D11VideoProcessor* _processor;
    private ID3D11Texture2D* _frame;
    private ID3D11VideoProcessorInputView* _input;
    private ID3D11VideoProcessorOutputView* _backBuffer;
    private (uint W, uint H) _coded;          // _frame'in boyutu
    private (int W, int H) _visible, _target = (16, 16);
    private (float X, float Y) _scale = (1, 1);
    private VideoColor _color;
    private bool _hasFrame;

    public IMFDXGIDeviceManager* Manager => _manager;
    public nint SwapChain => (nint)_swapChain;
    public bool HasFrame => _hasFrame;

    public VideoRenderer()
    {
        try
        {
            fixed (ID3D11Device** device = &_device)
            fixed (ID3D11DeviceContext** context = &_context)
            {
                PInvoke.D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE, default,
                    D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_VIDEO_SUPPORT,
                    null, 0, PInvoke.D3D11_SDK_VERSION, device, null, context).ThrowOnFailure();
            }
            // Çözücü aynı aygıtı kendi iş parçacıklarından kullanır.
            ID3D11Multithread* threads = null;
            ComPtr.Query(_device, ID3D11Multithread.IID_Guid, (void**)&threads);
            threads->SetMultithreadProtected(true);
            ComPtr.Release(ref threads);

            fixed (ID3D11VideoDevice** p = &_videoDevice) ComPtr.Query(_device, ID3D11VideoDevice.IID_Guid, (void**)p);
            fixed (ID3D11VideoContext1** p = &_video) ComPtr.Query(_context, ID3D11VideoContext1.IID_Guid, (void**)p);
            fixed (IMFDXGIDeviceManager** p = &_manager)
            {
                PInvoke.MFCreateDXGIDeviceManager(out var token, p).ThrowOnFailure();
                _manager->ResetDevice((IUnknown*)_device, token);
            }
            CreateSwapChain();
        }
        catch { Dispose(); throw; }
    }

    private void CreateSwapChain()
    {
        IDXGIDevice1* dxgi = null;
        IDXGIAdapter* adapter = null;
        IDXGIFactory2* factory = null;
        IDXGISwapChain1* chain = null;
        try
        {
            ComPtr.Query(_device, IDXGIDevice1.IID_Guid, (void**)&dxgi);
            dxgi->GetAdapter(&adapter);
            fixed (Guid* iid = &IDXGIFactory2.IID_Guid) adapter->GetParent(iid, (void**)&factory);
            var desc = new DXGI_SWAP_CHAIN_DESC1
            {
                Width = (uint)_target.W, Height = (uint)_target.H, Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc = new() { Count = 1 }, BufferUsage = DXGI_USAGE.DXGI_USAGE_RENDER_TARGET_OUTPUT, BufferCount = 2,
                Scaling = DXGI_SCALING.DXGI_SCALING_STRETCH, SwapEffect = DXGI_SWAP_EFFECT.DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL,
                AlphaMode = DXGI_ALPHA_MODE.DXGI_ALPHA_MODE_IGNORE,
            };
            factory->CreateSwapChainForComposition((IUnknown*)_device, &desc, null, &chain);
            fixed (IDXGISwapChain2** p = &_swapChain) ComPtr.Query(chain, IDXGISwapChain2.IID_Guid, (void**)p);
        }
        finally { ComPtr.Release(ref chain); ComPtr.Release(ref factory); ComPtr.Release(ref adapter); ComPtr.Release(ref dxgi); }
    }

    /// <summary>Yeni oturumun görünen boyutu; doku ondan büyük olabilir (16'nın katına tamamlanır). Eski kare artık çizilmez.</summary>
    public void SetVisible(int width, int height)
    {
        _visible = (width, height);
        _hasFrame = false;
    }

    /// <summary>Panelin piksel boyutu ve ekran ölçeği.</summary>
    public void Resize(int width, int height, float scaleX, float scaleY)
    {
        width = Math.Clamp(width, 16, 16384);
        height = Math.Clamp(height, 16, 16384);
        if ((width, height) == _target && (scaleX, scaleY) == _scale) return;
        if ((width, height) != _target)
        {
            ReleaseProcessor();
            _context->ClearState();
            _context->Flush();
            _swapChain->ResizeBuffers(0, (uint)width, (uint)height, DXGI_FORMAT.DXGI_FORMAT_UNKNOWN, 0);
            _target = (width, height);
        }
        _scale = (scaleX, scaleY);
        // SwapChainPanel takas zincirini DIP sayar; ters ölçek bir pikseli bir pikselde tutar.
        var m = new DXGI_MATRIX_3X2_F { _11 = 1 / scaleX, _22 = 1 / scaleY };
        _swapChain->SetMatrixTransform(&m);
        Present();
    }

    public void Texture(ID3D11Texture2D* texture, uint slice, VideoColor color)
    {
        D3D11_TEXTURE2D_DESC desc;
        texture->GetDesc(&desc);
        EnsureFrame(desc.Width, desc.Height);
        // Çözücünün dokusu hemen geri verilir (az sayıdadır); çizim kendi kopyamızdan yapılır.
        _context->CopySubresourceRegion((ID3D11Resource*)_frame, 0, 0, 0, 0, (ID3D11Resource*)texture, slice, (D3D11_BOX*)null);
        Show(color);
    }

    public void Pixels(byte* nv12, int stride, int height, VideoColor color)
    {
        EnsureFrame((uint)stride, (uint)height);
        _context->UpdateSubresource((ID3D11Resource*)_frame, 0, (D3D11_BOX*)null, nv12, (uint)stride, 0);
        Show(color);
    }

    private void Show(VideoColor color)
    {
        _color = color;
        _hasFrame = true;
        Present();
    }

    private void EnsureFrame(uint width, uint height)
    {
        if (_frame is not null && _coded == (width, height)) return;
        ReleaseProcessor();
        ComPtr.Release(ref _frame);
        _coded = (width, height);
        _frame = CreateTexture(width, height, DXGI_FORMAT.DXGI_FORMAT_NV12, D3D11_USAGE.D3D11_USAGE_DEFAULT, D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET, 0);
    }

    private ID3D11Texture2D* CreateTexture(uint width, uint height, DXGI_FORMAT format, D3D11_USAGE usage, D3D11_BIND_FLAG bind, D3D11_CPU_ACCESS_FLAG cpu)
    {
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = width, Height = height, MipLevels = 1, ArraySize = 1, Format = format, SampleDesc = new() { Count = 1 },
            Usage = usage, BindFlags = bind, CPUAccessFlags = cpu,
        };
        ID3D11Texture2D* t = null;
        _device->CreateTexture2D(&desc, null, &t);
        return t;
    }

    private void Present()
    {
        if (!_hasFrame) return;
        EnsureProcessor();
        Blit(_backBuffer);
        // Beklemeden sun: arkada kalan kare atlanır, gecikme birikmez.
        _swapChain->Present(0, 0).ThrowOnFailure();
    }

    private void Blit(ID3D11VideoProcessorOutputView* target)
    {
        var source = new RECT(0, 0, _visible.W, _visible.H);
        _video->VideoProcessorSetStreamSourceRect(_processor, 0, true, &source);
        _video->VideoProcessorSetStreamColorSpace1(_processor, 0, (_color.Bt709, _color.FullRange) switch
        {
            (false, false) => DXGI_COLOR_SPACE_TYPE.DXGI_COLOR_SPACE_YCBCR_STUDIO_G22_LEFT_P601,
            (false, true) => DXGI_COLOR_SPACE_TYPE.DXGI_COLOR_SPACE_YCBCR_FULL_G22_LEFT_P601,
            (true, false) => DXGI_COLOR_SPACE_TYPE.DXGI_COLOR_SPACE_YCBCR_STUDIO_G22_LEFT_P709,
            (true, true) => DXGI_COLOR_SPACE_TYPE.DXGI_COLOR_SPACE_YCBCR_FULL_G22_LEFT_P709,
        });
        var stream = new D3D11_VIDEO_PROCESSOR_STREAM { Enable = true, pInputSurface = _input };
        _video->VideoProcessorBlt(_processor, target, 0, 1, &stream);
    }

    private void EnsureProcessor()
    {
        if (_processor is not null) return;
        var rate = new DXGI_RATIONAL { Numerator = 60, Denominator = 1 };
        var desc = new D3D11_VIDEO_PROCESSOR_CONTENT_DESC
        {
            InputFrameFormat = D3D11_VIDEO_FRAME_FORMAT.D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE, InputFrameRate = rate, OutputFrameRate = rate,
            InputWidth = _coded.W, InputHeight = _coded.H, OutputWidth = (uint)_target.W, OutputHeight = (uint)_target.H,
            Usage = D3D11_VIDEO_USAGE.D3D11_VIDEO_USAGE_PLAYBACK_NORMAL,
        };
        fixed (ID3D11VideoProcessorEnumerator** e = &_enumerator) _videoDevice->CreateVideoProcessorEnumerator(&desc, e);
        fixed (ID3D11VideoProcessor** p = &_processor) _videoDevice->CreateVideoProcessor(_enumerator, 0, p);
        // Sürücünün "görüntü iyileştirme"si metni bozar; telefonda ne varsa o görünsün.
        _video->VideoProcessorSetStreamAutoProcessingMode(_processor, 0, false);
        _video->VideoProcessorSetOutputColorSpace1(_processor, DXGI_COLOR_SPACE_TYPE.DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709);

        var view = new D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC { ViewDimension = D3D11_VPIV_DIMENSION.D3D11_VPIV_DIMENSION_TEXTURE2D };
        fixed (ID3D11VideoProcessorInputView** v = &_input) _videoDevice->CreateVideoProcessorInputView((ID3D11Resource*)_frame, _enumerator, &view, v);

        ID3D11Texture2D* back = null;
        _swapChain->GetBuffer(0, out back);
        try { _backBuffer = OutputView(back); }
        finally { ComPtr.Release(ref back); }
    }

    private ID3D11VideoProcessorOutputView* OutputView(ID3D11Texture2D* texture)
    {
        var desc = new D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC { ViewDimension = D3D11_VPOV_DIMENSION.D3D11_VPOV_DIMENSION_TEXTURE2D };
        ID3D11VideoProcessorOutputView* v = null;
        _videoDevice->CreateVideoProcessorOutputView((ID3D11Resource*)texture, _enumerator, &desc, &v);
        return v;
    }

    /// <summary>Son karenin panel boyutundaki BGRA kopyası (testler ve ekran görüntüleri için); henüz kare yoksa null.</summary>
    public byte[]? Capture(out int width, out int height)
    {
        (width, height) = _target;
        if (!_hasFrame) return null;
        EnsureProcessor();
        ID3D11Texture2D* color = null, staging = null;
        ID3D11VideoProcessorOutputView* view = null;
        try
        {
            color = CreateTexture((uint)width, (uint)height, DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, D3D11_USAGE.D3D11_USAGE_DEFAULT, D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET, 0);
            staging = CreateTexture((uint)width, (uint)height, DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, D3D11_USAGE.D3D11_USAGE_STAGING, 0, D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ);
            view = OutputView(color);
            Blit(view);
            _context->CopyResource((ID3D11Resource*)staging, (ID3D11Resource*)color);
            D3D11_MAPPED_SUBRESOURCE map;
            _context->Map((ID3D11Resource*)staging, 0, D3D11_MAP.D3D11_MAP_READ, 0, &map);
            var pixels = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
                Marshal.Copy((nint)map.pData + y * (int)map.RowPitch, pixels, y * width * 4, width * 4);
            _context->Unmap((ID3D11Resource*)staging, 0);
            return pixels;
        }
        finally { ComPtr.Release(ref view); ComPtr.Release(ref staging); ComPtr.Release(ref color); }
    }

    private void ReleaseProcessor()
    {
        ComPtr.Release(ref _backBuffer);
        ComPtr.Release(ref _input);
        ComPtr.Release(ref _processor);
        ComPtr.Release(ref _enumerator);
    }

    public void Dispose()
    {
        ReleaseProcessor();
        ComPtr.Release(ref _frame);
        ComPtr.Release(ref _swapChain);
        ComPtr.Release(ref _manager);
        ComPtr.Release(ref _video);
        ComPtr.Release(ref _videoDevice);
        ComPtr.Release(ref _context);
        ComPtr.Release(ref _device);
    }
}
