using System.Security.Principal;
using CommandCenter.Sensors;

// CommandCenter.SensorHost — yönetici yetkili, salt-okunur sensör servisi (01-mimari.md §3).
// Kurulum (yönetici PowerShell):
//   sc.exe create CommandCenterSensors binPath= "<yol>\CommandCenter.SensorHost.exe" start= auto
//   sc.exe start CommandCenterSensors
// Konsoldan deneme: CommandCenter.SensorHost.exe --console

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(o => o.ServiceName = "CommandCenterSensors");
builder.Services.AddHostedService<SensorBroadcaster>();
builder.Build().Run();

internal sealed class SensorBroadcaster(ILogger<SensorBroadcaster> log) : BackgroundService
{
    private readonly List<StreamWriter> _clients = [];
    private readonly Lock _gate = new();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        using var sensors = new HardwareSensors();
        log.LogInformation("Sensör servisi başladı (yönetici: {Elevated})", elevated);
        _ = AcceptLoopAsync(ct);

        while (!ct.IsCancellationRequested)
        {
            var r = sensors.Read();
            var line = SensorPipe.Serialize(new SensorPipe.Message(r.Cpu, r.Gpus, r.StorageTemps, r.CpuName, elevated));
            List<StreamWriter> snapshot;
            lock (_gate) snapshot = [.. _clients];
            foreach (var w in snapshot)
            {
                try { await w.WriteLineAsync(line); await w.FlushAsync(ct); }
                catch (Exception) { lock (_gate) _clients.Remove(w); await w.DisposeAsync(); }
            }
            await Task.Delay(500, ct);
        }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var server = SensorPipe.CreateServer();
            try
            {
                await server.WaitForConnectionAsync(ct);
                lock (_gate) _clients.Add(new StreamWriter(server) { AutoFlush = false });
            }
            catch (OperationCanceledException) { await server.DisposeAsync(); return; }
            catch (Exception ex) { log.LogWarning(ex, "pipe bağlantısı kabul edilemedi"); await server.DisposeAsync(); }
        }
    }
}
