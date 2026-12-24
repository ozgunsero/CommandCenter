using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Agent.Host.Services;

/// <summary>
/// Bu PC'deki Zelora Tune: oyun modu, çalışma modu ve hızlandırma. Yalnızca Zelora'nın yerel borusuna konuşur (2.0.0.7+);
/// her bağlantıda tek satır JSON istek ve tek satır yanıt vardır. Zelora yönetici olarak çalıştığı için buradan başlatılmaz.
/// </summary>
public sealed class ZeloraClient(string pipe = ZeloraClient.PipeName, TimeSpan? replyTimeout = null)
{
    public const string PipeName = "ZeloraTune.Remote.v1";
    private const int MaxReply = 64 * 1024;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);
    private readonly TimeSpan _reply = replyTimeout ?? TimeSpan.FromSeconds(15);

    private sealed record Request(string Op, string? Mode = null, bool? On = null);
    private sealed record Reply(bool Ok, string? Version = null, string? Mode = null, string? Message = null, string? Error = null);

    public Task<ZeloraState> StatusAsync(CancellationToken ct) => SendAsync(new("status"), ct);

    public Task<ZeloraState> ModeAsync(ZeloraMode r, CancellationToken ct) => r.Mode is "game" or "work"
        ? SendAsync(new("mode", r.Mode, r.On), ct)
        : throw new ProtocolException(ErrorCodes.BadRequest, $"bilinmeyen mod: {r.Mode}");

    public Task<ZeloraState> BoostAsync(CancellationToken ct) => SendAsync(new("boost"), ct);

    private async Task<ZeloraState> SendAsync(Request r, CancellationToken ct)
    {
        // Olmayan boruya bağlanmak süre dolana kadar bekletir; önce adına bakılır.
        if (Directory.GetFiles(@"\\.\pipe\", pipe).Length == 0) return NotRunning;
        Reply reply;
        try
        {
            // Sunucuya bu kullanıcının kimliğine bürünme hakkı verilmez (varsayılan: TokenImpersonationLevel.None).
            await using var io = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            await io.ConnectAsync(ConnectTimeout, ct);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(_reply);
            await io.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(r, ProtocolJson.Options) + "\n"), limit.Token);
            await io.FlushAsync(limit.Token);
            reply = JsonSerializer.Deserialize<Reply>(await ReadLineAsync(io, limit.Token), ProtocolJson.Options) ?? throw new JsonException();
        }
        catch (TimeoutException) { throw Unavailable("Zelora Tune meşgul, bağlanılamadı"); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Unavailable("Zelora Tune yanıt vermedi"); }
        catch (UnauthorizedAccessException) { throw Unavailable("Zelora Tune bu kullanıcının bağlanmasına izin vermedi"); }
        catch (FileNotFoundException) { return NotRunning; }
        catch (Exception e) when (e is IOException or JsonException) { throw Unavailable("Zelora Tune'dan anlaşılır yanıt gelmedi"); }

        var mode = reply.Mode is "game" or "work" ? reply.Mode : "none";
        return (reply.Ok, reply.Error) switch
        {
            (true, _) => new("ready", mode, reply.Version, reply.Message),
            (_, "disabled") => new("disabled", null, reply.Version, reply.Message),
            (_, "busy") when r.Op == "status" => new("busy", mode, reply.Version, reply.Message),
            (_, "busy") => throw Unavailable("Zelora Tune başka bir işlem yapıyor, biraz sonra yeniden deneyin"),
            _ => throw Unavailable(string.IsNullOrWhiteSpace(reply.Message) ? "Zelora Tune işlemi yapamadı" : reply.Message),
        };
    }

    private static ZeloraState NotRunning => new("not_running");
    private static ProtocolException Unavailable(string why) => new(ErrorCodes.Unavailable, why);

    private static async Task<byte[]> ReadLineAsync(Stream io, CancellationToken ct)
    {
        using var all = new MemoryStream();
        var buf = new byte[4096];
        int n;
        while ((n = await io.ReadAsync(buf, ct)) > 0)
        {
            var end = Array.IndexOf(buf, (byte)'\n', 0, n);
            all.Write(buf, 0, end < 0 ? n : end);
            if (end >= 0) break;
            if (all.Length > MaxReply) throw new IOException("yanıt çok uzun");
        }
        return all.ToArray();
    }
}
