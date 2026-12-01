using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Sensors;

/// <summary>Yönetici yetkisi gerektirmeyen ölçümler: RAM, disk doluluk/hız, ağ hızı, CPU yükü yedeği.</summary>
public sealed class SystemMetrics : IDisposable
{
    private readonly Dictionary<string, (PerformanceCounter Read, PerformanceCounter Write)> _disk = [];
    private PerformanceCounter? _cpuTotal;
    private Dictionary<string, (long Rx, long Tx)> _lastNet = [];
    private long _lastNetTicks;

    public SystemMetrics()
    {
        try { _cpuTotal = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total"); _cpuTotal.NextValue(); }
        catch (Exception) { _cpuTotal = null; }
    }

    public double? CpuLoadFallback()
    {
        try { return _cpuTotal is null ? null : Math.Round(Math.Min(100, _cpuTotal.NextValue()), 1); }
        catch (Exception) { return null; }
    }

    public static RamMetrics Ram()
    {
        var s = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref s)) return new RamMetrics();
        const double mb = 1024 * 1024;
        return new RamMetrics
        {
            TotalMb = Math.Round(s.ullTotalPhys / mb),
            UsedMb = Math.Round((s.ullTotalPhys - s.ullAvailPhys) / mb),
        };
    }

    public List<DiskMetrics> Disks(IReadOnlyList<double?> physicalTemps)
    {
        var list = new List<DiskMetrics>();
        // Tek fiziksel disk varsa sıcaklığı tüm bölümlere yansıtılır; çoklu diskte eşleme yapılamadığından null.
        double? sharedTemp = physicalTemps.Count == 1 ? physicalTemps[0] : null;
        foreach (var d in DriveInfo.GetDrives())
        {
            if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
            var id = d.Name.TrimEnd('\\');
            double? r = null, w = null;
            try
            {
                if (!_disk.TryGetValue(id, out var c))
                {
                    c = (new PerformanceCounter("LogicalDisk", "Disk Read Bytes/sec", id),
                         new PerformanceCounter("LogicalDisk", "Disk Write Bytes/sec", id));
                    c.Read.NextValue(); c.Write.NextValue();
                    _disk[id] = c;
                }
                r = Math.Round(c.Read.NextValue());
                w = Math.Round(c.Write.NextValue());
            }
            catch (Exception) { }

            list.Add(new DiskMetrics
            {
                Id = id,
                UsedPct = d.TotalSize > 0 ? Math.Round((d.TotalSize - d.TotalFreeSpace) * 100.0 / d.TotalSize, 1) : null,
                ReadBps = r,
                WriteBps = w,
                Temp = sharedTemp,
            });
        }
        return list;
    }

    public List<NetMetrics> Network()
    {
        var now = Stopwatch.GetTimestamp();
        var seconds = _lastNetTicks == 0 ? 0 : (now - _lastNetTicks) / (double)Stopwatch.Frequency;
        var current = new Dictionary<string, (long Rx, long Tx)>();
        var list = new List<NetMetrics>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!NetworkFilter.IsPhysical(nic)) continue;
            var st = nic.GetIPStatistics();
            current[nic.Name] = (st.BytesReceived, st.BytesSent);
            double? rx = null, tx = null;
            if (seconds > 0 && _lastNet.TryGetValue(nic.Name, out var prev))
            {
                rx = Math.Max(0, Math.Round((st.BytesReceived - prev.Rx) / seconds));
                tx = Math.Max(0, Math.Round((st.BytesSent - prev.Tx) / seconds));
            }
            list.Add(new NetMetrics { Id = nic.Name, RxBps = rx, TxBps = tx });
        }
        _lastNet = current;
        _lastNetTicks = now;
        return list;
    }

    public void Dispose()
    {
        _cpuTotal?.Dispose();
        foreach (var (r, w) in _disk.Values) { r.Dispose(); w.Dispose(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}

public static class NetworkFilter
{
    private static readonly string[] VirtualHints =
        ["Virtual", "Hyper-V", "vEthernet", "VMware", "VirtualBox", "WSL", "Loopback", "Bluetooth", "WAN Miniport", "Npcap", "TAP-", "Wintun", "WireGuard", "Tailscale", "ZeroTier", "Teredo", "Pseudo"];

    /// <summary>Gerçek Ethernet/Wi-Fi bağdaştırıcısı mı (sanal/tünel değil)?</summary>
    public static bool IsPhysical(NetworkInterface nic) =>
        nic.OperationalStatus == OperationalStatus.Up &&
        nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx &&
        !VirtualHints.Any(h => nic.Description.Contains(h, StringComparison.OrdinalIgnoreCase) || nic.Name.Contains(h, StringComparison.OrdinalIgnoreCase));

    public static bool IsVpn(NetworkInterface nic) =>
        nic.OperationalStatus == OperationalStatus.Up &&
        new[] { "Tailscale", "WireGuard", "ZeroTier", "Wintun", "TAP-" }.Any(h => nic.Description.Contains(h, StringComparison.OrdinalIgnoreCase) || nic.Name.Contains(h, StringComparison.OrdinalIgnoreCase));
}
