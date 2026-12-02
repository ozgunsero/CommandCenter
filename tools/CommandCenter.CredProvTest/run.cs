// Kilit ekranı bileşenini LogonUI olmadan uçtan uca dener:
//   RemoteUnlock (gerçek PC kodu, Debug) ←boru→ harness.exe ←COM→ CommandCenter.CredentialProvider.dll (CC_TEST derlemesi)
// Önce: MSBuild ile bileşeni -p:CcTest=true ve harness'i derleyin (bkz. README.md).
// Çalıştırma: dotnet run tools/CommandCenter.CredProvTest/run.cs
#:property TargetFramework=net10.0-windows10.0.19041.0
#:property PublishAot=false
#:project ../../src/CommandCenter.Agent.Host
using System.Diagnostics;
using CommandCenter.Agent.Host.Desktop;

var root = Path.GetFullPath(Path.Combine(AppContext.GetData("EntryPointFileDirectoryPath") as string ?? ".", "..", ".."));
var testDir = Path.Combine(root, "artifacts", "credprov", "Test");
var dll = Path.Combine(testDir, "CommandCenter.CredentialProvider.dll");
var harness = Path.Combine(testDir, "harness.exe");
if (!File.Exists(dll) || !File.Exists(harness)) { Console.Error.WriteLine($"Önce test derlemelerini üretin: {testDir}"); return 2; }

var failures = 0;
foreach (var (kind, scenario) in new[] { ("msa", "logon"), ("local", "logon"), ("msa", "unlock"), ("local", "unlock"), ("msa", "boot"), ("local", "boot") })
{
    var pipe = "CommandCenter.UnlockTest." + Guid.NewGuid().ToString("N")[..8];
    Environment.SetEnvironmentVariable("CC_TEST_UNLOCK_PIPE", pipe);
    Environment.SetEnvironmentVariable("CC_DEV_ASSUME_LOCKED", "1");
    Environment.SetEnvironmentVariable("CC_DEV_ASSUME_UNLOCK_PROVIDER", "1");
    var password = "Deneme-" + Guid.NewGuid().ToString("N")[..6] + "çğ";   // Türkçe karakterli test şifresi

    await using var unlock = new RemoteUnlock(() => true);
    var diag = new List<string>();
    unlock.Diagnostic += (t, ok) => { lock (diag) diag.Add((ok ? "" : "!") + t); };
    unlock.Start();

    var psi = new ProcessStartInfo(harness) { RedirectStandardOutput = true, UseShellExecute = false, StandardOutputEncoding = System.Text.Encoding.UTF8 };
    psi.ArgumentList.Add(dll); psi.ArgumentList.Add(kind); psi.ArgumentList.Add(password); psi.ArgumentList.Add(scenario);
    using var p = Process.Start(psi)!;
    var ready = new TaskCompletionSource();
    var output = new List<string>();
    p.OutputDataReceived += (_, e) => { if (e.Data is null) return; lock (output) output.Add(e.Data); if (e.Data == "HAZIR") ready.TrySetResult(); };
    p.BeginOutputReadLine();

    string verdict;
    try
    {
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await unlock.UnlockAsync(password, CancellationToken.None);
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        verdict = p.ExitCode == 0 ? "GEÇTİ" : $"KALDI (düzenek çıkışı {p.ExitCode})";
    }
    catch (Exception e) { verdict = "KALDI: " + e.Message; if (!p.HasExited) p.Kill(); }
    if (!verdict.StartsWith("GEÇTİ")) failures++;

    Console.WriteLine($"── {kind}/{scenario}: {verdict}");
    lock (output) foreach (var l in output) Console.WriteLine("   düzenek | " + l);
    lock (diag) foreach (var d in diag) Console.WriteLine("   PC      | " + d);
}
return failures;
