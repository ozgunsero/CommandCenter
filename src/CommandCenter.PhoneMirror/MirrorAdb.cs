using System.Diagnostics;
using System.Text;

namespace CommandCenter.PhoneMirror;

public interface IMirrorAdb
{
    Task<(int Code, string Output)> RunAsync(string serial, IReadOnlyList<string> args, CancellationToken ct);
    /// <summary>Uzun süren komut; <see cref="IMirrorAdbProcess.Dispose"/> sonlandırır.</summary>
    IMirrorAdbProcess Start(string serial, IReadOnlyList<string> args, Action<string> onLine);
}

public interface IMirrorAdbProcess : IDisposable
{
    Task Exited { get; }
}

/// <summary>Var olan adb'yi çalıştırır. adb sunucusunu başlatıp izlemek AdbBridge'in işidir.</summary>
public sealed class MirrorAdb(string adbPath) : IMirrorAdb
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    public async Task<(int Code, string Output)> RunAsync(string serial, IReadOnlyList<string> args, CancellationToken ct)
    {
        using var p = new Process { StartInfo = Info(serial, args) };
        Launch(p);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try
        {
            var stdout = p.StandardOutput.ReadToEndAsync(limit.Token);
            var stderr = p.StandardError.ReadToEndAsync(limit.Token);
            await p.WaitForExitAsync(limit.Token);
            return (p.ExitCode, await stdout + await stderr);
        }
        catch (OperationCanceledException)
        {
            Kill(p);
            ct.ThrowIfCancellationRequested();
            throw new MirrorException(MirrorFailure.Timeout, $"adb {args[0]}");
        }
    }

    public IMirrorAdbProcess Start(string serial, IReadOnlyList<string> args, Action<string> onLine)
    {
        var p = new Process { StartInfo = Info(serial, args) };
        p.OutputDataReceived += (_, e) => { if (e.Data is { Length: > 0 } l) onLine(l); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } l) onLine(l); };
        try { Launch(p); }
        catch (Exception) { p.Dispose(); throw; }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return new Running(p);
    }

    private ProcessStartInfo Info(string serial, IReadOnlyList<string> args)
    {
        var info = new ProcessStartInfo(adbPath)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        info.ArgumentList.Add("-s");
        info.ArgumentList.Add(serial);
        foreach (var a in args) info.ArgumentList.Add(a);
        return info;
    }

    private static void Launch(Process p)
    {
        try { p.Start(); }
        catch (System.ComponentModel.Win32Exception ex) { throw new MirrorException(MirrorFailure.AdbMissing, ex.Message, ex); }
    }

    private static void Kill(Process p)
    {
        try { p.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
    }

    private sealed class Running : IMirrorAdbProcess
    {
        private readonly Process _process;
        public Task Exited { get; }

        public Running(Process p)
        {
            _process = p;
            Exited = p.WaitForExitAsync();
        }

        public void Dispose()
        {
            Kill(_process);
            _ = Exited.ContinueWith(_ => _process.Dispose(), TaskScheduler.Default);
        }
    }
}
