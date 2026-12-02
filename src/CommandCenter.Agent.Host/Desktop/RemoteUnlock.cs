using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using CommandCenter.Core.Protocol;
using Microsoft.Win32;

namespace CommandCenter.Agent.Host.Desktop;

/// <summary>
/// Telefondan kilit açma (PC tarafı). Oturumun kilitlenmesini izler ve kilit ekranı bileşenine
/// (src/CommandCenter.CredentialProvider, LogonUI.exe içinde SYSTEM olarak çalışır) bir boru üzerinden şifreyi iletir.
/// <list type="bullet">
/// <item>Boru yalnızca SYSTEM'e açıktır (ACL); kullanıcı oturumundaki başka bir program bağlanıp şifreyi okuyamaz.</item>
/// <item>FirstPipeInstance: aynı adla önceden açılmış (taklit) bir boru varsa sunucu başlamaz.</item>
/// <item>Bileşen de karşı tarafın kendi klasöründeki CommandCenter.exe olduğunu doğrular.</item>
/// <item>Şifre PC'de saklanmaz; yalnızca istek süresince bellekte durur.</item>
/// </list>
/// </summary>
public sealed class RemoteUnlock : IAsyncDisposable
{
    public const string ProviderClsid = "{6219737A-4D2B-40E5-95F2-41DC987CD648}";
    private const uint FrameHello = 1, FrameUnlock = 2, FrameResult = 3, FrameTarget = 4;

    private readonly Func<bool> _enabled;
    private readonly Func<bool>? _assumeLocked;
    private readonly int _session;
    private readonly Lock _gate = new();
    private CancellationTokenSource? _serverCts;
    private Task? _serverTask;
    private NamedPipeServerStream? _client;
    private TaskCompletionSource<(int Status, int Sub)>? _result;
    private TaskCompletionSource _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Timer? _poll;
    private bool? _locked;

    /// <param name="enabled">Ayar açık mı.</param>
    /// <param name="session">Hizmet verilen Windows oturumu; verilmezse bu işlemin oturumu (kullanıcı uygulaması).</param>
    /// <param name="assumeLocked">Oturum açma hizmeti için: açılış ekranında oturumda kullanıcı yoktur, her zaman "kilitli" sayılır.</param>
    public RemoteUnlock(Func<bool> enabled, int? session = null, Func<bool>? assumeLocked = null)
    {
        _enabled = enabled;
        _assumeLocked = assumeLocked;
        _session = session ?? (ProcessIdToSessionId((uint)Environment.ProcessId, out var s) ? (int)s : 0);
    }

    /// <summary>Hizmet verilen Windows oturumu (boru adı buna göre).</summary>
    public int Session => _session;

    /// <summary>Kilit durumu değişti (true = kilitli).</summary>
    public event Action<bool>? LockChanged;

    /// <summary>Kilit ekranı bileşeniyle ilgili tanılama olayları (denetim günlüğüne yazılır; şifre içermez).</summary>
    public event Action<string, bool>? Diagnostic;

    /// <summary>Kilit ekranı bileşeninin en son bağlandığı an (hiç bağlanmadıysa null).</summary>
    public DateTimeOffset? ProviderSeenAt { get; private set; }

    private void Diag(string text, bool ok = true) { try { Diagnostic?.Invoke(text, ok); } catch (Exception) { } }

#if DEBUG
    /// <summary>Yalnızca geliştirme: test boru adı (CC_TEST_UNLOCK_PIPE). Ayarlıysa boru mevcut kullanıcıya da açılır.</summary>
    private static string? TestPipe => Environment.GetEnvironmentVariable("CC_TEST_UNLOCK_PIPE");
#endif

    public bool Locked => _locked == true;
    public bool Enabled => _enabled();
    public bool ProviderConnected { get { lock (_gate) return _client is { IsConnected: true }; } }
    public string? ServerError { get; private set; }

    /// <summary>Kilit ekranı bileşeni bu PC'de kayıtlı mı (MSI kurar).</summary>
    public static bool ProviderInstalled
    {
        get
        {
#if DEBUG
            // Yalnızca geliştirme derlemesi: telefon arayüzünü bileşen kurmadan denemek için (DevAgent).
            if (Environment.GetEnvironmentVariable("CC_DEV_ASSUME_UNLOCK_PROVIDER") == "1") return true;
#endif
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{ProviderClsid}");
                return k is not null;
            }
            catch (Exception) { return false; }
        }
    }

    /// <summary>Telefonun kilit açabilmesi için her şey hazır mı.</summary>
    public bool Available => Enabled && ProviderInstalled;

    public void Start()
    {
        _poll ??= new Timer(_ => PollLock(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        Apply();
    }

    /// <summary>Ayar değişince boru sunucusunu açar/kapatır.</summary>
    public void Apply()
    {
        lock (_gate)
        {
            if (_enabled() && _serverTask is null)
            {
                _serverCts = new CancellationTokenSource();
                _serverTask = Task.Run(() => ServeAsync(_serverCts.Token));
            }
            else if (!_enabled() && _serverCts is not null)
            {
                _serverCts.Cancel();
                _serverCts = null;
                _serverTask = null;
                _client?.Dispose();
                _client = null;
                ServerError = null;
            }
        }
    }

    // ── Kilit durumu ──────────────────────────────────────────────────
    private void PollLock()
    {
        var now = _assumeLocked?.Invoke() == true ? true : IsSessionLocked(_session);
#if DEBUG
        if (Environment.GetEnvironmentVariable("CC_DEV_ASSUME_LOCKED") == "1") now = true;
#endif
        if (now is null || now == _locked) return;
        _locked = now;
        try { LockChanged?.Invoke(now.Value); } catch (Exception) { }
    }

    /// <summary>WTSINFOEX_LEVEL1.SessionFlags: 0 = kilitli, 1 = açık (Windows 7 dışındaki sürümlerde).</summary>
    private static bool? IsSessionLocked(int session)
    {
        if (!WTSQuerySessionInformationW(nint.Zero, session, 25 /* WTSSessionInfoEx */, out var buf, out var bytes)) return null;
        try
        {
            if (bytes < 24 || Marshal.ReadInt32(buf) != 1) return null;
            // WTSINFOEXW { DWORD Level; union (8 bayt hizalı) { ULONG SessionId; WTS_CONNECTSTATE_CLASS State; LONG SessionFlags; ... } }
            var flags = Marshal.ReadInt32(buf, 16);
            return flags switch { 0 => true, 1 => false, _ => null };
        }
        finally { WTSFreeMemory(buf); }
    }

    // ── Kilit açma ────────────────────────────────────────────────────
    /// <param name="targetSid">Giriş yapılacak kullanıcı. Açılış ekranında kilit ekranı bileşeni oturum kullanıcısını
    /// bilemez; birden çok hesap varsa doğru kutucuğu bununla seçer. Verilmezse bu işlemin kullanıcısı.</param>
    public async Task UnlockAsync(string password, CancellationToken ct, string? targetSid = null)
    {
        if (!Enabled) throw new ProtocolException(ErrorCodes.Unsupported, "PC'de telefondan kilit açma kapalı (Ayarlar → Güvenlik)");
        if (!ProviderInstalled) throw new ProtocolException(ErrorCodes.Unsupported, "kilit ekranı bileşeni kurulu değil; CommandCenter'ı yeniden kurun");
        if (string.IsNullOrEmpty(password) || password.Length > 256) throw new ProtocolException(ErrorCodes.BadRequest, "geçersiz şifre");
        PollLock();
        if (!Locked) throw new ProtocolException(ErrorCodes.NotLocked, "PC zaten kilitli değil");

        // Kilit ekranı bileşeni LogonUI açılınca bağlanır; birkaç saniye bekle.
        Task connected;
        lock (_gate) connected = _connected.Task;
        if (await Task.WhenAny(connected, Task.Delay(TimeSpan.FromSeconds(8), ct)) != connected)
        {
            Diag(ProviderSeenAt is { } seen ? $"bileşen bağlı değil (son bağlantı {seen.ToLocalTime():HH:mm:ss})" : "bileşen hiç bağlanmadı", false);
            throw new ProtocolException(ErrorCodes.Unavailable, ProviderSeenAt is null
                ? "kilit ekranı bileşeni PC uygulamasına bağlanmadı. Ayrıntı: C:\\ProgramData\\CommandCenter\\credprov.log"
                : "kilit ekranı yanıt vermiyor; PC'de bir tuşa basıp yeniden deneyin");
        }

        NamedPipeServerStream pipe;
        TaskCompletionSource<(int, int)> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            pipe = _client ?? throw new ProtocolException(ErrorCodes.Unavailable, "kilit ekranı bağlantısı koptu");
            _result = result;
        }

        var target = Encoding.Unicode.GetBytes(targetSid ?? WindowsIdentity.GetCurrent().User?.Value ?? "");
        var payload = Encoding.Unicode.GetBytes(password);
        var frame = new byte[8 + payload.Length];
        try
        {
            // Önce hedef kullanıcı (SID), sonra şifre. Eski bileşen tanımadığı çerçeveyi yok sayar.
            if (target.Length is > 0 and <= 512)
            {
                var head = new byte[8 + target.Length];
                BinaryPrimitives.WriteUInt32LittleEndian(head, FrameTarget);
                BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), (uint)target.Length);
                target.CopyTo(head, 8);
                await pipe.WriteAsync(head, ct);
            }
            BinaryPrimitives.WriteUInt32LittleEndian(frame, FrameUnlock);
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4), (uint)payload.Length);
            payload.CopyTo(frame, 8);
            await pipe.WriteAsync(frame, ct);
            await pipe.FlushAsync(ct);
            Diag("istek kilit ekranına iletildi");
        }
        catch (IOException) { throw new ProtocolException(ErrorCodes.Unavailable, "kilit ekranı bağlantısı koptu"); }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
            CryptographicOperations.ZeroMemory(frame);
        }

        var done = await Task.WhenAny(result.Task, Task.Delay(TimeSpan.FromSeconds(25), ct));
        if (done != result.Task)
        {
            // Bileşen kilit perdesi kalkmadan oturum açamıyor olabilir.
            PollLock();
            if (!Locked) return;
            throw new ProtocolException(ErrorCodes.Unavailable, "kilit ekranı isteği işlemedi; PC'de bir tuşa basıp yeniden deneyin");
        }
        var (status, sub) = result.Task.Result;
        Diag($"kilit ekranı sonucu 0x{status:X8}/0x{sub:X8}", status == 0);
        if (status == 0) return;
        throw (uint)status switch
        {
            0xC000006D or 0xC000006A => new ProtocolException(ErrorCodes.WrongPassword, "Windows şifre kabul etmedi"),
            0xC0000234 => new ProtocolException(ErrorCodes.RateLimited, "Windows hesabı çok fazla hatalı deneme nedeniyle kilitlendi"),
            0xC0000072 => new ProtocolException(ErrorCodes.Unsupported, "Windows hesabı devre dışı"),
            _ => new ProtocolException(ErrorCodes.Internal, $"oturum açılamadı (0x{status:X8})"),
        };
    }

    // ── Boru sunucusu ─────────────────────────────────────────────────
    private string PipeName =>
#if DEBUG
        TestPipe ??
#endif
        $"CommandCenter.Unlock.{_session}";

    private async Task ServeAsync(CancellationToken ct)
    {
        var security = new PipeSecurity();
        // Yalnızca SYSTEM (LogonUI). Kullanıcının kendisi bile bağlanamaz.
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
#if DEBUG
        if (TestPipe is not null)
            security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
#endif
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 4096, 4096, security);
                ServerError = null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (ServerError is null) Diag("kanal açılamadı: " + e.Message, false);
                ServerError = "kilit açma kanalı açılamadı: " + e.Message;
                try { await Task.Delay(TimeSpan.FromSeconds(10), ct); } catch (OperationCanceledException) { return; }
                continue;
            }

            try
            {
                await pipe.WaitForConnectionAsync(ct);
                var head = new byte[8];
                using (var helloTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    helloTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                    await pipe.ReadExactlyAsync(head, helloTimeout.Token);
                }
                if (BinaryPrimitives.ReadUInt32LittleEndian(head) != FrameHello || BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4)) != 0)
                {
                    Diag("bileşen geçersiz merhaba gönderdi", false);
                    continue;
                }

                lock (_gate) { _client = pipe; _connected.TrySetResult(); }
                ProviderSeenAt = DateTimeOffset.Now;
                Diag("bileşen bağlandı");
                while (!ct.IsCancellationRequested)
                {
                    await pipe.ReadExactlyAsync(head, ct);
                    var type = BinaryPrimitives.ReadUInt32LittleEndian(head);
                    var len = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
                    if (len > 64) break;
                    var body = new byte[len];
                    await pipe.ReadExactlyAsync(body, ct);
                    if (type == FrameResult && len >= 8)
                    {
                        var st = BinaryPrimitives.ReadInt32LittleEndian(body);
                        var sub = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
                        TaskCompletionSource<(int, int)>? r;
                        lock (_gate) { r = _result; _result = null; }
                        r?.TrySetResult((st, sub));
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            finally
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_client, pipe)) _client = null;
                    if (_connected.Task.IsCompleted) _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
                }
                await pipe.DisposeAsync();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _poll?.Dispose();
        Task? t;
        lock (_gate)
        {
            _serverCts?.Cancel();
            t = _serverTask;
            _serverTask = null;
            _client?.Dispose();
        }
        if (t is not null) { try { await t; } catch (Exception) { } }
    }

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSQuerySessionInformationW(nint server, int sessionId, int infoClass, out nint buffer, out int bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(nint memory);

    [DllImport("kernel32.dll")]
    private static extern bool ProcessIdToSessionId(uint pid, out uint session);
}
