using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Agent.Host.Network;

public sealed record LocalAddress(IPAddress Address, string InterfaceName, string Kind);

public static class LocalAddresses
{
    /// <summary>QR için aday IPv4 adresleri: önce kablolu/Wi-Fi LAN, sonra tethering, sonra VPN (CGNAT).</summary>
    public static IReadOnlyList<LocalAddress> Candidates()
    {
        var list = new List<LocalAddress>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            var physical = CommandCenter.Sensors.NetworkFilter.IsPhysical(nic);
            var vpn = CommandCenter.Sensors.NetworkFilter.IsVpn(nic);
            var tether = nic.OperationalStatus == OperationalStatus.Up && (nic.Description.Contains("NDIS", StringComparison.OrdinalIgnoreCase) || nic.Description.Contains("Remote NDIS", StringComparison.OrdinalIgnoreCase));
            // Hyper-V/WSL gibi sanal bağdaştırıcılar telefondan erişilemez; QR'a konmaz.
            if (!physical && !vpn && !tether) continue;
            var props = nic.GetIPProperties();
            foreach (var ua in props.UnicastAddresses)
            {
                var ip = ua.Address;
                if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip)) continue;
                var b = ip.GetAddressBytes();
                if (b[0] == 169 && b[1] == 254) continue;
                var kind = (b[0] == 100 && (b[1] & 0xC0) == 64) ? "vpn"
                         : nic.Description.Contains("NDIS", StringComparison.OrdinalIgnoreCase) || nic.Description.Contains("RNDIS", StringComparison.OrdinalIgnoreCase) ? "tether"
                         : nic.NetworkInterfaceType == NetworkInterfaceType.Ppp || nic.Description.Contains("WireGuard", StringComparison.OrdinalIgnoreCase) || nic.Description.Contains("Tailscale", StringComparison.OrdinalIgnoreCase) ? "vpn"
                         : "lan";
                var hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                list.Add(new LocalAddress(ip, nic.Name, kind) );
                if (kind == "lan" && !hasGateway) list[^1] = list[^1] with { Kind = "lan-nogw" };
            }
        }
        int Rank(string k) => k switch { "lan" => 0, "lan-nogw" => 1, "tether" => 2, _ => 3 };
        return list.OrderBy(a => Rank(a.Kind)).Select(a => a.Kind == "lan-nogw" ? a with { Kind = "lan" } : a).ToList();
    }
}

/// <summary>Windows yerleşik DNS-SD API'si ile <c>_ccbridge._tcp</c> yayını (02-baglanti-eslestirme.md §2).</summary>
public sealed class MdnsAdvertiser : IDisposable
{
    private nint _instance;
    private DNS_SERVICE_CANCEL _cancel;
    private readonly RegisterCallback _callback = (_, _, _) => { };
    private bool _registered;

    public string? LastError { get; private set; }

    public bool Start(string pcName, string pcId, string fpShort, int port)
    {
        Stop();
        try
        {
            var host = Dns.GetHostName() + ".local";
            var instanceName = $"{Sanitize(pcName)}.{ProtocolInfo.ServiceType}.local";
            var keys = new[] { "v", "id", "fp" };
            var values = new[] { ProtocolInfo.Version.ToString(), pcId, fpShort };
            _instance = DnsServiceConstructInstance(instanceName, host, 0, 0, (ushort)port, 0, 0, (uint)keys.Length, keys, values);
            if (_instance == 0) { LastError = "DnsServiceConstructInstance başarısız"; return false; }

            var req = new DNS_SERVICE_REGISTER_REQUEST
            {
                Version = 1, // DNS_QUERY_REQUEST_VERSION1
                InterfaceIndex = 0,
                pServiceInstance = _instance,
                pRegisterCompletionCallback = Marshal.GetFunctionPointerForDelegate(_callback),
                pQueryContext = 0,
                hCredentials = 0,
                unicastEnabled = false,
            };
            var status = DnsServiceRegister(ref req, out _cancel);
            _registered = status == 9506; // DNS_REQUEST_PENDING
            LastError = _registered ? null : $"DnsServiceRegister durum {status}";
            return _registered;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            LastError = "Bu Windows sürümü DNS-SD API'sini desteklemiyor";
            return false;
        }
    }

    public void Stop()
    {
        if (_registered)
        {
            var req = new DNS_SERVICE_REGISTER_REQUEST
            {
                Version = 1,
                pServiceInstance = _instance,
                pRegisterCompletionCallback = Marshal.GetFunctionPointerForDelegate(_callback),
            };
            DnsServiceDeRegister(ref req, 0);
            _registered = false;
        }
        if (_instance != 0) { DnsServiceFreeInstance(_instance); _instance = 0; }
    }

    private static string Sanitize(string s) => new(s.Where(c => char.IsLetterOrDigit(c) || c == '-').Take(48).ToArray());

    public void Dispose() => Stop();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void RegisterCallback(uint status, nint context, nint instance);

    [StructLayout(LayoutKind.Sequential)]
    private struct DNS_SERVICE_CANCEL { public nint reserved; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DNS_SERVICE_REGISTER_REQUEST
    {
        public uint Version;
        public uint InterfaceIndex;
        public nint pServiceInstance;
        public nint pRegisterCompletionCallback;
        public nint pQueryContext;
        public nint hCredentials;
        [MarshalAs(UnmanagedType.Bool)] public bool unicastEnabled;
    }

    [DllImport("dnsapi.dll", CharSet = CharSet.Unicode)]
    private static extern nint DnsServiceConstructInstance(string serviceName, string hostName, nint ip4, nint ip6, ushort port,
        ushort priority, ushort weight, uint propertiesCount, string[] keys, string[] values);

    [DllImport("dnsapi.dll")] private static extern void DnsServiceFreeInstance(nint instance);
    [DllImport("dnsapi.dll")] private static extern uint DnsServiceRegister(ref DNS_SERVICE_REGISTER_REQUEST request, out DNS_SERVICE_CANCEL cancel);
    [DllImport("dnsapi.dll")] private static extern uint DnsServiceDeRegister(ref DNS_SERVICE_REGISTER_REQUEST request, nint cancel);
}
