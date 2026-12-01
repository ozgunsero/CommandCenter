using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Sensors;

/// <summary>SensorHost servisi ile Agent arasındaki salt-okunur pipe sözleşmesi (01-mimari.md §3).</summary>
public static class SensorPipe
{
    public const string Name = "ccbridge-sensors";

    public sealed record Message(CpuMetrics? Cpu, IReadOnlyList<GpuMetrics> Gpus, IReadOnlyList<StorageReading>? Storage, string? CpuName, bool Elevated);

    public static NamedPipeServerStream CreateServer()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.Read, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(Name, PipeDirection.Out, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    public static string Serialize(Message m) => JsonSerializer.Serialize(m, ProtocolJson.Options);
    public static Message? Deserialize(string line)
    {
        try { return JsonSerializer.Deserialize<Message>(line, ProtocolJson.Options); }
        catch (JsonException) { return null; }
    }
}

/// <summary>Agent tarafı: servis varsa pipe'tan okur, yoksa (veya bağlantı koparsa) <c>null</c> döner.</summary>
public sealed class SensorPipeClient : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private volatile SensorPipe.Message? _latest;
    private DateTimeOffset _latestAt;

    public bool Connected => _latest is not null && DateTimeOffset.UtcNow - _latestAt < TimeSpan.FromSeconds(3);
    public SensorPipe.Message? Latest => Connected ? _latest : null;

    public SensorPipeClient() => _ = Task.Run(LoopAsync);

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeClientStream(".", SensorPipe.Name, PipeDirection.In, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(2000, _cts.Token);
                using var reader = new StreamReader(pipe);
                while (await reader.ReadLineAsync(_cts.Token) is { } line)
                {
                    if (SensorPipe.Deserialize(line) is { } m) { _latest = m; _latestAt = DateTimeOffset.UtcNow; }
                }
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested) { return; }
            catch (Exception) { /* servis yok: sınırlı mod */ }
            try { await Task.Delay(5000, _cts.Token); } catch (OperationCanceledException) { return; }
        }
    }

    public void Dispose() { _cts.Cancel(); _cts.Dispose(); }
}
