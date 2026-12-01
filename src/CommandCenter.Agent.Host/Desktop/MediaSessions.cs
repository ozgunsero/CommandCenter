using System.Diagnostics;
using System.Runtime.InteropServices;
using CommandCenter.Core.Protocol;
using NAudio.CoreAudioApi;
using Windows.Media.Control;

namespace CommandCenter.Agent.Host.Desktop;

/// <summary>
/// Telefondaki medya kartı: Windows'un "şu an çalan" oturumu (GSMTC), o oynatıcının kendi ses düzeyi (Windows ses karıştırıcısındaki
/// uygulama sesi) ve PC'nin ses çıkış aygıtları. Sistem sesi (<see cref="WindowsDesktop.GetAudio"/>) bundan ayrıdır.
/// </summary>
public static class MediaSessions
{
    private static Task<GlobalSystemMediaTransportControlsSessionManager>? _manager;

    private static async Task<GlobalSystemMediaTransportControlsSession?> CurrentAsync()
    {
        try
        {
            _manager ??= GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask();
            return (await _manager).GetCurrentSession();
        }
        catch (Exception) { _manager = null; return null; }
    }

    // ── Durum ─────────────────────────────────────────────────────────
    public static async Task<MediaStatus> StatusAsync(AudioState system)
    {
        NowPlaying? now = null;
        PlayerVolume? player = null;
        var session = await CurrentAsync();
        if (session is not null)
        {
            string? title = null, artist = null;
            try
            {
                var p = await session.TryGetMediaPropertiesAsync();
                title = Blank(p.Title);
                artist = Blank(p.Artist) ?? Blank(p.AlbumArtist);
            }
            catch (Exception) { }
            var status = "stopped";
            try
            {
                status = session.GetPlaybackInfo().PlaybackStatus switch
                {
                    GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => "playing",
                    GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => "paused",
                    _ => "stopped",
                };
            }
            catch (Exception) { }
            var aumid = session.SourceAppUserModelId ?? "";
            var sessions = PlayerSessions(aumid, status == "playing");
            var app = AppName(aumid, sessions.Select(s => s.Pid).FirstOrDefault());
            now = new NowPlaying(title, artist, app, status);
            if (sessions.Count > 0)
            {
                var first = sessions[0];
                player = new PlayerVolume((int)Math.Round(first.Volume * 100), first.Muted, app);
            }
            foreach (var s in sessions) s.Dispose();
        }
        return new MediaStatus(now, player, system, Devices());
    }

    /// <summary>Şu an çalan oynatıcının uygulama sesini değiştirir (aynı uygulamanın tüm ses oturumları).</summary>
    public static async Task SetPlayerAsync(int? volume, bool? muted)
    {
        var session = await CurrentAsync() ?? throw new ProtocolException(ErrorCodes.NotFound, "şu an çalan bir oynatıcı yok");
        var sessions = PlayerSessions(session.SourceAppUserModelId ?? "", true);
        if (sessions.Count == 0) throw new ProtocolException(ErrorCodes.NotFound, "bu oynatıcının sesi ayrı yönetilemiyor");
        foreach (var s in sessions)
        {
            if (volume is { } v) s.Control.SimpleAudioVolume.Volume = Math.Clamp(v, 0, 100) / 100f;
            if (muted is { } m) s.Control.SimpleAudioVolume.Mute = m;
            s.Dispose();
        }
    }

    /// <summary>Oynat/duraklat, sonraki, önceki: önce o anki oturuma doğrudan, olmazsa medya tuşuyla.</summary>
    public static async Task<bool> TryKeyAsync(string key)
    {
        var s = await CurrentAsync();
        if (s is null) return false;
        try
        {
            return key switch
            {
                "play_pause" => await s.TryTogglePlayPauseAsync(),
                "next" => await s.TrySkipNextAsync(),
                "prev" => await s.TrySkipPreviousAsync(),
                "stop" => await s.TryStopAsync(),
                _ => false,
            };
        }
        catch (Exception) { return false; }
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ── Oynatıcının ses oturumları ────────────────────────────────────
    private sealed record Session(AudioSessionControl Control, int Pid, float Volume, bool Muted) : IDisposable
    {
        public void Dispose() => Control.Dispose();
    }

    /// <summary>
    /// GSMTC uygulama kimliğini (AUMID) Windows ses oturumlarına eşler. Masaüstü uygulamalarında kimlik genellikle
    /// "Spotify.exe", "Chrome", "MSEdge" gibidir; paketli uygulamalarda "Paket_yayıncı!Uygulama".
    /// Eşleşme yoksa ve yalnızca tek bir uygulama ses çalıyorsa o kullanılır (Firefox gibi karma kimlikler için).
    /// </summary>
    private static List<Session> PlayerSessions(string aumid, bool playing)
    {
        var all = new List<Session>();
        var names = new Dictionary<int, string?>();
        using (var en = new MMDeviceEnumerator())
        {
            foreach (var dev in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (dev)
            {
                try
                {
                    var mgr = dev.AudioSessionManager;
                    mgr.RefreshSessions();
                    var list = mgr.Sessions;
                    for (var i = 0; i < list.Count; i++)
                    {
                        var c = list[i];
                        if (c.IsSystemSoundsSession) { c.Dispose(); continue; }
                        var pid = (int)c.GetProcessID;
                        all.Add(new Session(c, pid, c.SimpleAudioVolume.Volume, c.SimpleAudioVolume.Mute));
                    }
                }
                catch (COMException) { }
            }
        }

        var match = all.Where(s => Matches(aumid, s, names)).ToList();
        if (match.Count == 0 && playing)
        {
            var active = all.Where(s => s.Control.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive).ToList();
            if (active.Select(s => ProcessName(s.Pid, names)).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1) match = active;
        }
        foreach (var s in all.Except(match)) s.Dispose();
        return match;
    }

    internal static bool Matches(string aumid, string? processName, string? instanceId, string? packageFamily = null)
    {
        if (aumid.Length == 0) return false;
        var bang = aumid.IndexOf('!');
        if (bang > 0)
        {
            var family = aumid[..bang];
            if (packageFamily is not null && packageFamily.Equals(family, StringComparison.OrdinalIgnoreCase)) return true;
            if (instanceId is not null)
            {
                if (instanceId.Contains(family, StringComparison.OrdinalIgnoreCase)) return true;
                // Oturum kimliğinde paketin tam adı geçer: Ad_Sürüm_Mimari__Yayıncı
                var us = family.LastIndexOf('_');
                if (us > 0 && instanceId.Contains(family[..us] + "_", StringComparison.OrdinalIgnoreCase)
                           && instanceId.Contains("__" + family[(us + 1)..], StringComparison.OrdinalIgnoreCase)) return true;
            }
            var appId = aumid[(bang + 1)..];
            return processName is not null && processName.Equals(appId, StringComparison.OrdinalIgnoreCase);
        }
        if (processName is null) return false;
        var name = aumid.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? aumid[..^4] : aumid;
        name = Path.GetFileName(name);
        return processName.Equals(name, StringComparison.OrdinalIgnoreCase)
               || (name.Length >= 4 && processName.Contains(name, StringComparison.OrdinalIgnoreCase))
               || (processName.Length >= 4 && name.Contains(processName, StringComparison.OrdinalIgnoreCase));
    }

    private static bool Matches(string aumid, Session s, Dictionary<int, string?> names)
    {
        string? instance = null;
        try { instance = s.Control.GetSessionInstanceIdentifier; } catch (COMException) { }
        return Matches(aumid, ProcessName(s.Pid, names), instance, aumid.Contains('!') ? PackageFamily(s.Pid) : null);
    }

    /// <summary>Paketli (Store) uygulama işleminin paket aile adı; örn. Medya Oynatıcı → Microsoft.ZuneMusic_8wekyb3d8bbwe.</summary>
    private static string? PackageFamily(int pid)
    {
        if (pid == 0) return null;
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == 0) return null;
        try
        {
            var len = 0u;
            if (GetPackageFamilyName(h, ref len, null) != 122 /* ERROR_INSUFFICIENT_BUFFER */ || len == 0) return null;
            var buf = new char[len];
            return GetPackageFamilyName(h, ref len, buf) == 0 ? new string(buf, 0, (int)len - 1) : null;
        }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetPackageFamilyName(nint process, ref uint length, char[]? name);

    private static string? ProcessName(int pid, Dictionary<int, string?> cache)
    {
        if (pid == 0) return null;
        if (!cache.TryGetValue(pid, out var n)) cache[pid] = n = WindowsDesktop.ProcessName(pid);
        return n;
    }

    /// <summary>Kullanıcıya gösterilecek oynatıcı adı ("Spotify", "Google Chrome", "Medya Oynatıcı").</summary>
    private static string? AppName(string aumid, int pid)
    {
        if (aumid.Contains('!'))
        {
            try
            {
                var info = Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(aumid);
                if (Blank(info.DisplayInfo.DisplayName) is { } dn) return dn;
            }
            catch (Exception) { }
        }
        if (pid != 0)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                var fvi = p.MainModule?.FileVersionInfo;
                if (Blank(fvi?.FileDescription) is { } d) return d;
                if (Blank(fvi?.ProductName) is { } pn) return pn;
            }
            catch (Exception) { }
        }
        if (aumid.Length == 0) return null;
        var name = aumid.Contains('!') ? aumid[(aumid.IndexOf('!') + 1)..] : aumid;
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    // ── Ses çıkış aygıtları ───────────────────────────────────────────
    public static IReadOnlyList<AudioDevice> Devices()
    {
        using var en = new MMDeviceEnumerator();
        string? def = null;
        try { using var d = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); def = d.ID; } catch (COMException) { }
        var list = new List<AudioDevice>();
        foreach (var dev in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (dev) list.Add(new AudioDevice(dev.ID, dev.FriendlyName, dev.ID == def));
        }
        return list.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Varsayılan çıkış aygıtını değiştirir (Windows ses ayarlarındaki "Çıkış aygıtı" ile aynı).</summary>
    public static void SetDefaultDevice(string id)
    {
        if (!Devices().Any(d => d.Id == id)) throw new ProtocolException(ErrorCodes.NotFound, "ses aygıtı bulunamadı");
        var policy = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            foreach (var role in new[] { 0, 1, 2 }) // eConsole, eMultimedia, eCommunications
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, role));
        }
        finally { Marshal.ReleaseComObject(policy); }
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient;

    /// <summary>Belgelenmemiş ama Windows 7'den beri kararlı IPolicyConfig arayüzü (Windows ses ayarlarının kullandığı).</summary>
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, nint format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int def, nint format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, nint endpointFormat, nint mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int def, nint defaultPeriod, nint minPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, nint period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, nint mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, nint mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int store, nint key, nint value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int store, nint key, nint value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
    }
}
