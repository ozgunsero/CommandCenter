using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Agent.Host.Desktop;

/// <summary>
/// Çalışan işlemler: ada göre toplanmış işlemci ve bellek kullanımı. Yalnızca telefon sorduğu sürece örneklenir.
/// PhoneBox'ın ProcessMonitor'ünden uyarlanmıştır (MIT, © 2026 Ersin KOÇ; THIRD-PARTY-NOTICES.md).
/// </summary>
public sealed class ProcessService
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(1.5), Forget = TimeSpan.FromSeconds(15);

    /// <summary>Windows'un çalışması için gerekenler; sonlanırsa oturum bozulur ya da PC kapanır.</summary>
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost", "dwm", "fontdrvhost",
        "sihost", "ctfmon", "explorer", "taskhostw", "audiodg", "spoolsv", "Memory Compression", "Secure System", "conhost", "dllhost", "WUDFHost",
        "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "TextInputHost", "LockApp", "LogonUI", "SecurityHealthService", "MsMpEng",
        "NisSrv", "smartscreen", "RuntimeBroker", "ApplicationFrameHost", "SystemSettingsBroker", "adb",
    };

    private sealed record Sample(long At, Dictionary<int, TimeSpan> Cpu, IReadOnlyList<ProcessItem> Items);

    private readonly int _session = Process.GetCurrentProcess().SessionId;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, string> _titles = new(StringComparer.OrdinalIgnoreCase);
    private Sample? _last;

    /// <summary>CommandCenter'ın kendi işlemleri de korunur: telefon bağlantısını kendi eliyle kesmesin.</summary>
    internal static bool IsProtected(string name) => Protected.Contains(name) || name.StartsWith("CommandCenter", StringComparison.OrdinalIgnoreCase);

    public async Task<ProcessList> ListAsync(ProcessListReq r, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var age = _last is { } l ? Stopwatch.GetElapsedTime(l.At) : TimeSpan.MaxValue;
            if (age > Forget)
            {
                // İşlemci payı iki örneğin farkıdır; uzun aradan sonra eski örnek ortalamayı yanıltır.
                _last = Take(null);
                await Task.Delay(600, ct);
                age = TimeSpan.MaxValue;
            }
            if (age > Fresh) _last = Take(_last);
            var items = _last!.Items;
            var sorted = r.Sort == "mem" ? items.OrderByDescending(p => p.MemMb) : items.OrderByDescending(p => p.Cpu).ThenByDescending(p => p.MemMb);
            return new ProcessList([.. sorted.Take(Math.Clamp(r.Max, 1, 400))], items.Sum(p => p.Count));
        }
        finally { _gate.Release(); }
    }

    private Sample Take(Sample? before)
    {
        var now = Stopwatch.GetTimestamp();
        var seconds = before is null ? 0 : Stopwatch.GetElapsedTime(before.At, now).TotalSeconds;
        var cpu = new Dictionary<int, TimeSpan>();
        var groups = new Dictionary<string, (int Count, double Cpu, long Mem, bool CanEnd)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == 0) continue;
                    var name = p.ProcessName;
                    double load = 0;
                    try
                    {
                        var t = cpu[p.Id] = p.TotalProcessorTime;
                        if (seconds > 0 && before!.Cpu.TryGetValue(p.Id, out var was))
                            load = Math.Clamp((t - was).TotalSeconds / seconds / Environment.ProcessorCount * 100, 0, 100);
                    }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException) { /* korumalı işlem süresini vermez */ }
                    if (!_titles.ContainsKey(name)) _titles[name] = TitleOf(p.Id) ?? name;
                    var g = groups.GetValueOrDefault(name, (0, 0, 0, true));
                    groups[name] = (g.Count + 1, g.Cpu + load, g.Mem + p.WorkingSet64, g.CanEnd && !IsProtected(name) && p.SessionId == _session);
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { /* bu arada kapandı */ }
            }
        }
        return new Sample(now, cpu, [.. groups.Select(g => new ProcessItem(g.Key, _titles.GetValueOrDefault(g.Key, g.Key), g.Value.Count,
            Math.Round(g.Value.Cpu, 1), Math.Round(g.Value.Mem / 1048576.0), g.Value.CanEnd))]);
    }

    private static string? TitleOf(int pid)
    {
        if (Native.ImagePath(pid) is not { } path) return null;
        try
        {
            var d = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            return string.IsNullOrEmpty(d) ? null : d.Length > 60 ? d[..60] : d;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Bu oturumda o adla çalışan bütün işlemleri sonlandırır (kaydedilmemiş iş kaybolur; telefon önce onay ister).</summary>
    public ProcessEnded End(string name)
    {
        if (IsProtected(name)) throw new ProtocolException(ErrorCodes.BadRequest, $"{name} Windows'un ya da CommandCenter'ın çalışması için gerekli; sonlandırılamaz");
        int ended = 0, failed = 0;
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                try
                {
                    if (p.SessionId != _session) continue;
                    p.Kill();
                    if (p.WaitForExit(1500)) ended++; else failed++;
                }
                catch (InvalidOperationException) { ended++; /* biz bakarken kapandı */ }
                catch (Win32Exception) { failed++; }
            }
        }
        if (ended + failed == 0) throw new ProtocolException(ErrorCodes.NotFound, $"{name} artık çalışmıyor");
        if (ended == 0) throw new ProtocolException(ErrorCodes.Unavailable, $"{name} sonlandırılamadı; yönetici olarak çalışıyor olabilir");
        return new ProcessEnded(ended, failed);
    }
}
