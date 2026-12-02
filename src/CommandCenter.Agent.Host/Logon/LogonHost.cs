using System.Runtime.InteropServices;
using CommandCenter.Agent.Host.Desktop;

namespace CommandCenter.Agent.Host.Logon;

/// <summary>
/// Oturum açma hizmetinin (CommandCenterLogon, LocalSystem) ana döngüsü. Konsol oturumunda kimse oturum açmamışken ve geçerli
/// bir kayıt varken <see cref="LogonServer"/>'ı ve kilit ekranı borusunu açar; biri oturum açınca ikisini de kapatır
/// (o andan sonra kullanıcının CommandCenter uygulaması aynı işi kendi oturumunda yapar).
/// </summary>
public sealed class LogonHost(AuditLog audit, Action<string>? log = null) : IAsyncDisposable
{
    private LogonServer? _server;
    private RemoteUnlock? _unlock;
    private string? _servingKey;

    public bool Serving => _server is not null;

    public async Task RunAsync(CancellationToken ct)
    {
        log?.Invoke("oturum açma hizmeti başladı");
        while (!ct.IsCancellationRequested)
        {
            try { await TickAsync(); }
            catch (Exception e) { log?.Invoke("hata: " + e.Message); await StopAsync("hata"); }
            try { await Task.Delay(TimeSpan.FromSeconds(2), ct); } catch (OperationCanceledException) { break; }
        }
        await StopAsync("hizmet durdu");
    }

    private async Task TickAsync()
    {
        var session = WTSGetActiveConsoleSessionId();
        var userPresent = session == 0xFFFFFFFF || SessionHasUser((int)session);
        if (userPresent) { await StopAsync("kullanıcı oturum açtı"); _servingKey = null; return; }

        // Aynı durum (oturum + kayıt klasörü) için yalnızca bir kez dene: hizmet veriyorsa sürdür, başaramadıysa bekle.
        var write = Directory.Exists(LogonRegistry.Dir) ? Directory.GetLastWriteTimeUtc(LogonRegistry.Dir) : DateTime.MinValue;
        var key = $"{session}|{write:O}";
        if (key == _servingKey) return;
        await StopAsync(_server is null ? null : "kayıt ya da oturum değişti");
        _servingKey = key;

        var loaded = LogonRegistry.LoadNewest(w => log?.Invoke(w));
        if (loaded is null) return;   // açılışta giriş kimse için açılmamış: boşta bekle

        _unlock = new RemoteUnlock(() => true, (int)session, assumeLocked: () => true);
        _unlock.Diagnostic += (text, ok) => audit.Write("logon.provider", null, text, ok);
        _unlock.Start();
        var server = new LogonServer(loaded, _unlock, audit);
        try
        {
            await server.StartAsync(LogonRegistry.PortFor(loaded.Registration.Port));
            _server = server;
            log?.Invoke($"açılış ekranında telefondan giriş hazır: oturum {session}, port {server.Port}, {loaded.Registration.Devices.Count} cihaz");
        }
        catch (Exception e)
        {
            await server.DisposeAsync();
            await _unlock.DisposeAsync();
            _unlock = null;
            audit.Write("logon.server", null, "başlatılamadı: " + e.Message, ok: false);
            throw;
        }
    }

    private async Task StopAsync(string? why)
    {
        if (_server is null && _unlock is null) return;
        if (_server is not null) { await _server.DisposeAsync(); _server = null; }
        if (_unlock is not null) { await _unlock.DisposeAsync(); _unlock = null; }
        if (why is not null) log?.Invoke("durdu: " + why);
    }

    /// <summary>Oturumda bir kullanıcı oturum açmış mı (WTSUserName boş değilse).</summary>
    private static bool SessionHasUser(int session)
    {
        if (!WTSQuerySessionInformationW(nint.Zero, session, 5 /* WTSUserName */, out var buf, out _)) return false;
        try { return !string.IsNullOrEmpty(Marshal.PtrToStringUni(buf)); }
        finally { WTSFreeMemory(buf); }
    }

    public async ValueTask DisposeAsync() => await StopAsync(null);

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSQuerySessionInformationW(nint server, int sessionId, int infoClass, out nint buffer, out int bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(nint memory);
}
