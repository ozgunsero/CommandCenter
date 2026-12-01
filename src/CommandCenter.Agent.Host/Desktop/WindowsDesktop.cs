using System.Diagnostics;
using CommandCenter.Core.Config;
using CommandCenter.Core.Macros;
using CommandCenter.Core.Protocol;
using NAudio.CoreAudioApi;

namespace CommandCenter.Agent.Host.Desktop;

/// <summary>Windows masaüstü eylemleri: uygulama, pencere, klavye, medya, ses, güç.</summary>
public sealed class WindowsDesktop : IDesktopActions
{
    // ── Uygulama ──────────────────────────────────────────────────────
    public Task<int?> LaunchAsync(AppEntry app, string? argsProfile, CancellationToken ct)
    {
        string? args = app.DefaultArgs;
        if (argsProfile is not null)
        {
            if (!app.ArgsProfiles.TryGetValue(argsProfile, out args))
                throw new ProtocolException(ErrorCodes.NotFound, "argüman profili bulunamadı");
        }

        var psi = app.Kind switch
        {
            "uwp" or "shell" => new ProcessStartInfo("explorer.exe", $@"shell:AppsFolder\{app.Target}") { UseShellExecute = true },
            "url" => new ProcessStartInfo(app.Target) { UseShellExecute = true },
            _ => new ProcessStartInfo(app.Target, args ?? "")
            {
                UseShellExecute = true,
                WorkingDirectory = app.WorkingDir ?? SafeDir(app.Target),
            },
        };
        using var p = Process.Start(psi);
        int? pid = null;
        try { pid = p?.Id; } catch (InvalidOperationException) { }
        return Task.FromResult(app.Kind is "uwp" or "shell" or "url" ? null : pid);
    }

    public async Task FocusAppAsync(AppEntry app, CancellationToken ct)
    {
        var exe = AppCatalog.ExecutableOf(app);
        var name = exe is null ? null : Path.GetFileNameWithoutExtension(exe);
        var win = name is null ? null : ListWindows().FirstOrDefault(w => ProcessName(w.Pid)?.Equals(name, StringComparison.OrdinalIgnoreCase) == true);
        if (win is null) { await LaunchAsync(app, null, ct); return; }
        FocusWindow(win.Hwnd);
    }

    private static string SafeDir(string path)
    {
        try { return Path.GetDirectoryName(path) ?? ""; } catch (ArgumentException) { return ""; }
    }

    // ── Pencereler ────────────────────────────────────────────────────
    public IReadOnlyList<WindowInfo> ListWindows()
    {
        var list = new List<WindowInfo>();
        Native.EnumWindows((h, _) =>
        {
            if (Native.IsAppWindow(h))
            {
                Native.GetWindowThreadProcessId(h, out var pid);
                if (pid != Environment.ProcessId)
                    list.Add(new WindowInfo(h, Native.WindowTitle(h), null, (int)pid, Native.IsIconic(h)));
            }
            return true;
        }, 0);
        return list;
    }

    public void FocusWindow(long hwnd)
    {
        var h = Checked(hwnd);
        if (!Native.ForceForeground(h)) throw new ProtocolException(ErrorCodes.Internal, "pencere öne getirilemedi");
    }

    public void WindowAction(long hwnd, string action)
    {
        var h = Checked(hwnd);
        switch (action)
        {
            case "minimize": Native.ShowWindow(h, Native.SW_MINIMIZE); break;
            case "maximize": Native.ShowWindow(h, Native.SW_MAXIMIZE); break;
            case "restore": Native.ShowWindow(h, Native.SW_RESTORE); break;
            case "close": Native.PostMessage(h, Native.WM_CLOSE, 0, 0); break;
            default: throw new ProtocolException(ErrorCodes.BadRequest, "geçersiz pencere eylemi");
        }
    }

    private static nint Checked(long hwnd)
    {
        var h = (nint)hwnd;
        if (!Native.IsWindow(h) || !Native.IsAppWindow(h)) throw new ProtocolException(ErrorCodes.NotFound, "pencere bulunamadı");
        return h;
    }

    public static string? ProcessName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; }
        catch (Exception) { return null; }
    }

    // ── Klavye / medya ────────────────────────────────────────────────
    public async Task MediaKeyAsync(string key, CancellationToken ct)
    {
        if (MacroRunner.MediaKeys.Contains(key) && await MediaSessions.TryKeyAsync(key)) return;
        ushort vk = key switch
        {
            "play_pause" => 0xB3,
            "next" => 0xB0,
            "prev" => 0xB1,
            "stop" => 0xB2,
            _ => throw new ProtocolException(ErrorCodes.BadRequest, "geçersiz medya tuşu"),
        };
        Native.Send(Native.Key(vk, false, true), Native.Key(vk, true, true));
    }

    public Task TypeTextAsync(string text, CancellationToken ct)
    {
        var inputs = new List<Native.Input>(text.Length * 2);
        foreach (var c in text.Replace("\r\n", "\n"))
        {
            if (c == '\n') { inputs.Add(Native.Key(0x0D, false)); inputs.Add(Native.Key(0x0D, true)); continue; }
            inputs.Add(Native.Unicode(c, false));
            inputs.Add(Native.Unicode(c, true));
        }
        Native.Send([.. inputs]);
        return Task.CompletedTask;
    }

    public Task SendKeysAsync(string chord, CancellationToken ct)
    {
        foreach (var combo in chord.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var keys = combo.Split('+').Select(KeyCodes.Parse).ToList();
            var down = keys.Select(k => Native.Key(k.Vk, false, k.Extended));
            var up = keys.AsEnumerable().Reverse().Select(k => Native.Key(k.Vk, true, k.Extended));
            Native.Send([.. down, .. up]);
        }
        return Task.CompletedTask;
    }

    // ── Ses ───────────────────────────────────────────────────────────
    public AudioState GetAudio()
    {
        using var en = new MMDeviceEnumerator();
        using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var v = dev.AudioEndpointVolume;
        return new AudioState((int)Math.Round(v.MasterVolumeLevelScalar * 100), v.Mute, dev.FriendlyName);
    }

    public Task SetAudioAsync(int? volume, bool? muted, CancellationToken ct)
    {
        using var en = new MMDeviceEnumerator();
        using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var v = dev.AudioEndpointVolume;
        if (volume is { } vol) v.MasterVolumeLevelScalar = Math.Clamp(vol, 0, 100) / 100f;
        if (muted is { } m) v.Mute = m;
        return Task.CompletedTask;
    }

    // ── Diğer ─────────────────────────────────────────────────────────
    public Task OpenUrlAsync(string url, CancellationToken ct)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        return Task.CompletedTask;
    }

    public Task OpenFolderAsync(string path, CancellationToken ct)
    {
        if (!Directory.Exists(path)) throw new InvalidOperationException("klasör bulunamadı");
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose();
        return Task.CompletedTask;
    }

    public Task RunCommandAsync(string exe, string? args, CancellationToken ct)
    {
        Process.Start(new ProcessStartInfo(exe, args ?? "") { UseShellExecute = true })?.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>Güç eylemleri. Yeniden başlat/kapat için Windows'un iptal edilebilir geri sayımı kullanılır (shutdown /a).</summary>
    public void Power(string action, int? delayS)
    {
        var delay = Math.Clamp(delayS ?? 10, 0, 3600);
        switch (action)
        {
            case "lock":
                if (!Native.LockWorkStation()) throw new ProtocolException(ErrorCodes.Internal, "kilitlenemedi");
                break;
            case "sleep":
                _ = Task.Run(async () => { await Task.Delay(1500); Native.SetSuspendState(false, false, false); });
                break;
            case "restart":
                Shutdown($"/r /t {Math.Max(delay, 10)} /c \"CommandCenter: yeniden başlatma istendi. İptal: shutdown /a\"");
                break;
            case "shutdown":
                Shutdown($"/s /t {Math.Max(delay, 10)} /c \"CommandCenter: kapatma istendi. İptal: shutdown /a\"");
                break;
            case "signout":
                Shutdown("/l");
                break;
            default:
                throw new ProtocolException(ErrorCodes.BadRequest, "geçersiz güç eylemi");
        }
    }

    public static void AbortShutdown() => Shutdown("/a");

    private static void Shutdown(string args)
    {
        using var p = Process.Start(new ProcessStartInfo("shutdown.exe", args) { UseShellExecute = false, CreateNoWindow = true });
    }
}

internal static class KeyCodes
{
    public readonly record struct Key(ushort Vk, bool Extended);

    private static readonly Dictionary<string, Key> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = new(0x11, false), ["control"] = new(0x11, false), ["shift"] = new(0x10, false), ["alt"] = new(0x12, false),
        ["win"] = new(0x5B, true), ["enter"] = new(0x0D, false), ["esc"] = new(0x1B, false), ["escape"] = new(0x1B, false),
        ["tab"] = new(0x09, false), ["space"] = new(0x20, false), ["backspace"] = new(0x08, false), ["delete"] = new(0x2E, true),
        ["del"] = new(0x2E, true), ["insert"] = new(0x2D, true), ["home"] = new(0x24, true), ["end"] = new(0x23, true),
        ["pageup"] = new(0x21, true), ["pagedown"] = new(0x22, true), ["up"] = new(0x26, true), ["down"] = new(0x28, true),
        ["left"] = new(0x25, true), ["right"] = new(0x27, true), ["printscreen"] = new(0x2C, true),
        ["volup"] = new(0xAF, true), ["voldown"] = new(0xAE, true), ["mute"] = new(0xAD, true),
    };

    public static Key Parse(string token)
    {
        token = token.Trim();
        if (Named.TryGetValue(token, out var k)) return k;
        if (token.Length == 1)
        {
            var c = char.ToUpperInvariant(token[0]);
            if (char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c)) return new(c, false);
        }
        if (token.Length is 2 or 3 && (token[0] is 'f' or 'F') && int.TryParse(token[1..], out var f) && f is >= 1 and <= 24)
            return new((ushort)(0x6F + f), false);
        throw new InvalidOperationException($"bilinmeyen tuş: {token}");
    }
}
