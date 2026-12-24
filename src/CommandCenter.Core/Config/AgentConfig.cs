using System.Text.Json;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Core.Config;

public sealed class AgentConfig
{
    public string PcId { get; set; } = "";
    public string PcName { get; set; } = Environment.MachineName;
    public int Port { get; set; } = ProtocolInfo.DefaultPort;

    /// <summary>Açıksa CGNAT (100.64/10, Tailscale) ve <see cref="ExtraCidrs"/> kabul edilir.</summary>
    public bool AllowRemote { get; set; }
    public List<string> ExtraCidrs { get; set; } = [];

    public string? AdbPath { get; set; }
    public bool UsbEnabled { get; set; } = true;
    public bool MdnsEnabled { get; set; } = true;

    /// <summary>Makrolarda "command" adımına izin (03-guvenlik.md §4).</summary>
    public bool AllowCommandSteps { get; set; }

    /// <summary>Telefondan Windows kilidini açma (kilit ekranı bileşeni + cihazda pc.unlock izni gerekir).</summary>
    public bool RemoteUnlock { get; set; }

    /// <summary>Bilgisayar açıldıktan sonraki ilk girişi de telefondan yapma (CommandCenterLogon hizmeti; RemoteUnlock gerekir).</summary>
    public bool BootUnlock { get; set; }

    /// <summary>"system" | "light" | "dark"</summary>
    public string Theme { get; set; } = "system";
    /// <summary>Renk teması (brand, ocean, forest, sunset, lavender, graphite); her biri açık/koyu uyumlu.</summary>
    public string Palette { get; set; } = "brand";
    public bool StartMinimized { get; set; } = true;

    public List<AppEntry> Apps { get; set; } = [];
    public bool IncludeStartMenu { get; set; } = true;
    public List<MacroDef> Macros { get; set; } = [];
    public List<AlertRule> AlertRules { get; set; } = DefaultAlertRules();
    public TransferSettings Transfers { get; set; } = new();
    public MirrorSettings Mirror { get; set; } = new();

    /// <summary>AI kotalarının sırası (claude, codex, antigravity); listede olmayanlar sona kalır.</summary>
    public List<string> QuotaOrder { get; set; } = [];

    /// <summary>Güncellemelerin denetlendiği GitHub deposu (owner/name).</summary>
    public string UpdateRepo { get; set; } = "ozgunsero/CommandCenter";
    public bool AutoUpdateCheck { get; set; } = true;

    public static List<AlertRule> DefaultAlertRules() =>
    [
        new() { RuleId = "cpu-temp", Metric = "cpu.temp", Op = ">", Value = 85, ForMs = 10000, ClearBelow = 80, Severity = "warn" },
        new() { RuleId = "cpu-temp-crit", Metric = "cpu.temp", Op = ">", Value = 95, ForMs = 3000, ClearBelow = 90, Severity = "critical" },
        new() { RuleId = "gpu-temp", Metric = "gpu.temp", Op = ">", Value = 83, ForMs = 10000, ClearBelow = 78, Severity = "warn" },
        new() { RuleId = "ram-used", Metric = "ram.used_pct", Op = ">", Value = 92, ForMs = 30000, ClearBelow = 85, Severity = "warn" },
    ];
}

/// <summary>Ekran yansıtma (telefon → PC): görüntünün yanında neler yapılsın.</summary>
public sealed class MirrorSettings
{
    /// <summary>Telefon bu PC'nin fare ve klavyesiyle yönetilir.</summary>
    public bool Control { get; set; } = true;
    /// <summary>Telefonun sesi bu PC'den çalar (telefonun hoparlörü susar).</summary>
    public bool Sound { get; set; } = true;
    /// <summary>Telefonda kopyalanan metin PC panosuna gelir; pencerede Ctrl+V PC'deki metni telefona yapıştırır.</summary>
    public bool Clipboard { get; set; } = true;
}

public sealed class AppEntry
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    /// <summary>"exe" | "lnk" | "uwp" | "shell" (Windows Tüm uygulamalar kimliği) | "url" (http, steam://, com.epicgames…)</summary>
    public string Kind { get; set; } = "exe";
    /// <summary>exe/lnk yolu, UWP için AUMID, url için adres.</summary>
    public required string Target { get; set; }
    public string? WorkingDir { get; set; }
    public string? DefaultArgs { get; set; }
    /// <summary>İsteğe bağlı simge kaynağı (exe, ico, jpg/png); Steam/Epic oyunları için.</summary>
    public string? IconSource { get; set; }
    /// <summary>Ad → argüman dizisi. İstemci yalnızca adı seçebilir.</summary>
    public Dictionary<string, string> ArgsProfiles { get; set; } = [];
    public bool Pinned { get; set; } = true;
}

public sealed class MacroDef
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public string? Icon { get; set; }
    /// <summary>"active" | "ok" | "warn" | "neutral"</summary>
    public string ColorRole { get; set; } = "neutral";
    public List<MacroStep> Steps { get; set; } = [];
}

public sealed class MacroStep
{
    /// <summary>launch | focus | keys | text | media | audio | wait | open_url | open_folder | command</summary>
    public required string Type { get; set; }
    public string? AppId { get; set; }
    public string? ArgsProfile { get; set; }
    public string? Keys { get; set; }
    public string? Text { get; set; }
    public string? Key { get; set; }
    public int? Volume { get; set; }
    public bool? Muted { get; set; }
    public int? Ms { get; set; }
    public string? Url { get; set; }
    public string? Path { get; set; }
    public string? Exe { get; set; }
    public string? Args { get; set; }

    public override string ToString() => Type switch
    {
        "launch" or "focus" => $"{Type} {AppId}",
        "keys" => $"keys {Keys}",
        "text" => "text …",
        "media" => $"media {Key}",
        "audio" => $"audio {Volume}{(Muted is true ? " muted" : "")}",
        "wait" => $"wait {Ms} ms",
        "open_url" => $"open_url {Url}",
        "open_folder" => $"open_folder {Path}",
        "command" => $"command {Exe}",
        _ => Type,
    };
}

public sealed class TransferSettings
{
    public string NameTemplate { get; set; } = "{date:yyyy-MM-dd_HHmmss}_{device}_{stem}{ext}";
    public Dictionary<string, string> Folders { get; set; } = new()
    {
        ["image"] = @"%USERPROFILE%\Pictures\CommandCenter\{yyyy}\{MM}",
        ["video"] = @"%USERPROFILE%\Videos\CommandCenter\{yyyy}\{MM}",
        ["audio"] = @"%USERPROFILE%\Music\CommandCenter",
        ["document"] = @"%USERPROFILE%\Downloads\CommandCenter",
        ["archive"] = @"%USERPROFILE%\Downloads\CommandCenter",
        ["other"] = @"%USERPROFILE%\Downloads\CommandCenter",
    };
    public bool MarkOfTheWeb { get; set; } = true;
    public int PartialRetentionHours { get; set; } = 24;
}

/// <summary>JSON dosyasında saklanan yapılandırma; atomik yazar.</summary>
public sealed class ConfigStore(string path)
{
    private readonly Lock _gate = new();
    public string Path { get; } = path;
    public AgentConfig Current { get; private set; } = new();
    public event Action<AgentConfig>? Changed;

    public AgentConfig Load()
    {
        lock (_gate)
        {
            if (File.Exists(Path))
            {
                try { Current = JsonSerializer.Deserialize<AgentConfig>(File.ReadAllText(Path), ProtocolJson.Pretty) ?? new(); }
                catch (JsonException) { File.Copy(Path, Path + ".bad", true); Current = new(); }
            }
            var dirty = false;
            if (string.IsNullOrEmpty(Current.PcId)) { Current.PcId = Security.Ids.PcId(); dirty = true; }
            if (dirty || !File.Exists(Path)) SaveLocked();
            return Current;
        }
    }

    public void Update(Action<AgentConfig> mutate)
    {
        lock (_gate)
        {
            mutate(Current);
            SaveLocked();
        }
        Changed?.Invoke(Current);
    }

    private void SaveLocked() => AtomicFile.WriteAllText(Path, JsonSerializer.Serialize(Current, ProtocolJson.Pretty));
}

public static class AtomicFile
{
    public static void WriteAllText(string path, string content)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }
}
