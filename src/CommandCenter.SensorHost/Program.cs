using System.Security.Principal;
using CommandCenter.Sensors;

// CommandCenter.SensorHost — yönetici yetkili (LocalSystem), salt-okunur sensör servisi (01-mimari.md §3).
// MSI tarafından "CommandCenterSensors" adıyla kurulur. CPU sıcaklıkları için PawnIO sürücüsü gerekir
// (LibreHardwareMonitor 0.9.x): winget install --id namazso.PawnIO -e
// Konsoldan deneme: CommandCenter.SensorHost.exe

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(o => o.ServiceName = "CommandCenterSensors");
// Tek bir istemci hatası servisi durdurmasın.
builder.Services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);
builder.Services.AddHostedService<SensorBroadcaster>();
builder.Build().Run();

internal sealed class SensorBroadcaster(ILogger<SensorBroadcaster> log) : BackgroundService
{
    private readonly List<StreamWriter> _clients = [];
    private readonly Lock _gate = new();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        HardwareSensors? sensors = null;
        _ = AcceptLoopAsync(ct);
        log.LogInformation("Sensör servisi başladı (yönetici: {Elevated})", elevated);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                sensors ??= new HardwareSensors();
                var r = sensors.Read();
                var line = SensorPipe.Serialize(new SensorPipe.Message(r.Cpu, r.Gpus, r.StorageTemps, r.CpuName, elevated));
                List<StreamWriter> snapshot;
                lock (_gate) snapshot = [.. _clients];
                foreach (var w in snapshot)
                {
                    try { await w.WriteLineAsync(line); await w.FlushAsync(ct); }
                    catch (Exception) when (!ct.IsCancellationRequested) { Drop(w); }   // istemci (Agent) kapandı: yalnızca onu bırak
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Sensör kütüphanesi hatası: bir sonraki turda yeniden kurulur.
                log.LogWarning(ex, "Sensör okuma hatası");
                try { sensors?.Dispose(); } catch { }
                sensors = null;
                try { await Task.Delay(5000, ct); } catch (OperationCanceledException) { break; }
            }
            try { await Task.Delay(500, ct); } catch (OperationCanceledException) { break; }
        }
        try { sensors?.Dispose(); } catch { }
    }

    private void Drop(StreamWriter w)
    {
        lock (_gate) _clients.Remove(w);
        // Kopmuş pipe'ta Dispose da yazmaya (flush) çalışıp hata fırlatabilir; servis bu yüzden çökmemeli.
        try { w.BaseStream.Dispose(); } catch { }
        try { w.Dispose(); } catch { }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            System.IO.Pipes.NamedPipeServerStream? server = null;
            try
            {
                server = SensorPipe.CreateServer();
                await server.WaitForConnectionAsync(ct);
                lock (_gate) _clients.Add(new StreamWriter(server) { AutoFlush = false });
            }
            catch (OperationCanceledException) { try { server?.Dispose(); } catch { } return; }
            catch (Exception ex)
            {
                log.LogWarning(ex, "pipe bağlantısı kabul edilemedi");
                try { server?.Dispose(); } catch { }
                try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { return; }
            }
        }
    }
}
