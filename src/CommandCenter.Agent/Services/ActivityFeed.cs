using CommandCenter.Agent.Host;

namespace CommandCenter.Agent.Services;

/// <summary>Denetim günlüğünün arayüzde gösterilen son 100 kaydı.</summary>
public static class ActivityFeed
{
    private static readonly LinkedList<AuditEntry> _items = new();
    private static readonly Lock _gate = new();
    private static readonly HashSet<string> Hidden = ["server.started"];

    public static event Action? Changed;

    public static IReadOnlyList<AuditEntry> Items { get { lock (_gate) return _items.ToList(); } }

    public static void Attach(AgentRuntime rt) => rt.Audit.Written += e =>
    {
        if (Hidden.Contains(e.Action)) return;
        lock (_gate)
        {
            _items.AddFirst(e);
            while (_items.Count > 100) _items.RemoveLast();
        }
        Changed?.Invoke();
    };

    public static string Describe(AuditEntry e) => e.Action switch
    {
        "pair.approved" => "Yeni cihaz eşleşti",
        "pair.failed" => "Eşleştirme reddedildi",
        "pair.closed" => "Eşleştirme penceresi kapalıyken deneme",
        "auth.ok" => "Cihaz bağlandı",
        "auth.failed" => "Kimlik doğrulama başarısız",
        "apps.launch" => "Uygulama başlatıldı",
        "macros.run" => "Makro çalıştırıldı",
        "macros.done" => e.Ok ? "Makro tamamlandı" : "Makro hata verdi",
        "transfer.create" => "Dosya alımı başladı",
        "transfer.saved" => "Dosya kaydedildi",
        "alert.raised" => "Eşik aşıldı",
        "alerts.set" => "Eşik kuralı güncellendi",
        "alerts.delete" => "Eşik kuralı silindi",
        "device.revoked" => "Cihaz erişimi kaldırıldı",
        "identity.reset" => "PC kimliği sıfırlandı",
        "server.start_failed" => "Sunucu başlatılamadı",
        "windows.close" => "Pencere kapatıldı",
        "clipboard.get" => "PC panosu okundu",
        "clipboard.set" => "PC panosuna metin yazıldı",
        "input.text" => "Uzaktan metin yazıldı",
        "screen.capture" => "Ekran görüntüsü alındı",
        "screen.stream" => "Ekran önizleme başladı",
        "mirror.start" => "Telefon ekranı gösterimi başladı",
        "mirror.stop" => "Telefon ekranı gösterimi durdu",
        "mirror.failed" => "Telefon ekranı gösterilemedi",
        "update.apk" => "Telefon güncellemeyi indirdi",
        "zelora.game" => "Zelora Tune: oyun modu",
        "zelora.work" => "Zelora Tune: çalışma modu",
        "zelora.boost" => "Zelora Tune: hızlandırma",
        var a when a.StartsWith("power.") => "Güç komutu: " + Format.PowerAction(a[6..]),
        _ => e.Action,
    };

    public static string Icon(string action) => action switch
    {
        var a when a.StartsWith("pair") || a.StartsWith("auth") || a.StartsWith("device") || a.StartsWith("identity") => "shield",
        var a when a.StartsWith("apps") || a.StartsWith("windows") => "apps",
        var a when a.StartsWith("macros") => "macro",
        var a when a.StartsWith("transfer") => "transfer",
        var a when a.StartsWith("alert") => "alert",
        var a when a.StartsWith("power") => "power",
        var a when a.StartsWith("clipboard") || a.StartsWith("input") => "clipboard",
        var a when a.StartsWith("screen") => "window",
        var a when a.StartsWith("mirror") => "monitor",
        var a when a.StartsWith("zelora") => "dashboard",
        _ => "history",
    };
}
