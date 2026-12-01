using System.Diagnostics;
using System.ServiceProcess;

namespace CommandCenter.Agent.Host.Telemetry;

/// <summary>
/// CPU sıcaklığı için gereken iki parçanın durumu: SensorHost servisi (LocalSystem) ve PawnIO sürücüsü.
/// Kurulum/başlatma her zaman kullanıcının UAC onayıyla yapılır; uygulama kendisi yetki yükseltmez.
/// </summary>
public static class SensorSetup
{
    public const string ServiceName = "CommandCenterSensors";
    public const string PawnIoService = "PawnIO";
    public const string PawnIoWingetId = "namazso.PawnIO";

    /// <summary>"running" | "stopped" | "missing"</summary>
    public static string ServiceState() => Query(ServiceName);
    public static string PawnIoState() => Query(PawnIoService);

    private static string Query(string name)
    {
        try
        {
            using var sc = new ServiceController(name);
            return sc.Status == ServiceControllerStatus.Running ? "running" : "stopped";
        }
        catch (InvalidOperationException) { return "missing"; }
    }

    /// <summary>Servisi başlatır (UAC). Başarı, kullanıcının onayına bağlıdır.</summary>
    public static async Task<bool> StartServiceAsync()
    {
        var ok = await RunElevatedAsync("sc.exe", $"start {ServiceName}");
        await Task.Delay(1500);
        return ok && ServiceState() == "running";
    }

    /// <summary>Kurulumla gelen resmi, imzalı PawnIO_setup.exe (yoksa winget kullanılır).</summary>
    public static string? BundledSetup()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "thirdparty", "PawnIO_setup.exe");
        if (!File.Exists(path)) return null;
        // Yalnızca doğrulanmış resmi dosya (2.2.0, imza: CN=namazso.eu) çalıştırılır: özet sabitlenmiştir.
        try
        {
            using var fs = File.OpenRead(path);
            var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(fs));
            return sha == PawnIoSetupSha256 ? path : null;
        }
        catch (IOException) { return null; }
    }

    /// <summary>installer/thirdparty/PawnIO-NOTICE.txt ve packaging/build-release.ps1 ile aynı değer.</summary>
    public const string PawnIoSetupSha256 = "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032";

    /// <summary>
    /// PawnIO'yu kurar: önce kurulumla gelen resmi dosya (-install), yoksa resmi winget paketi. Ardından servisi yeniden başlatır.
    /// </summary>
    public static async Task<bool> InstallPawnIoAsync()
    {
        if (BundledSetup() is { } setup)
        {
            var done = await RunElevatedAsync(setup, "-install", visible: true);
            if (PawnIoState() != "missing")
            {
                await RunElevatedAsync("powershell.exe", $"-NoProfile -Command \"sc.exe stop {ServiceName} | Out-Null; Start-Sleep 2; sc.exe start {ServiceName} | Out-Null\"");
                return true;
            }
            if (done) return false;
        }
        var script =
            $"winget install --id {PawnIoWingetId} -e --source winget; " +
            $"if ($LASTEXITCODE -eq 0) {{ sc.exe stop {ServiceName} | Out-Null; Start-Sleep 2; sc.exe start {ServiceName} | Out-Null }}; " +
            "Write-Host ''; Write-Host 'Bitti. Bu pencereyi kapatabilirsiniz.'; Start-Sleep 4";
        var ok = await RunElevatedAsync("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"{script}\"", visible: true);
        return ok && PawnIoState() != "missing";
    }

    private static async Task<bool> RunElevatedAsync(string exe, string args, bool visible = false)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            {
                UseShellExecute = true, Verb = "runas",
                WindowStyle = visible ? ProcessWindowStyle.Normal : ProcessWindowStyle.Hidden,
            });
            if (p is null) return false;
            await p.WaitForExitAsync();
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; } // kullanıcı UAC'yi reddetti
    }
}
