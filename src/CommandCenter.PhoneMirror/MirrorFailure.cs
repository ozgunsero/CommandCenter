namespace CommandCenter.PhoneMirror;

public enum MirrorState { Idle, Preparing, Connecting, Live, Failed }

public enum MirrorFailure
{
    AdbMissing, ServerFile, PhoneNotFound, Unauthorized, Offline, ServerFailed, Timeout, ConnectionLost, NoDecoder, Video,
    // Telefon uygulamasının kendi bağlantısından gösterirken
    AppDenied, AppStopped, AppHidden, AppSilent, AppDisconnected,
}

public sealed class MirrorException(MirrorFailure failure, string? detail = null, Exception? inner = null)
    : Exception(detail ?? failure.ToString(), inner)
{
    public MirrorFailure Failure { get; } = failure;
    /// <summary>adb'nin ya da sunucunun kendi iletisi; kullanıcı metninin altında aynen gösterilir.</summary>
    public string? Detail { get; } = detail;
}

/// <summary>Her hatanın kullanıcıya söylenen hâli: ne oldu ve ne yapmalı.</summary>
public static class MirrorText
{
    public static (string Title, string Body) Describe(MirrorFailure f) => f switch
    {
        MirrorFailure.AdbMissing => ("adb bulunamadı", "Telefon ekranını göstermek için Android Platform Tools (adb) gerekir."),
        MirrorFailure.ServerFile => ("Yansıtma dosyası bozuk ya da eksik", "Telefona hiçbir şey gönderilmedi. CommandCenter'ı yeniden kurun."),
        MirrorFailure.PhoneNotFound => ("Telefon bulunamadı", "Kabloyu ve telefondaki USB hata ayıklama ayarını denetleyip yeniden deneyin."),
        MirrorFailure.Unauthorized => ("Telefon izin vermedi", "Telefonun kilidini açın ve \"USB hata ayıklamasına izin verilsin mi?\" sorusunu onaylayın."),
        MirrorFailure.Offline => ("Telefon yanıt vermiyor", "Kabloyu çıkarıp yeniden takın; olmazsa telefonda USB hata ayıklamayı kapatıp açın."),
        MirrorFailure.ServerFailed => ("Telefon ekranı alınamadı", "Telefon görüntüyü başlatamadı. Yeniden deneyin."),
        MirrorFailure.Timeout => ("Telefon zamanında yanıt vermedi", "Telefonun kilidini açıp yeniden deneyin."),
        MirrorFailure.ConnectionLost => ("Bağlantı koptu", "Kablo çıkmış, Wi-Fi kesilmiş ya da telefonda USB hata ayıklama kapanmış olabilir."),
        MirrorFailure.NoDecoder => ("Görüntü çözücü bulunamadı", "Windows'un N sürümünde Ayarlar → Sistem → İsteğe bağlı özellikler'den Medya Özellik Paketi'ni kurun."),
        MirrorFailure.AppDenied => ("Telefonda izin verilmedi", "Yeniden deneyin ve telefonda çıkan soruda ekran paylaşımına izin verin."),
        MirrorFailure.AppStopped => ("Paylaşım telefonda durduruldu", "Telefonda \"Durdur\"a dokunuldu ya da ekran kilitlendi. Android 15 ve üstü, ekran kilitlenince paylaşımı bitirir."),
        MirrorFailure.AppHidden => ("Telefon soruyu gösteremedi", "Uygulama telefonda arka planda ve bildirim izni kapalı. Telefonda CommandCenter'ı açıp yeniden deneyin."),
        MirrorFailure.AppSilent => ("Telefon yanıt vermedi", "Telefonda CommandCenter'ı açıp yeniden deneyin."),
        MirrorFailure.AppDisconnected => ("Telefonun bağlantısı koptu", "Telefonda CommandCenter'ı açın. Bağlanınca yeniden deneyebilirsiniz; telefon yine izin ister."),
        _ => ("Görüntü gösterilemedi", "Ekran kartı sürücüsü yeniden başlamış ya da video göstermeyi desteklemiyor olabilir. Yeniden deneyin."),
    };

    /// <summary>Telefon uygulamasının (ya da bağlantının) bildirdiği bitiş nedeninden (04-protokol.md §8.1).</summary>
    public static MirrorFailure FromApp(string? reason) => reason switch
    {
        "denied" => MirrorFailure.AppDenied,
        "stopped" => MirrorFailure.AppStopped,
        "hidden" => MirrorFailure.AppHidden,
        "no_answer" => MirrorFailure.AppSilent,
        "disconnected" => MirrorFailure.AppDisconnected,
        _ => MirrorFailure.ServerFailed,
    };

    /// <summary>adb'nin hata çıktısından nedeni bulur.</summary>
    public static MirrorFailure FromAdb(string output)
    {
        bool Has(string s) => output.Contains(s, StringComparison.OrdinalIgnoreCase);
        return Has("unauthorized") || Has("still authorizing") ? MirrorFailure.Unauthorized
            : Has("device offline") ? MirrorFailure.Offline
            : Has("not found") || Has("no devices") ? MirrorFailure.PhoneNotFound
            : Has("closed") || Has("connection reset") ? MirrorFailure.ConnectionLost
            : MirrorFailure.ServerFailed;
    }
}
