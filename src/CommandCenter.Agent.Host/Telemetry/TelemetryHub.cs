using CommandCenter.Core.Alerts;
using CommandCenter.Core.Protocol;
using CommandCenter.Sensors;

namespace CommandCenter.Agent.Host.Telemetry;

/// <summary>
/// Sensörleri örnekler, son kareyi önbellekte tutar ve eşik motorunu besler.
/// Kaynak önceliği: SensorHost servisi (yönetici, sıcaklıklar dahil) → süreç içi LibreHardwareMonitor (sınırlı).
/// </summary>
public sealed class TelemetryHub : IDisposable
{
    private readonly SensorPipeClient _pipe = new();
    private readonly SystemMetrics _system = new();
    private readonly Lazy<HardwareSensors?> _inProc = new(() =>
    {
        try { return new HardwareSensors(); } catch (Exception) { return null; }
    });
    private readonly AlertEngine _alerts;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _gate = new();
    private readonly List<TelemetryFrame> _history = [];
    private volatile int _intervalMs = 1000;

    public TelemetryFrame Latest { get; private set; } = new();
    public DateTimeOffset LatestAt { get; private set; }
    public string? CpuName { get; private set; }
    public IReadOnlyList<string> GpuNames { get; private set; } = [];
    /// <summary>"service" | "inproc" | "basic"</summary>
    public string Source { get; private set; } = "basic";
    public bool HasCpuTemp => Latest.Cpu?.Temp is not null;

    public event Action<TelemetryFrame>? Sampled;
    public event Action<AlertEvent>? Alert;

    public TelemetryHub(AlertEngine alerts)
    {
        _alerts = alerts;
        _ = Task.Run(LoopAsync);
    }

    /// <summary>En hızlı abonenin aralığına göre örnekleme (en az 250 ms, en fazla 1000 ms; eşikler için ≥1 Hz).</summary>
    public void SetSampleInterval(int ms) => _intervalMs = Math.Clamp(ms, 250, 1000);

    /// <summary>Son 120 kare (arayüz grafikleri için).</summary>
    public IReadOnlyList<TelemetryFrame> History { get { lock (_gate) return _history.ToList(); } }

    private async Task LoopAsync()
    {
        long seq = 0;
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var frame = Sample() with { Seq = ++seq };
                Latest = frame;
                LatestAt = DateTimeOffset.UtcNow;
                lock (_gate)
                {
                    _history.Add(frame);
                    if (_history.Count > 120) _history.RemoveAt(0);
                }
                Sampled?.Invoke(frame);
                foreach (var e in _alerts.Evaluate(MetricPaths.Flatten(frame), DateTimeOffset.UtcNow))
                    Alert?.Invoke(e);
            }
            catch (Exception) { /* tek bir örnekleme hatası döngüyü durdurmaz */ }

            try { await Task.Delay(_intervalMs, _cts.Token); } catch (OperationCanceledException) { return; }
        }
    }

    private TelemetryFrame Sample()
    {
        CpuMetrics? cpu = null;
        IReadOnlyList<GpuMetrics> gpus = [];
        IReadOnlyList<double?> storageTemps = [];

        if (_pipe.Latest is { } m)
        {
            Source = "service";
            cpu = m.Cpu; gpus = m.Gpus; storageTemps = m.StorageTemps; CpuName = m.CpuName;
        }
        else if (_inProc.Value is { } hw)
        {
            Source = "inproc";
            var r = hw.Read();
            cpu = r.Cpu; gpus = r.Gpus; storageTemps = r.StorageTemps; CpuName = r.CpuName;
        }
        else Source = "basic";

        cpu ??= new CpuMetrics();
        if (cpu.Load is null) cpu = cpu with { Load = _system.CpuLoadFallback() };
        GpuNames = gpus.Select(g => g.Name ?? g.Id).ToList();

        return new TelemetryFrame
        {
            Cpu = cpu,
            Gpu = gpus,
            Ram = SystemMetrics.Ram(),
            Disk = _system.Disks(storageTemps),
            Net = _system.Network(),
        };
    }

    public IReadOnlyList<string> Caps()
    {
        var caps = new List<string> { "telemetry.cpu_load", "telemetry.ram", "telemetry.disk", "telemetry.net" };
        if (HasCpuTemp) caps.Add("telemetry.cpu_temp");
        if (Latest.Gpu is { Count: > 0 }) caps.Add("telemetry.gpu");
        return caps;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _pipe.Dispose();
        _system.Dispose();
        if (_inProc.IsValueCreated) _inProc.Value?.Dispose();
    }
}
