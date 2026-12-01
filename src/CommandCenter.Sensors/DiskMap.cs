using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CommandCenter.Sensors;

/// <summary>LibreHardwareMonitor'ın gördüğü bir fiziksel disk: model adı, tanımlayıcı (/nvme/1 gibi) ve sıcaklık.</summary>
public sealed record StorageReading(string? Name, string? Identifier, double? Temp);

/// <summary>
/// Sürücü harfini (C:) fiziksel diske bağlar ve o diskin sıcaklığını bulur.
/// Harf → disk numarası ve disk modeli Windows'tan yönetici yetkisi gerektirmeden okunur (IOCTL);
/// sensör tarafındaki disk, önce model adıyla, aynı modelden birden çok varsa disk numarasıyla seçilir.
/// </summary>
public sealed class DiskMap
{
    public sealed record PhysicalInfo(int? DiskNumber, string? Model);

    private readonly Dictionary<string, PhysicalInfo> _cache = new(StringComparer.OrdinalIgnoreCase);

    public double? TempFor(string driveId, IReadOnlyList<StorageReading> storage)
    {
        if (storage.Count == 0) return null;
        if (!_cache.TryGetValue(driveId, out var info))
        {
            info = Query(driveId);
            _cache[driveId] = info;
        }
        return Match(info, storage)?.Temp;
    }

    /// <summary>Saf eşleme (test edilebilir). Emin olunamıyorsa <c>null</c> döner; yanlış diskin sıcaklığı gösterilmez.</summary>
    public static StorageReading? Match(PhysicalInfo info, IReadOnlyList<StorageReading> storage)
    {
        if (storage.Count == 1) return storage[0];
        var model = Norm(info.Model);
        if (model.Length > 0)
        {
            var byName = storage.Where(s => NameMatches(Norm(s.Name), model)).ToList();
            if (byName.Count == 1) return byName[0];
            if (byName.Count > 1 && info.DiskNumber is { } n)
                return byName.SingleOrDefault(s => TrailingNumber(s.Identifier) == n);
            return null;
        }
        // Model okunamadıysa tanımlayıcıdaki disk numarasına güvenilir.
        return info.DiskNumber is { } num ? storage.SingleOrDefault(s => TrailingNumber(s.Identifier) == num) : null;
    }

    private static bool NameMatches(string sensorName, string model) =>
        sensorName.Length > 0 && (sensorName == model || sensorName.Contains(model) || model.Contains(sensorName));

    private static string Norm(string? s) =>
        s is null ? "" : new string(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static int? TrailingNumber(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var last = id.TrimEnd('/').Split('/').LastOrDefault();
        return int.TryParse(last, out var n) ? n : null;
    }

    // ---- Windows sorguları ----

    public static PhysicalInfo Query(string driveId)
    {
        int? number = null;
        string? model = null;
        try
        {
            using (var vol = Open($@"\\.\{driveId.TrimEnd('\\')}"))
            {
                if (!vol.IsInvalid)
                {
                    var buf = new byte[12];
                    if (DeviceIoControl(vol, IoctlStorageGetDeviceNumber, null, 0, buf, buf.Length, out _, 0))
                        number = (int)BitConverter.ToUInt32(buf, 4);
                }
            }
            if (number is { } n)
            {
                using var disk = Open($@"\\.\PhysicalDrive{n}");
                if (!disk.IsInvalid)
                {
                    var query = new byte[12]; // PropertyId = StorageDeviceProperty (0), QueryType = PropertyStandardQuery (0)
                    var outBuf = new byte[1024];
                    if (DeviceIoControl(disk, IoctlStorageQueryProperty, query, query.Length, outBuf, outBuf.Length, out var got, 0) && got >= 28)
                    {
                        var vendor = ReadString(outBuf, BitConverter.ToInt32(outBuf, 12), got);
                        var product = ReadString(outBuf, BitConverter.ToInt32(outBuf, 16), got);
                        // NVMe'de satıcı alanı çoğu zaman "NVMe" ya da boştur; ürün adı modeldir.
                        model = string.IsNullOrWhiteSpace(vendor) || vendor.Equals("NVMe", StringComparison.OrdinalIgnoreCase)
                            ? product : $"{vendor} {product}".Trim();
                        if (string.IsNullOrWhiteSpace(model)) model = null;
                    }
                }
            }
        }
        catch (Exception) { /* bilgi yoksa sıcaklık gösterilmez */ }
        return new PhysicalInfo(number, model);
    }

    private static string ReadString(byte[] buf, int offset, int length)
    {
        if (offset <= 0 || offset >= length) return "";
        var end = Array.IndexOf(buf, (byte)0, offset);
        if (end < 0 || end > length) end = length;
        return Encoding.ASCII.GetString(buf, offset, end - offset).Trim();
    }

    private const uint IoctlStorageGetDeviceNumber = 0x2D1080;
    private const uint IoctlStorageQueryProperty = 0x2D1400;

    private static SafeFileHandle Open(string path) =>
        CreateFile(path, 0, 3 /* FILE_SHARE_READ | FILE_SHARE_WRITE */, 0, 3 /* OPEN_EXISTING */, 0, 0);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? inBuf, int inSize, byte[] outBuf, int outSize, out int returned, nint overlapped);
}
