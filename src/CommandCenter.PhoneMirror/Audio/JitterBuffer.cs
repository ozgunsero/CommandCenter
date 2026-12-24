namespace CommandCenter.PhoneMirror.Audio;

/// <summary>
/// Telefondan düzensiz gelen sesi düzenli çalmak için ara bellek. <c>target</c> kadar birikince çalmaya başlar; bağlantı yetişemezse sessizlik verip
/// yeniden biriktirir, üç katını aşarsa eskisini atar. Böylece gecikme hiçbir zaman büyümez.
/// </summary>
/// <param name="target">Bayt; örnek boyutunun (4) katı olmalı.</param>
// Telefonun ve PC'nin saatleri çok az farklıdır; fark uzun oturumda tek bir kısa atlama olarak duyulur. Sorun olursa yeniden örnekleme eklenmeli.
internal sealed class JitterBuffer(int target)
{
    private readonly Lock _gate = new();
    private readonly byte[] _ring = new byte[target * 3];
    private int _start, _count;
    private bool _playing;

    public void Write(ReadOnlySpan<byte> pcm)
    {
        lock (_gate)
        {
            if (pcm.Length > target) pcm = pcm[^target..];
            if (_count + pcm.Length > _ring.Length) Skip(_count + pcm.Length - target);
            var end = (_start + _count) % _ring.Length;
            var first = Math.Min(pcm.Length, _ring.Length - end);
            pcm[..first].CopyTo(_ring.AsSpan(end));
            pcm[first..].CopyTo(_ring);
            _count += pcm.Length;
        }
    }

    /// <summary>Her zaman tamamını doldurur; eksik kalan sessizliktir.</summary>
    public void Read(Span<byte> pcm)
    {
        lock (_gate)
        {
            _playing |= _count >= target;
            var n = _playing ? Math.Min(pcm.Length, _count) : 0;
            var first = Math.Min(n, _ring.Length - _start);
            _ring.AsSpan(_start, first).CopyTo(pcm);
            _ring.AsSpan(0, n - first).CopyTo(pcm[first..]);
            Skip(n);
            pcm[n..].Clear();
            _playing &= n == pcm.Length;
        }
    }

    public void Clear() { lock (_gate) { Skip(_count); _playing = false; } }

    private void Skip(int n)
    {
        _start = (_start + n) % _ring.Length;
        _count -= n;
    }
}
