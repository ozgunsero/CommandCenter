using CommandCenter.Core.Config;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Security;

namespace CommandCenter.Core.Macros;

/// <summary>Makro adımlarının uygulandığı masaüstü eylemleri (Windows tarafında gerçeklenir).</summary>
public interface IDesktopActions
{
    Task<int?> LaunchAsync(AppEntry app, string? argsProfile, CancellationToken ct);
    Task FocusAppAsync(AppEntry app, CancellationToken ct);
    Task SendKeysAsync(string chord, CancellationToken ct);
    Task TypeTextAsync(string text, CancellationToken ct);
    Task MediaKeyAsync(string key, CancellationToken ct);
    Task SetAudioAsync(int? volume, bool? muted, CancellationToken ct);
    Task OpenUrlAsync(string url, CancellationToken ct);
    Task OpenFolderAsync(string path, CancellationToken ct);
    Task RunCommandAsync(string exe, string? args, CancellationToken ct);
}

public sealed class MacroRunner(IDesktopActions desktop, Func<AgentConfig> config)
{
    public static readonly HashSet<string> MediaKeys = ["play_pause", "next", "prev", "stop"];

    public IReadOnlyList<MacroInfo> List() =>
        config().Macros.Select(m => new MacroInfo(m.Id, m.Name, m.Icon, m.ColorRole, m.Steps.Count,
            m.Steps.Any(s => s.Type == "command"))).ToList();

    /// <summary>Makroyu arka planda başlatır; ilerleme ve sonuç geri çağrılarla bildirilir.</summary>
    public string Start(string macroId, Action<MacroProgress> progress, Action<MacroDone> done, CancellationToken ct)
    {
        var cfg = config();
        var macro = cfg.Macros.FirstOrDefault(m => m.Id == macroId)
                    ?? throw new ProtocolException(ErrorCodes.NotFound, "makro bulunamadı");
        if (!cfg.AllowCommandSteps && macro.Steps.Any(s => s.Type == "command"))
            throw new ProtocolException(ErrorCodes.ScopeDenied, "komut adımları PC ayarlarında kapalı");

        var runId = "m_" + Ids.Ulid();
        _ = Task.Run(async () =>
        {
            try
            {
                for (var i = 0; i < macro.Steps.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    progress(new MacroProgress(runId, i + 1, macro.Steps.Count));
                    await ExecuteAsync(macro.Steps[i], cfg, ct);
                }
                done(new MacroDone(runId, true, null));
            }
            catch (Exception ex)
            {
                done(new MacroDone(runId, false, ex.Message));
            }
        }, CancellationToken.None);
        return runId;
    }

    public async Task ExecuteAsync(MacroStep s, AgentConfig cfg, CancellationToken ct)
    {
        switch (s.Type)
        {
            case "launch":
                await desktop.LaunchAsync(App(cfg, s.AppId), s.ArgsProfile, ct);
                break;
            case "focus":
                await desktop.FocusAppAsync(App(cfg, s.AppId), ct);
                break;
            case "keys":
                await desktop.SendKeysAsync(Required(s.Keys, "keys"), ct);
                break;
            case "text":
                await desktop.TypeTextAsync(Required(s.Text, "text"), ct);
                break;
            case "media":
                if (!MediaKeys.Contains(s.Key ?? "")) throw new InvalidOperationException("geçersiz medya tuşu");
                await desktop.MediaKeyAsync(s.Key!, ct);
                break;
            case "audio":
                await desktop.SetAudioAsync(s.Volume is null ? null : Math.Clamp(s.Volume.Value, 0, 100), s.Muted, ct);
                break;
            case "wait":
                await Task.Delay(Math.Clamp(s.Ms ?? 0, 0, 60_000), ct);
                break;
            case "open_url":
                var url = Required(s.Url, "url");
                if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
                    throw new InvalidOperationException("yalnızca http/https adresleri açılabilir");
                await desktop.OpenUrlAsync(url, ct);
                break;
            case "open_folder":
                await desktop.OpenFolderAsync(Environment.ExpandEnvironmentVariables(Required(s.Path, "path")), ct);
                break;
            case "command":
                if (!cfg.AllowCommandSteps) throw new InvalidOperationException("komut adımları kapalı");
                await desktop.RunCommandAsync(Required(s.Exe, "exe"), s.Args, ct);
                break;
            default:
                throw new InvalidOperationException($"bilinmeyen adım: {s.Type}");
        }
    }

    private static AppEntry App(AgentConfig cfg, string? id) =>
        cfg.Apps.FirstOrDefault(a => a.Id == id) ?? throw new InvalidOperationException($"uygulama bulunamadı: {id}");

    private static string Required(string? v, string name) =>
        string.IsNullOrEmpty(v) ? throw new InvalidOperationException($"{name} eksik") : v;
}
