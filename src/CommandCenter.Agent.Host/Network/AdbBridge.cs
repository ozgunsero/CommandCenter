using System.Diagnostics;

namespace CommandCenter.Agent.Host.Network;

public sealed record UsbDevice(string Serial, string State, bool Reversed, string? Error);

/// <summary>
/// USB bağlantısı: <c>adb track-devices</c> ile cihazları izler ve her yetkili cihaz için
/// <c>adb reverse tcp:PORT tcp:PORT</c> kurar (02-baglanti-eslestirme.md §4.1).
/// </summary>
public sealed class AdbBridge : IDisposable
{
    private readonly Func<string?> _configuredPath;
    private readonly int _port;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _gate = new();
    private Dictionary<string, UsbDevice> _devices = [];

    public string? AdbPath { get; private set; }
    /// <summary>"ok" | "missing" | "error"</summary>
    public string Status { get; private set; } = "missing";
    public string? StatusDetail { get; private set; }
    public IReadOnlyList<UsbDevice> Devices { get { lock (_gate) return _devices.Values.ToList(); } }
    public event Action? Changed;

    public AdbBridge(Func<string?> configuredPath, int port)
    {
        _configuredPath = configuredPath;
        _port = port;
        _ = Task.Run(LoopAsync);
    }

    /// <summary>Uygulamayla gelen kurulum betiği: indirir, SHA-1 + imza doğrular, PATH'e ekler.</summary>
    public static string? InstallScript() =>
        Path.Combine(AppContext.BaseDirectory, "Scripts", "install-adb.ps1") is { } p && File.Exists(p) ? p : null;

    /// <summary>Betiği yönetici onayıyla (UAC) görünür bir pencerede çalıştırır; bitince true.</summary>
    public static async Task<bool> RunInstallerAsync()
    {
        if (InstallScript() is not { } script) return false;
        try
        {
            using var p = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\"")
            {
                UseShellExecute = true, Verb = "runas",
            });
            if (p is null) return false;
            await p.WaitForExitAsync();
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; } // UAC reddedildi
    }

    public static string? Locate(string? configured)
    {
        var candidates = new List<string?>
        {
            configured,
            Path.Combine(AppContext.BaseDirectory, "platform-tools", "adb.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Android\Sdk\platform-tools\adb.exe"),
            Environment.GetEnvironmentVariable("ANDROID_HOME") is { } h ? Path.Combine(h, @"platform-tools\adb.exe") : null,
        };
        candidates.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => Path.Combine(p.Trim('"'), "adb.exe")));
        return candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && File.Exists(c));
    }

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            AdbPath = Locate(_configuredPath());
            if (AdbPath is null)
            {
                SetStatus("missing", "Android Platform Tools (adb) bulunamadı");
            }
            else
            {
                try { await TrackAsync(AdbPath, _cts.Token); }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested) { return; }
                catch (Exception ex) { SetStatus("error", ex.Message); }
            }
            try { await Task.Delay(TimeSpan.FromSeconds(10), _cts.Token); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task TrackAsync(string adb, CancellationToken ct)
    {
        await RunAsync(adb, "start-server", ct);
        var psi = new ProcessStartInfo(adb, "track-devices")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("adb başlatılamadı");
        try
        {
            ExitJob.Add(p);
            await using var reg = ct.Register(() => Kill(p)); // Dispose: iptal, süreci beklemeden kapatır
            SetStatus("ok", null);
            var reader = p.StandardOutput;
            var lenBuf = new char[4];
            while (!ct.IsCancellationRequested)
            {
                if (await ReadExactAsync(reader, lenBuf, ct) < 4) break;
                var len = Convert.ToInt32(new string(lenBuf), 16);
                var payload = new char[len];
                if (len > 0 && await ReadExactAsync(reader, payload, ct) < len) break;
                await OnDevicesAsync(adb, new string(payload), ct);
            }
        }
        finally { Kill(p); } // using yalnızca tutamacı bırakır; süreç kendiliğinden kapanmaz
        lock (_gate) _devices = [];
        Changed?.Invoke();
    }

    private async Task OnDevicesAsync(string adb, string payload, CancellationToken ct)
    {
        var next = new Dictionary<string, UsbDevice>();
        foreach (var line in payload.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\t');
            if (parts.Length < 2) continue;
            var (serial, state) = (parts[0].Trim(), parts[1].Trim());
            UsbDevice? prev;
            lock (_gate) _devices.TryGetValue(serial, out prev);
            if (state == "device" && prev is not { Reversed: true })
            {
                var (code, output) = await RunAsync(adb, $"-s {serial} reverse tcp:{_port} tcp:{_port}", ct);
                next[serial] = new UsbDevice(serial, state, code == 0, code == 0 ? null : output.Trim());
            }
            else next[serial] = new UsbDevice(serial, state, state == "device" && prev?.Reversed == true, prev?.Error);
        }
        lock (_gate) _devices = next;
        Changed?.Invoke();
    }

    /// <summary>Elle yeniden deneme (arayüz düğmesi).</summary>
    public async Task RetryAsync()
    {
        if (AdbPath is null) return;
        lock (_gate) _devices = _devices.ToDictionary(kv => kv.Key, kv => kv.Value with { Reversed = false });
        foreach (var d in Devices.Where(d => d.State == "device"))
        {
            var (code, output) = await RunAsync(AdbPath, $"-s {d.Serial} reverse tcp:{_port} tcp:{_port}", _cts.Token);
            lock (_gate) _devices[d.Serial] = d with { Reversed = code == 0, Error = code == 0 ? null : output.Trim() };
        }
        Changed?.Invoke();
    }

    /// <summary>Yalnızca süreci kapatır, altındakileri değil: adb sunucusunu o başlatmış olabilir.</summary>
    private static void Kill(Process p)
    {
        try { p.Kill(); } catch (Exception) { } // zaten kapanmış
    }

    /// <summary>
    /// '\r' atlanır: adb.exe çıktıyı metin kipinde yazar ("\n" yerine "\r\n"), uzunluk öneki ise "\n" ile sayılmıştır.
    /// Atlanmazsa listede telefon varken gelen her değişiklikte okuma kayar.
    /// </summary>
    private static async Task<int> ReadExactAsync(StreamReader r, char[] buf, CancellationToken ct)
    {
        var read = 0;
        while (read < buf.Length)
        {
            var end = read + await r.ReadAsync(buf.AsMemory(read), ct);
            if (end == read) break;
            for (var i = read; i < end; i++)
                if (buf[i] != '\r') buf[read++] = buf[i];
        }
        return read;
    }

    private static async Task<(int Code, string Output)> RunAsync(string exe, string args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        return (p.ExitCode, await stdout + await stderr);
    }

    private void SetStatus(string status, string? detail)
    {
        if (Status == status && StatusDetail == detail) return;
        Status = status; StatusDetail = detail;
        Changed?.Invoke();
    }

    public void Dispose() => _cts.Cancel();
}
