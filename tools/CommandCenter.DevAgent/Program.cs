// Geliştirme/test sunucusu: arayüzsüz AgentRuntime. Eşleştirme penceresini sürekli açık tutar, URI'yi dosyaya yazar
// ve gelen eşleştirmeleri varsayılan kapsamlarla OTOMATİK onaylar. Yalnızca test içindir; gerçek kullanımda çalıştırmayın.
// Kullanım: dotnet run --project tools/CommandCenter.DevAgent -- --port 47830 --uri-file <yol> [--data <klasör>]
using System.Text.Json;
using CommandCenter.Agent.Host;
using CommandCenter.Core.Config;
using CommandCenter.Core.Protocol;

string Arg(string name, string def) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : def; }
var port = int.Parse(Arg("--port", "47830"));
var uriFile = Path.GetFullPath(Arg("--uri-file", "devagent-uri.txt"));
var allScopes = args.Contains("--all-scopes");
var remoteUnlock = args.Contains("--remote-unlock");   // telefondan kilit açma ayarı açık (bileşen yoksa CC_DEV_ASSUME_UNLOCK_PROVIDER=1)
var data = Path.GetFullPath(Arg("--data", Path.Combine(Path.GetTempPath(), "cc-devagent")));
Directory.CreateDirectory(data);
// Gerçek uygulamanın "telefondan giriş" kaydına (%ProgramData%) dokunma: ayar burada kapalı olduğu için silinirdi.
CommandCenter.Agent.Host.Logon.LogonRegistry.Dir = Path.Combine(data, "logon");

var cfg = new AgentConfig
{
    PcName = "DEV-AGENT", Port = port, RemoteUnlock = remoteUnlock, MdnsEnabled = false, UsbEnabled = false, IncludeStartMenu = false,
    Apps =
    [
        new AppEntry { Id = "notepad", Name = "Not Defteri", Kind = "exe", Target = @"C:\Windows\System32\notepad.exe" },
        new AppEntry { Id = "calc", Name = "Hesap Makinesi", Kind = "exe", Target = @"C:\Windows\System32\calc.exe" },
        new AppEntry { Id = "mspaint", Name = "Paint", Kind = "exe", Target = @"C:\Windows\System32\mspaint.exe" },
        new AppEntry { Id = "cmd", Name = "Komut İstemi", Kind = "exe", Target = @"C:\Windows\System32\cmd.exe" },
        new AppEntry { Id = "explorer", Name = "Dosya Gezgini", Kind = "exe", Target = @"C:\Windows\explorer.exe" },
    ],
    // Yalnızca bekleyen makrolar: PC'de hiçbir şey yapmadan ilerleme ve renkler denenir.
    Macros =
    [
        new MacroDef { Id = "wait", Name = "Bekle", ColorRole = "active", Steps = [new MacroStep { Type = "wait", Ms = 300 }] },
        new MacroDef { Id = "slow", Name = "Uzun bekleme", ColorRole = "ok", Steps = [.. Enumerable.Range(0, 6).Select(_ => new MacroStep { Type = "wait", Ms = 1500 })] },
        new MacroDef { Id = "long", Name = "Adı epeyce uzun olan bir çalışma makrosu", ColorRole = "purple", Steps = [new MacroStep { Type = "wait", Ms = 500 }] },
        new MacroDef { Id = "plain", Name = "Renksiz", Steps = [new MacroStep { Type = "wait", Ms = 500 }] },
    ],
};
foreach (var k in cfg.Transfers.Folders.Keys.ToList()) cfg.Transfers.Folders[k] = Path.Combine(data, "received", "{category}");
File.WriteAllText(Path.Combine(data, "config.json"), JsonSerializer.Serialize(cfg, ProtocolJson.Pretty));

await using var rt = new AgentRuntime(new AgentPaths(data));
rt.Pairing.ApprovalRequested += p =>
{
    Console.WriteLine($"[pair] {p.Request.DeviceName} kod {p.VerifyCode} → otomatik onay");
    // --all-scopes: pano ve ekran dahil; güç izni test sırasında PC kilitlenmesin diye hiçbir zaman verilmez.
    rt.Pairing.Approve(p.Id, allScopes ? Scopes.All.Where(s => s != Scopes.PowerControl).ToList() : Scopes.Defaults);
};
rt.Audit.Written += e => Console.WriteLine($"[audit] {e.Action} {e.Detail}");
await rt.StartAsync();
if (!rt.IsRunning) { Console.Error.WriteLine(rt.StartError); return 1; }

void Open()
{
    var t = rt.Pairing.Open(rt.Config.PcId, rt.Config.PcName, ["127.0.0.1"], port, rt.CertFingerprint);
    File.WriteAllText(uriFile, t.Uri);
}
Open();
rt.Pairing.TicketChanged += t => { if (t is null) _ = Task.Delay(500).ContinueWith(_ => Open()); };
_ = Task.Run(async () => { while (true) { await Task.Delay(100_000); Open(); } }); // süresi dolmadan yenile
Console.WriteLine($"DevAgent hazır: port {port}, URI → {uriFile}");
await Task.Delay(Timeout.Infinite);
return 0;
