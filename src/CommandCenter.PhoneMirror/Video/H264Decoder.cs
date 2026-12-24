using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Media.MediaFoundation;
using Windows.Win32.System.Com;

namespace CommandCenter.PhoneMirror.Video;

/// <summary>Karenin renk matrisi; akış belirtmediyse Android'in varsayılanı BT.601, sınırlı aralık.</summary>
internal readonly record struct VideoColor(bool Bt709, bool FullRange);

/// <summary>Çözülmüş NV12 kareyi alan taraf. İşaretçiler yalnızca çağrı süresince geçerlidir.</summary>
internal unsafe interface IFrameTarget
{
    void Texture(ID3D11Texture2D* texture, uint slice, VideoColor color);
    void Pixels(byte* nv12, int stride, int height, VideoColor color);
}

/// <summary>
/// Windows'un H.264 çözücüsü (Media Foundation). <paramref name="manager"/> verilirse ekran kartını kullanır ve doku verir, verilmezse yazılımla
/// çözer. Çözünürlük değişince (telefon dönünce) yenisi oluşturulur.
/// </summary>
internal sealed unsafe class H264Decoder : IDisposable
{
    private static readonly Guid DecoderClsid = new("62CE7E72-4C71-4D20-B15D-452831A87D9D");   // CLSID_CMSH264DecoderMFT
    private static readonly Lazy<bool> MediaFoundation = new(() =>
    {
        try { return PInvoke.MFStartup(PInvoke.MF_VERSION, 0).Succeeded; }
        catch (DllNotFoundException) { return false; }   // Windows N, Medya Özellik Paketi yok
    });

    private IMFTransform* _mft;
    private VideoColor _color;
    private int _stride, _height;

    public H264Decoder(int width, int height, IMFDXGIDeviceManager* manager)
    {
        if (!MediaFoundation.Value) throw new MirrorException(MirrorFailure.NoDecoder);
        try
        {
            fixed (Guid* clsid = &DecoderClsid)
            fixed (Guid* iid = &IMFTransform.IID_Guid)
            fixed (IMFTransform** mft = &_mft)
            {
                var hr = PInvoke.CoCreateInstance(clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, iid, (void**)mft);
                if (hr.Failed) throw new MirrorException(MirrorFailure.NoDecoder, hr.ToString());
            }

            // Düşük gecikme: her paket hemen bir kare verir, yeniden sıralama için kare biriktirilmez. Türlerden önce ayarlanmalı.
            IMFAttributes* attributes = null;
            if (_mft->GetAttributes(&attributes).Succeeded)
            {
                attributes->SetUINT32(PInvoke.MF_LOW_LATENCY, 1);
                ComPtr.Release(ref attributes);
            }
            // Ekran kartı bu akışı çözemezse çözücü kendiliğinden yazılıma döner; o yüzden hata burada önemsizdir.
            if (manager is not null) _mft->ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_SET_D3D_MANAGER, (nuint)manager);

            IMFMediaType* input = null;
            PInvoke.MFCreateMediaType(&input).ThrowOnFailure();
            try
            {
                input->SetGUID(PInvoke.MF_MT_MAJOR_TYPE, PInvoke.MFMediaType_Video);
                input->SetGUID(PInvoke.MF_MT_SUBTYPE, PInvoke.MFVideoFormat_H264);
                input->SetUINT64(PInvoke.MF_MT_FRAME_SIZE, (ulong)(uint)width << 32 | (uint)height);
                _mft->SetInputType(0, input, 0);
            }
            finally { ComPtr.Release(ref input); }

            NegotiateOutput();
            _mft->ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0).ThrowOnFailure();
            _mft->ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0).ThrowOnFailure();
        }
        catch { Dispose(); throw; }
    }

    public void Decode(ReadOnlySpan<byte> packet, long ptsMicroseconds, IFrameTarget target)
    {
        IMFSample* sample = CreateSample((uint)packet.Length);
        try
        {
            IMFMediaBuffer* buffer = null;
            sample->GetBufferByIndex(0, &buffer);
            try
            {
                byte* data;
                buffer->Lock(&data, null, null);
                packet.CopyTo(new Span<byte>(data, packet.Length));
                buffer->Unlock();
                buffer->SetCurrentLength((uint)packet.Length);
            }
            finally { ComPtr.Release(ref buffer); }
            sample->SetSampleTime(ptsMicroseconds * 10);

            var hr = _mft->ProcessInput(0, sample, 0);
            if (hr == HRESULT.MF_E_NOTACCEPTING)
            {
                Drain(target);
                hr = _mft->ProcessInput(0, sample, 0);
            }
            hr.ThrowOnFailure();
            Drain(target);
        }
        finally { ComPtr.Release(ref sample); }
    }

    private void Drain(IFrameTarget target)
    {
        while (true)
        {
            _mft->GetOutputStreamInfo(0, out var info);
            var provides = (info.dwFlags & (uint)_MFT_OUTPUT_STREAM_INFO_FLAGS.MFT_OUTPUT_STREAM_PROVIDES_SAMPLES) != 0;
            // Yazılımla çözerken her kareye yeni örnek: çözücü, verdiği örneği yeniden kabul etmiyor (E_FAIL).
            var data = new MFT_OUTPUT_DATA_BUFFER { pSample = provides ? null : CreateSample(info.cbSize) };
            uint status;
            var hr = _mft->ProcessOutput(0, 1, &data, &status);
            if (data.pEvents is not null) { var e = data.pEvents; ComPtr.Release(ref e); }
            var sample = data.pSample;
            try
            {
                if (hr == HRESULT.MF_E_TRANSFORM_NEED_MORE_INPUT) return;
                if (hr == HRESULT.MF_E_TRANSFORM_STREAM_CHANGE) { NegotiateOutput(); continue; }
                hr.ThrowOnFailure();
                if (sample is null) return;
                Deliver(sample, target);
            }
            finally { ComPtr.Release(ref sample); }
        }
    }

    private void Deliver(IMFSample* sample, IFrameTarget target)
    {
        IMFMediaBuffer* buffer = null;
        sample->GetBufferByIndex(0, &buffer);
        try
        {
            IMFDXGIBuffer* dxgi = null;
            if (ComPtr.TryQuery(buffer, IMFDXGIBuffer.IID_Guid, (void**)&dxgi))
            {
                ID3D11Texture2D* texture = null;
                try
                {
                    dxgi->GetResource(out texture);
                    dxgi->GetSubresourceIndex(out var slice);
                    target.Texture(texture, slice, _color);
                }
                finally { ComPtr.Release(ref texture); ComPtr.Release(ref dxgi); }
                return;
            }
            byte* data;
            buffer->Lock(&data, null, null);
            try { target.Pixels(data, _stride, _height, _color); }
            finally { buffer->Unlock(); }
        }
        finally { ComPtr.Release(ref buffer); }
    }

    /// <summary>NV12 çıkışını seçer; kodlanmış boyutu (16'nın katı) ve renk bilgisini okur.</summary>
    private void NegotiateOutput()
    {
        for (uint i = 0; ; i++)
        {
            IMFMediaType* type = null;
            var hr = _mft->GetOutputAvailableType(0, i, &type);
            if (hr.Failed) throw new MirrorException(MirrorFailure.NoDecoder, $"NV12 {hr}");
            try
            {
                Guid subtype;
                fixed (Guid* key = &PInvoke.MF_MT_SUBTYPE) type->GetGUID(key, &subtype);
                if (subtype != PInvoke.MFVideoFormat_NV12) continue;
                _mft->SetOutputType(0, type, 0);
                type->GetUINT64(PInvoke.MF_MT_FRAME_SIZE, out var size);
                _height = (int)(uint)size;
                _stride = (int)Get(type, PInvoke.MF_MT_DEFAULT_STRIDE, (uint)(size >> 32));
                _color = new(Get(type, PInvoke.MF_MT_YUV_MATRIX, 0) == (uint)MFVideoTransferMatrix.MFVideoTransferMatrix_BT709,
                             Get(type, PInvoke.MF_MT_VIDEO_NOMINAL_RANGE, 0) == (uint)MFNominalRange.MFNominalRange_0_255);
                return;
            }
            finally { ComPtr.Release(ref type); }
        }

        static uint Get(IMFMediaType* type, in Guid key, uint fallback)
        {
            IMFAttributes* a = (IMFAttributes*)type;   // IMFMediaType, IMFAttributes'tan türer
            uint v;
            fixed (Guid* k = &key) return a->GetUINT32(k, &v).Succeeded ? v : fallback;
        }
    }

    private static IMFSample* CreateSample(uint size)
    {
        IMFSample* sample = null;
        IMFMediaBuffer* buffer = null;
        try
        {
            PInvoke.MFCreateSample(&sample).ThrowOnFailure();
            PInvoke.MFCreateMemoryBuffer(size, &buffer).ThrowOnFailure();
            sample->AddBuffer(buffer);
            return sample;
        }
        catch { ComPtr.Release(ref sample); throw; }
        finally { ComPtr.Release(ref buffer); }
    }

    public void Dispose() => ComPtr.Release(ref _mft);
}
