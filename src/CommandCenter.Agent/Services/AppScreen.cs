using CommandCenter.Agent.Host;
using CommandCenter.Agent.Host.Server;
using CommandCenter.PhoneMirror;

namespace CommandCenter.Agent.Services;

/// <summary>
/// Bağlı telefonun ekranı, CommandCenter uygulamasının kendi bağlantısından: ikinci bir eşleştirme, kablo ya da geliştirici ayarı gerekmez.
/// Yalnızca görüntüdür; izni her seferinde telefon sorar.
/// </summary>
internal static class AppScreen
{
    private const string Prefix = "app:";

    /// <summary>Yansıtma pencerelerinin anahtarı; adb seri numaralarıyla karışmaz.</summary>
    public static string Key(string deviceId) => Prefix + deviceId;
    /// <returns>Anahtar bir uygulama bağlantısınınsa cihaz kimliği, adb telefonununsa null.</returns>
    public static string? DeviceOf(string key) => key.StartsWith(Prefix, StringComparison.Ordinal) ? key[Prefix.Length..] : null;

    /// <summary>Cihazın en yeni bağlantısı (kopan eskisi kısa süre listede kalabilir).</summary>
    public static ConnectedSession? SessionOf(string deviceId) => App.Runtime.ConnectedSessions.LastOrDefault(s => s.DeviceId == deviceId);

    public static string LinkText(string? transport) => transport switch { "usb" => "USB", "vpn" => "VPN", _ => "Wi-Fi" };

    private static MirrorOptions Options(string? transport) => transport switch
    {
        "usb" => MirrorOptions.For(PhoneLink.Usb),
        "vpn" => new(1024, 2_000_000),   // uzaktan bağlantı çoğunlukla mobil veridir
        _ => MirrorOptions.For(PhoneLink.Wifi),
    };

    /// <summary>İptal edilene kadar sürer; her başka bitiş <see cref="MirrorException"/>'dır. Çağrılar arka plan iş parçacığından gelir.</summary>
    /// <param name="asking">Telefon kullanıcısına soruyor; true ise soru telefonun bildirimlerinde.</param>
    public static async Task RunAsync(string deviceId, IMirrorSink sink, Action<bool> asking, Action live, CancellationToken stop)
    {
        var o = Options(SessionOf(deviceId)?.Transport);
        using var stream = App.Runtime.OpenPhoneScreen(deviceId, o.MaxSize, o.MaxFps, o.BitRate) ?? throw new MirrorException(MirrorFailure.AppDisconnected);
        var size = (0, 0);
        await foreach (var item in stream.ReadAsync(stop))
        {
            if (item is PhoneScreenAsking a) asking(a.InNotification);
            if (item is not PhoneScreenFrame f) continue;
            if (size == default) live();
            if (size != (f.Width, f.Height)) sink.Session(f.Width, f.Height);
            size = (f.Width, f.Height);
            sink.Packet(f.H264.Span, f.PtsMicroseconds);
            _ = stream.AckAsync(f.Seq);
        }
        throw new MirrorException(MirrorText.FromApp(stream.EndReason), stream.EndMessage);
    }
}
