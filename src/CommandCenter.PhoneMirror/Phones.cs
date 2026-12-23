namespace CommandCenter.PhoneMirror;

public enum PhoneLink { Usb, Wifi, Emulator }
public enum PhoneReadiness { Ready, Unauthorized, Connecting, Offline, NotAndroid }

/// <param name="Name">Telefonun kendi adı (yoksa modeli).</param>
public sealed record PhoneDetails(string Name, string Model, string AndroidVersion);

/// <summary>adb'nin verdiği seri no ve durum metnini anlamlandırır.</summary>
public static class Phones
{
    /// <summary>Wi-Fi: "192.168.1.5:41235", "[fe80::1]:5555" ya da "adb-SERI-xyz._adb-tls-connect._tcp".</summary>
    public static PhoneLink Link(string serial) =>
        serial.StartsWith("emulator-", StringComparison.Ordinal) ? PhoneLink.Emulator
        : serial.Contains("._adb-tls-", StringComparison.Ordinal) || serial.Contains(':') ? PhoneLink.Wifi
        : PhoneLink.Usb;

    public static PhoneReadiness Readiness(string adbState) => adbState switch
    {
        "device" => PhoneReadiness.Ready,
        "unauthorized" => PhoneReadiness.Unauthorized,
        "authorizing" or "connecting" => PhoneReadiness.Connecting,
        "recovery" or "sideload" or "rescue" or "bootloader" or "host" => PhoneReadiness.NotAndroid,
        _ => PhoneReadiness.Offline,
    };

    internal const string DetailsCommand =
        "getprop ro.product.manufacturer; getprop ro.product.model; getprop ro.build.version.release; settings get global device_name";

    /// <summary><see cref="DetailsCommand"/> çıktısı: dört satır, eksik olan boş ya da "null" gelir.</summary>
    public static PhoneDetails ParseDetails(string output, string serial)
    {
        var lines = output.Replace("\r", "").Split('\n').Select(l => l.Trim()).Select(l => l == "null" ? "" : l).ToArray();
        string At(int i) => i < lines.Length ? lines[i] : "";
        var (maker, model) = (At(0), At(1));
        if (maker.Length > 0) maker = char.ToUpperInvariant(maker[0]) + maker[1..];
        var full = model.Length == 0 ? serial : model.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? model : $"{maker} {model}";
        return new PhoneDetails(At(3).Length > 0 ? At(3) : full, full, At(2));
    }

    public static async Task<PhoneDetails?> DetailsAsync(IMirrorAdb adb, string serial, CancellationToken ct = default)
    {
        var (code, output) = await adb.RunAsync(serial, ["shell", DetailsCommand], ct);
        return code == 0 ? ParseDetails(output, serial) : null;
    }
}
