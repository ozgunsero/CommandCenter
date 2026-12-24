using NAudio.Wave;

namespace CommandCenter.PhoneMirror.Audio;

/// <summary>Telefonun sesini Windows'un varsayılan hoparlöründen çalar; aygıt değişince (kulaklık takılınca) ses kendiliğinden ona geçer.</summary>
public sealed class MirrorAudio : IMirrorAudio, IDisposable
{
    private const int BytesPerMs = 48000 * 4 / 1000;
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(3);

    private readonly JitterBuffer _buffer;
    private readonly Lock _gate = new();
    private WasapiPlayer? _player;
    private Task _opening = Task.CompletedTask;
    private DateTime _nextTry;
    private volatile bool _muted;
    private bool _closed;

    /// <summary>Kablosuz bağlantı daha düzensizdir, biraz daha çok biriktirilir.</summary>
    public MirrorAudio(PhoneLink link) => _buffer = new JitterBuffer((link == PhoneLink.Wifi ? 120 : 60) * BytesPerMs);

    /// <summary>Yalnızca bu telefonun PC'deki sesi susar.</summary>
    public bool Muted { get => _muted; set { _muted = value; if (value) _buffer.Clear(); } }

    /// <summary>Telefon sesini veremiyor. Arka plan iş parçacığından gelir.</summary>
    public event Action? Refused;

    void IMirrorAudio.Unavailable() => Refused?.Invoke();

    void IMirrorAudio.Samples(ReadOnlySpan<byte> pcm)
    {
        if (_muted) return;
        _buffer.Write(pcm);
        lock (_gate)
        {
            // İlk ses gelince açılır; aygıt yoksa ya da hata verdiyse birkaç saniyede bir yeniden denenir.
            if (_closed || _player is not null || !_opening.IsCompleted || DateTime.UtcNow < _nextTry) return;
            _nextTry = DateTime.UtcNow + RetryAfter;
            _opening = Task.Run(OpenAsync);
        }
    }

    private async Task OpenAsync()
    {
        WasapiPlayer? player = null;
        try
        {
            var opened = player = await new WasapiPlayerBuilder().WithDefaultDeviceStreamRouting().WithLatency(30).BuildAsync();
            player.PlaybackStopped += (_, _) => Drop(opened);
            player.Init(new Source(_buffer));
            player.Play();
            lock (_gate)
            {
                if (_closed) return;
                (_player, player) = (player, null);
            }
        }
        catch (Exception) { }   // ses aygıtı yok ya da meşgul: görüntü sürer, yeniden denenir
        finally { player?.Dispose(); }
    }

    /// <summary>Aygıt hatayla durdu; sıradaki ses paketi yenisini açar.</summary>
    private void Drop(WasapiPlayer player)
    {
        lock (_gate)
        {
            if (_player != player) return;
            _player = null;
        }
        _ = Task.Run(player.Dispose);   // olay, oynatıcının kendi iş parçacığından gelir; Dispose onu bekler
    }

    public void Dispose()
    {
        WasapiPlayer? player;
        lock (_gate) { _closed = true; (player, _player) = (_player, null); }
        player?.Dispose();
    }

    private sealed class Source(JitterBuffer buffer) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = new(48000, 16, 2);
        public int Read(Span<byte> pcm) { buffer.Read(pcm); return pcm.Length; }
    }
}
