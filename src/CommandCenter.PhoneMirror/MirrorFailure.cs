namespace CommandCenter.PhoneMirror;

public enum MirrorState { Idle, Preparing, Connecting, Live, Failed }

public enum MirrorFailure
{
    AdbMissing, ServerFile, PhoneNotFound, Unauthorized, Offline, ServerFailed, Timeout, ConnectionLost, NoDecoder, Video,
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
        _ => ("Görüntü gösterilemedi", "Ekran kartı sürücüsü yeniden başlamış ya da video göstermeyi desteklemiyor olabilir. Yeniden deneyin."),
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
