using System.Diagnostics;

namespace CommandCenter.Agent.Host.Services;

public sealed record CliResult(int ExitCode, string Output);

/// <summary>
/// Kurulu bir komut satırı aracını süre sınırıyla, penceresiz ve boş bir klasörde çalıştırır; süre dolarsa alt işlemleriyle kapatır.
/// PhoneBox'ın ToolProcess'inden uyarlanmıştır (MIT, © 2026 Ersin KOÇ; THIRD-PARTY-NOTICES.md).
/// </summary>
internal static class CliTool
{
    public static ProcessStartInfo Start(string exe, params string[] args)
    {
        var s = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = NeutralDir(),
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in args) s.ArgumentList.Add(a);
        return s;
    }

    /// <summary>Araçlar çalıştıkları klasörün ayar ve talimat dosyalarını okur; boş klasörde okuyacak bir şey yoktur.</summary>
    private static string NeutralDir() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "CommandCenter-cli")).FullName;

    public static async Task<CliResult> RunAsync(ProcessStartInfo start, TimeSpan timeout, CancellationToken ct)
    {
        using var p = Process.Start(start) ?? throw new IOException("başlatılamadı: " + Path.GetFileName(start.FileName));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        try
        {
            p.StandardInput.Close();
            var output = p.StandardOutput.ReadToEndAsync(deadline.Token);
            var error = DrainAsync(p.StandardError, deadline.Token);
            await p.WaitForExitAsync(deadline.Token);
            await error;
            return new CliResult(p.ExitCode, await output);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(Path.GetFileName(start.FileName) + " zamanında yanıt vermedi"); }
        finally { Kill(p); }
    }

    /// <summary>Tanılama çıktısı okunur ama tutulmaz: hesap bilgisi içerebilir.</summary>
    public static async Task DrainAsync(StreamReader reader, CancellationToken ct)
    {
        var buffer = new char[4096];
        while (await reader.ReadAsync(buffer.AsMemory(), ct) > 0) { }
    }

    public static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
    }

    /// <summary>PATH'teki ilk eşleşme.</summary>
    public static string? OnPath(params string[] names) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .SelectMany(d => names.Select(n => Path.Combine(d.Trim('"'), n))).FirstOrDefault(p => Path.IsPathFullyQualified(p) && File.Exists(p));
}
