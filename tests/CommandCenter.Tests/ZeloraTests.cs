using System.IO.Pipes;
using System.Text.Json;
using CommandCenter.Agent.Host.Services;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Tests;

/// <summary>Zelora Tune'un yerine geçen boru sunucusu; gerçek programa dokunulmaz (boru adı her örnekte farklıdır).</summary>
public sealed class FakeZelora : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    public string Pipe { get; } = "CcTest.Zelora." + Guid.NewGuid().ToString("N");
    public ZeloraClient Client => new(Pipe, TimeSpan.FromSeconds(5));
    public List<string> Requests { get; } = [];
    public string Mode { get; set; } = "none";
    public string? Error { get; set; }
    public string? Raw { get; set; }
    public TimeSpan BoostTime { get; set; } = TimeSpan.Zero;

    public FakeZelora()
    {
        var first = NewPipe();   // boru, yapıcı dönmeden var olsun
        _loop = Task.Run(async () =>
        {
            for (var pipe = first; ; pipe = NewPipe())
            {
                try { await pipe.WaitForConnectionAsync(_stop.Token); }
                catch (OperationCanceledException) { await pipe.DisposeAsync(); return; }
                _ = ServeAsync(pipe);
            }
        });
    }

    private NamedPipeServerStream NewPipe() => new(Pipe, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        await using var _ = pipe;
        try
        {
            var line = await new StreamReader(pipe).ReadLineAsync(_stop.Token) ?? "";
            lock (Requests) Requests.Add(line);
            var r = JsonDocument.Parse(line).RootElement;
            string? message = null;
            if (Error is null)
                switch (r.GetProperty("op").GetString())
                {
                    case "mode": Mode = r.GetProperty("on").GetBoolean() ? r.GetProperty("mode").GetString()! : "none"; break;
                    case "boost": await Task.Delay(BoostTime, _stop.Token); message = "1,2 GB bellek boşaltıldı"; break;
                }
            var reply = Raw ?? JsonSerializer.Serialize(new { ok = Error is null, version = "2.0.0.7", mode = Error == "disabled" ? null : Mode, message, error = Error });
            await pipe.WriteAsync(System.Text.Encoding.UTF8.GetBytes(reply + "\n"), _stop.Token);
            await pipe.ReadAsync(new byte[1], _stop.Token);   // istemci okuyup kapatana kadar bekle
        }
        catch (Exception e) when (e is IOException or OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync() { await _stop.CancelAsync(); await _loop; }
}

public class ZeloraTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task NoPipeMeansNotRunning()
    {
        var c = new ZeloraClient("CcTest.Zelora.yok");
        Assert.Equal(new ZeloraState("not_running"), await c.StatusAsync(None));
        Assert.Equal("not_running", (await c.ModeAsync(new("game", true), None)).Status);
        Assert.Equal("not_running", (await c.BoostAsync(None)).Status);
    }

    [Fact]
    public async Task ModesAndBoostUseTheAgreedLines()
    {
        await using var z = new FakeZelora();
        Assert.Equal(new ZeloraState("ready", "none", "2.0.0.7"), await z.Client.StatusAsync(None));
        Assert.Equal("game", (await z.Client.ModeAsync(new("game", true), None)).Mode);
        Assert.Equal("none", (await z.Client.ModeAsync(new("game", false), None)).Mode);
        Assert.Equal("1,2 GB bellek boşaltıldı", (await z.Client.BoostAsync(None)).Message);
        Assert.Equal(["""{"op":"status"}""", """{"op":"mode","mode":"game","on":true}""", """{"op":"mode","mode":"game","on":false}""", """{"op":"boost"}"""], z.Requests);
        await Assert.ThrowsAsync<ProtocolException>(() => z.Client.ModeAsync(new("turbo", true), None));
        Assert.Equal(4, z.Requests.Count);   // bilinmeyen mod Zelora'ya gitmez
    }

    [Fact]
    public async Task ErrorsBecomeStatesOrReadableMessages()
    {
        await using var z = new FakeZelora { Error = "disabled" };
        Assert.Equal(new ZeloraState("disabled", null, "2.0.0.7"), await z.Client.ModeAsync(new("game", true), None));
        z.Error = "busy";
        Assert.Equal("busy", (await z.Client.StatusAsync(None)).Status);
        Assert.Contains("başka bir işlem", (await Assert.ThrowsAsync<ProtocolException>(() => z.Client.BoostAsync(None))).Message);
        z.Error = "failed";
        Assert.Equal(ErrorCodes.Unavailable, (await Assert.ThrowsAsync<ProtocolException>(() => z.Client.BoostAsync(None))).Code);
        z.Raw = "bozuk";
        Assert.Equal(ErrorCodes.Unavailable, (await Assert.ThrowsAsync<ProtocolException>(() => z.Client.StatusAsync(None))).Code);
    }

    [Fact]
    public async Task SilentZeloraTimesOut()
    {
        await using var z = new FakeZelora { BoostTime = TimeSpan.FromMinutes(1) };
        var e = await Assert.ThrowsAsync<ProtocolException>(() => new ZeloraClient(z.Pipe, TimeSpan.FromMilliseconds(300)).BoostAsync(None));
        Assert.Contains("yanıt vermedi", e.Message);
    }
}
