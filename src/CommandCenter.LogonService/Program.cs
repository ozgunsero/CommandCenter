using CommandCenter.Agent.Host;
using CommandCenter.Agent.Host.Logon;

// CommandCenter.LogonService — açılış ekranında telefondan giriş (LocalSystem hizmeti "CommandCenterLogon").
// Yalnızca kimsenin oturum açmadığı anlarda, kullanıcı CommandCenter'da "Açılışta da telefondan giriş"i açtıysa çalışır:
// eşleşmiş ve "Kilit açma" izinli telefondan gelen kilit açma isteğini kilit ekranı bileşenine iletir. Başka iş yapmaz.
// Kayıtlar ve günlük: %ProgramData%\CommandCenter\logon\

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(o => o.ServiceName = "CommandCenterLogon");
builder.Services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);
builder.Services.AddHostedService<LogonWorker>();
builder.Build().Run();

internal sealed class LogonWorker(ILogger<LogonWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var audit = new AuditLog(Path.Combine(LogonRegistry.Dir, "logs"));
        await using var host = new LogonHost(audit, m => { log.LogInformation("{Message}", m); audit.Write("logon.host", null, m); });
        await host.RunAsync(ct);
    }
}
