using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace CommandCenter.PhoneMirror;

/// <summary>
/// Bir telefonun bir yansıtma oturumu: sunucuyu gönderir, başlatır, akışı <see cref="IMirrorSink"/>'e verir ve arkasını toplar.
/// Tek kullanımlıktır; yeniden bağlanmak için yenisi oluşturulur.
/// </summary>
public sealed class MirrorSession(IMirrorAdb adb, string serial, MirrorOptions options, IMirrorSink sink, string? serverPath = null)
{
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(15), RetryDelay = TimeSpan.FromMilliseconds(100);
    private readonly CancellationTokenSource _gone = new();
    private volatile string? _serverError;

    public MirrorState State { get; private set; }
    /// <summary>Arka plan iş parçacığından gelir.</summary>
    public event Action<MirrorState>? StateChanged;

    /// <summary>Telefon adb listesinden düştü: durağan ekranda akış kendiliğinden hata vermediği için dışarıdan bildirilir.</summary>
    public void PhoneGone() => _gone.Cancel();

    /// <summary>İptal edilene kadar sürer; her başka bitiş <see cref="MirrorException"/>'dır.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop, _gone.Token);
        try { await RunCoreAsync(cts.Token); }
        catch (Exception ex)
        {
            if (stop.IsCancellationRequested) { Set(MirrorState.Idle); throw new OperationCanceledException(stop); }
            Set(MirrorState.Failed);
            throw _gone.IsCancellationRequested ? new MirrorException(MirrorFailure.ConnectionLost) : ex switch
            {
                MirrorException => ex,
                IOException or SocketException when _serverError is { } e => new MirrorException(MirrorFailure.ServerFailed, e, ex),
                IOException or SocketException => new MirrorException(MirrorFailure.ConnectionLost, inner: ex),
                _ => new MirrorException(MirrorFailure.Video, ex.Message, ex),
            };
        }
    }

    private async Task RunCoreAsync(CancellationToken ct)
    {
        Set(MirrorState.Preparing);
        var file = serverPath ?? ScrcpyServer.DefaultPath;
        await ScrcpyServer.VerifyAsync(file, ct);

        var scid = RandomNumberGenerator.GetInt32(1, int.MaxValue);
        int? port = null;
        var connected = false;
        IMirrorAdbProcess? server = null;
        try
        {
            await AdbAsync(["push", file, ScrcpyServer.RemotePath(scid)], ct);
            var output = await AdbAsync(["forward", "tcp:0", ScrcpyServer.SocketName(scid)], ct);
            port = int.TryParse(output.Trim(), out var n) ? n : throw new MirrorException(MirrorFailure.ServerFailed, output.Trim());

            Set(MirrorState.Connecting);
            server = adb.Start(serial, ScrcpyServer.Command(scid, options), OnServerLine);
            using var socket = await ConnectAsync(port.Value, server.Exited, ct);
            connected = true;
            await RemoveForwardAsync(port.Value);
            port = null;

            await using var stream = new NetworkStream(socket);
            await ScrcpyStream.ReadStartAsync(stream, ct);
            Set(MirrorState.Live);
            try { await ScrcpyStream.PumpAsync(stream, sink, ct); }
            catch (IOException) when (!ct.IsCancellationRequested)
            {
                // Sunucu hata yazıp çıktıysa son satırı gelsin; asıl neden odur.
                await Task.WhenAny(server.Exited, Task.Delay(TimeSpan.FromSeconds(1), ct));
                throw;
            }
        }
        finally
        {
            server?.Dispose();
            if (port is { } open) await RemoveForwardAsync(open);
            // Sunucu açılınca kendi dosyasını siler; açılamadıysa dosya telefonda kalmasın.
            if (!connected) await QuietAsync(["shell", "rm", "-f", ScrcpyServer.RemotePath(scid)]);
        }
    }

    /// <summary>
    /// adb yönlendirmesi bağlantıyı hep kabul eder; telefonda dinleyen yoksa hemen kapatır. Sunucunun gönderdiği ilk bayt gelince bağlanılmıştır.
    /// </summary>
    private async Task<Socket> ConnectAsync(int port, Task serverExited, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(ConnectLimit);
        var first = new byte[1];
        try
        {
            while (true)
            {
                var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await s.ConnectAsync(IPAddress.Loopback, port, limit.Token);
                    if (await s.ReceiveAsync(first, limit.Token) == 1) return s;
                }
                catch (SocketException) { }
                catch (OperationCanceledException) { s.Dispose(); throw; }
                s.Dispose();
                if (serverExited.IsCompleted)
                    throw new MirrorException(_serverError is { } e ? MirrorText.FromAdb(e) : MirrorFailure.ServerFailed, _serverError);
                await Task.Delay(RetryDelay, limit.Token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new MirrorException(MirrorFailure.Timeout, _serverError); }
    }

    private void OnServerLine(string line)
    {
        // "[server] ERROR: …" ya da adb'nin kendi hatası ("error: device offline", "adb: …"). İlk hata asıl nedendir.
        if (_serverError is null && (line.Contains("ERROR:", StringComparison.Ordinal) || line.StartsWith("error:", StringComparison.Ordinal) || line.StartsWith("adb:", StringComparison.Ordinal)))
            _serverError = line.Replace("[server] ERROR:", "").Trim();
    }

    private async Task<string> AdbAsync(string[] args, CancellationToken ct)
    {
        var (code, output) = await adb.RunAsync(serial, args, ct);
        return code == 0 ? output : throw new MirrorException(MirrorText.FromAdb(output), output.Trim());
    }

    private Task RemoveForwardAsync(int port) => QuietAsync(["forward", "--remove", $"tcp:{port}"]);

    /// <summary>Toplama komutları: iptalden sonra da çalışır, başarısızlığı (ör. kablo çıkmışsa) önemsizdir.</summary>
    private async Task QuietAsync(string[] args)
    {
        try { await adb.RunAsync(serial, args, CancellationToken.None); } catch (MirrorException) { }
    }

    private void Set(MirrorState s)
    {
        if (State == s) return;
        State = s;
        StateChanged?.Invoke(s);
    }
}
