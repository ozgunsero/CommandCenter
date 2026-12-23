using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Agent.Host.Services;

/// <summary>Kalan kullanımı veren bir kaynak. Oturum anahtarlarına dokunulmaz: her araç kendi oturumuyla kendi raporunu verir.</summary>
public interface IQuotaSource
{
    string Id { get; }
    string Name { get; }
    /// <summary>Limits dolu ("ok") ya da neden olmadığını söyleyen (missing, sign_in, error) sonuç.</summary>
    Task<QuotaProvider> ReadAsync(CancellationToken ct);
}

internal abstract class QuotaSource(string id, string name) : IQuotaSource
{
    public string Id => id;
    public string Name => name;
    public abstract Task<QuotaProvider> ReadAsync(CancellationToken ct);

    protected QuotaProvider Fail(string status, string message) => new(id, name, status, [], message);
    protected QuotaProvider Ok(IReadOnlyList<QuotaLimit> limits, string? plan = null) =>
        new(id, name, "ok", limits, null, plan, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    protected static JsonElement Prop(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) ? v : default;
    protected static string? Text(JsonElement e, string key) => Prop(e, key) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    protected static double? Number(JsonElement e, string key) => Prop(e, key) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var n) && double.IsFinite(n) ? n : null;
    protected static double Pct(double v) => Math.Round(Math.Clamp(v, 0, 100), 1);

    /// <summary>Çıktının başındaki tanılama satırlarını atlayıp JSON nesnesini okur.</summary>
    protected static JsonDocument? ParseJson(string output)
    {
        var at = output.IndexOf('{');
        if (at < 0) return null;
        try { return JsonDocument.Parse(output[at..]); } catch (JsonException) { return null; }
    }
}

/// <summary>Claude: Claude Code'un kendi <c>/usage</c> raporu. Bu komut modele istek göndermez.</summary>
internal sealed partial class ClaudeQuota : QuotaSource
{
    public ClaudeQuota() : base("claude", "Claude") { }

    public static string? Find()
    {
        if (CliTool.OnPath("claude.exe") is { } onPath) return onPath;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var own = Path.Combine(home, ".local", "bin", "claude.exe");
        if (File.Exists(own)) return own;
        // Masaüstü uygulamasıyla gelen Claude Code; her sürüm ayrı klasördedir, en yenisi alınır. Uygulama Store paketi olduğunda
        // klasörü paketin kendi alanındadır.
        var roots = new List<string> { Path.Combine(roaming, "Claude", "claude-code") };
        roots.AddRange(Dirs(Path.Combine(local, "Claude-Data")).Select(d => Path.Combine(d, "claude-code")));
        foreach (var package in Dirs(Path.Combine(local, "Packages"), "*Claude*"))
        {
            roots.Add(Path.Combine(package, "LocalCache", "Roaming", "Claude", "claude-code"));
            roots.AddRange(Dirs(Path.Combine(package, "LocalCache", "Local", "Claude-Data")).Select(d => Path.Combine(d, "claude-code")));
        }
        return roots.SelectMany(Files).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;

        static IEnumerable<string> Dirs(string path, string pattern = "*")
        {
            try { return Directory.Exists(path) ? Directory.GetDirectories(path, pattern) : []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        }
        static IEnumerable<FileInfo> Files(string root)
        {
            try
            {
                return !Directory.Exists(root) ? [] : new DirectoryInfo(root).GetFiles("claude.exe",
                    new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true });
            }
            catch (IOException) { return []; }
        }
    }

    public override async Task<QuotaProvider> ReadAsync(CancellationToken ct)
    {
        if (Find() is not { } exe) return Fail("missing", "Bu PC'de Claude Code bulunamadı.");
        var r = await CliTool.RunAsync(CliTool.Start(exe, "-p", "/usage", "--output-format", "json"), TimeSpan.FromSeconds(45), ct);
        using var doc = ParseJson(r.Output);
        var text = doc is null ? null : Text(doc.RootElement, "result");
        if (text is null) return Fail("error", "Claude Code kullanım raporu vermedi.");
        if (NotSignedIn().IsMatch(text)) return Fail("sign_in", "Claude Code'da oturum açık değil. PC'de Ayarlar → Hizmetler → Claude'da oturum aç.");
        var limits = Parse(text);
        return limits.Count > 0 ? Ok(limits) : Fail("error", "Claude Code'un kullanım raporu okunamadı.");
    }

    /// <summary>"Current session: 12% used · resets 3pm (Europe/Istanbul)" gibi satırlar; ad, yüzde ve yenilenme ayrı satırlarda da olabilir.</summary>
    internal static IReadOnlyList<QuotaLimit> Parse(string text) =>
        [.. LimitRx().Matches(text).Select(m =>
        {
            var name = m.Groups["name"].Value;
            var model = m.Groups["model"].Value;
            var label = name.EndsWith("session", StringComparison.OrdinalIgnoreCase) ? "5 saatlik"
                : model.Length == 0 || model.StartsWith("all", StringComparison.OrdinalIgnoreCase) ? "Haftalık" : $"Haftalık ({model.Replace(" only", "", StringComparison.OrdinalIgnoreCase)})";
            var reset = m.Groups["reset"].Value.Trim();
            return new QuotaLimit(label, Pct(double.Parse(m.Groups["pct"].Value, CultureInfo.InvariantCulture)), null, reset.Length == 0 ? null : reset);
        }).DistinctBy(l => l.Label)];

    [GeneratedRegex(@"(?<name>Current (?:session|week))(?: \((?<model>[^)\n]+)\))?(?:(?!Current )[^%])*?(?<pct>\d+(?:\.\d+)?)\s*% used(?:[^\n]*?(?:\n\s*)?\bresets\s+(?:at |in )?(?<reset>[^\n]+))?", RegexOptions.IgnoreCase)]
    private static partial Regex LimitRx();
    [GeneratedRegex(@"not logged in|/login|please log in|authentication", RegexOptions.IgnoreCase)] private static partial Regex NotSignedIn();
}

/// <summary>
/// Codex: <c>codex app-server</c>'ın hesap sınırı sorgusu; sohbet açılmaz. PhoneBox'ın CodexQuota'sından uyarlanmıştır
/// (MIT, © 2026 Ersin KOÇ; THIRD-PARTY-NOTICES.md).
/// </summary>
internal sealed class CodexQuota : QuotaSource
{
    public CodexQuota() : base("codex", "Codex") { }

    private static string? Find()
    {
        if (CliTool.OnPath("codex.exe") is { } exe) return exe;
        // npm: codex.cmd'nin yanındaki pakette asıl exe durur; cmd üzerinden çalıştırmaya gerek kalmaz.
        if (CliTool.OnPath("codex.cmd") is { } cmd)
        {
            var (arch, triple) = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? ("arm64", "aarch64-pc-windows-msvc") : ("x64", "x86_64-pc-windows-msvc");
            var openai = Path.Combine(Path.GetDirectoryName(cmd)!, "node_modules", "@openai");
            var tail = Path.Combine("vendor", triple, "codex", "codex.exe");
            string[] at = [Path.Combine(openai, "codex", tail), Path.Combine(openai, $"codex-win32-{arch}", tail), Path.Combine(openai, "codex", "node_modules", "@openai", $"codex-win32-{arch}", tail)];
            if (at.FirstOrDefault(File.Exists) is { } native) return native;
        }
        try
        {
            return new Windows.Management.Deployment.PackageManager().FindPackagesForUser("", "OpenAI.Codex_2p2nqsd0c76g0")
                .Select(p => Path.Combine(p.InstalledLocation.Path, "app", "resources", "codex.exe")).FirstOrDefault(File.Exists);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { return null; }
    }

    public override async Task<QuotaProvider> ReadAsync(CancellationToken ct)
    {
        if (Find() is not { } exe) return Fail("missing", "Codex bu PC'de kurulu değil.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var p = Process.Start(CliTool.Start(exe, "app-server")) ?? throw new IOException("Codex başlatılamadı");
        var drain = CliTool.DrainAsync(p.StandardError, deadline.Token);
        try
        {
            await Send(new { id = 1, method = "initialize", @params = new { clientInfo = new { name = "commandcenter", title = "CommandCenter", version = "1" } } });
            if (await Answer(1) is null) return Fail("error", "Codex yanıt vermedi.");
            await Send(new { method = "initialized" });
            await Send(new { id = 2, method = "account/rateLimits/read" });
            if (await Answer(2) is not { } result) return Fail("sign_in", "Codex'te oturum açık değil. PC'de bir terminalde codex login çalıştırın.");
            var (limits, plan) = Parse(result);
            return limits.Count > 0 ? Ok(limits, plan) : Fail("error", "Codex bu hesap için sınır bildirmiyor.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Fail("error", "Codex zamanında yanıt vermedi."); }
        finally
        {
            CliTool.Kill(p);   // app-server girişi kapansa da çalışmayı sürdürür
            try { await drain.WaitAsync(TimeSpan.FromSeconds(3), CancellationToken.None); } catch (Exception) { }
        }

        async Task Send<T>(T message)
        {
            await p.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), deadline.Token);
            await p.StandardInput.FlushAsync(deadline.Token);
        }

        // null: Codex isteği reddetti.
        async Task<JsonElement?> Answer(int id)
        {
            while (await p.StandardOutput.ReadLineAsync(deadline.Token) is { } line)
            {
                using var doc = ParseJson(line);
                if (doc is null || Prop(doc.RootElement, "method").ValueKind != JsonValueKind.Undefined || Number(doc.RootElement, "id") != id) continue;
                return Prop(doc.RootElement, "result") is { ValueKind: JsonValueKind.Object } r ? r.Clone() : null;
            }
            throw new IOException("Codex beklenmedik biçimde kapandı");
        }
    }

    internal static (IReadOnlyList<QuotaLimit> Limits, string? Plan) Parse(JsonElement result)
    {
        var rate = Prop(Prop(result, "rateLimitsByLimitId"), "codex");
        if (rate.ValueKind != JsonValueKind.Object) rate = Prop(result, "rateLimits");
        var limits = new List<QuotaLimit>();
        foreach (var key in new[] { "primary", "secondary" })
        {
            var w = Prop(rate, key);
            if (Number(w, "usedPercent") is not { } used) continue;
            var label = Number(w, "windowDurationMins") switch
            {
                10080 => "Haftalık",
                { } m when m >= 1440 => $"{m / 1440:0.#} günlük",
                { } m when m > 0 => $"{m / 60:0.#} saatlik",
                _ => key == "primary" ? "Kısa süreli" : "Uzun süreli",
            };
            limits.Add(new(label, Pct(used), Number(w, "resetsAt") is { } s and >= 0 and <= 253402300799 ? (long)(s * 1000) : null));
        }
        var plan = Text(rate, "planType")?.Replace('_', ' ').Trim();
        return (limits, string.IsNullOrEmpty(plan) ? null : char.ToUpperInvariant(plan[0]) + plan[1..]);
    }
}

/// <summary>
/// Antigravity: <c>agy</c> aracının kullanım raporu. PhoneBox'ın QuotaMonitor.Antigravity'sinden uyarlanmıştır
/// (MIT, © 2026 Ersin KOÇ; THIRD-PARTY-NOTICES.md).
/// </summary>
internal sealed partial class AntigravityQuota : QuotaSource
{
    public AntigravityQuota() : base("antigravity", "Antigravity") { }

    private static string? Find() => CliTool.OnPath("agy.exe") ?? new[]
    {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "bin", "agy.exe"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe"),
    }.FirstOrDefault(File.Exists);

    public override async Task<QuotaProvider> ReadAsync(CancellationToken ct)
    {
        if (Find() is not { } exe) return Fail("missing", "Antigravity'nin komut satırı aracı (agy) bu PC'de yok.");
        // Oturum yoksa agy tarayıcı açar; telefon sordu diye PC'de pencere belirmesin.
        if (!SignedIn()) return Fail("sign_in", "Antigravity'de oturum açık değil. PC'de bir terminalde agy çalıştırıp giriş yapın.");
        var v = VersionRx().Match((await CliTool.RunAsync(Agy("--version"), TimeSpan.FromSeconds(15), ct)).Output);
        if (!v.Success || !Version.TryParse(v.Value, out var version) || version < new Version(1, 1, 11))
            return Fail("error", "Antigravity'nin bu sürümü kullanım raporu vermiyor; güncelleyin.");
        // 1.5.22'den önce rapor yalnızca yazdırma kipindedir. Rapor komutu modele istek göndermez.
        var r = await CliTool.RunAsync(version >= new Version(1, 5, 22) ? Agy("usage", "--json")
            : Agy("-p", "/usage", "--output-format", "json", "--print-timeout", "15s"), TimeSpan.FromSeconds(30), ct);
        using var doc = ParseJson(r.Output);
        var limits = doc is null ? [] : Parse(doc.RootElement);
        return limits.Count > 0 ? Ok(limits) : Fail("error", "Antigravity kullanım raporu vermedi.");

        ProcessStartInfo Agy(params string[] args)
        {
            var s = CliTool.Start(exe, args);
            s.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
            s.Environment["BROWSER"] = "false";
            return s;
        }
    }

    internal static IReadOnlyList<QuotaLimit> Parse(JsonElement root)
    {
        var command = Prop(root, "command");
        if (Text(root, "status") != "SUCCESS" || Text(command, "name") != "usage" || Prop(Prop(command, "data"), "groups") is not { ValueKind: JsonValueKind.Array } groups) return [];
        var limits = new List<QuotaLimit>();
        foreach (var g in groups.EnumerateArray())
        {
            if (Prop(g, "buckets") is not { ValueKind: JsonValueKind.Array } buckets) continue;
            var group = Text(g, "name") is { } n ? n.Contains("Gemini", StringComparison.OrdinalIgnoreCase) ? "Gemini" : n.Contains("Claude", StringComparison.OrdinalIgnoreCase) ? "Claude ve GPT" : n : "";
            foreach (var b in buckets.EnumerateArray())
            {
                // disabled: haftalık sınır dolduğunda 5 saatlik sınır geçersizdir.
                if (Prop(b, "disabled").ValueKind == JsonValueKind.True || Number(b, "remaining_fraction") is not { } left) continue;
                var window = Text(b, "window") switch { "5h" => "5 saatlik", "weekly" => "haftalık", var w => w ?? "" };
                limits.Add(new($"{group} {window}".Trim(), Pct((1 - left) * 100),
                    DateTimeOffset.TryParse(Text(b, "reset_time"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.ToUnixTimeMilliseconds() : null));
            }
        }
        return limits;
    }

    /// <summary>Windows Kimlik Bilgisi Yöneticisi'nde agy'nin kaydı var mı? Yalnızca varlığına bakılır, içeriği okunmaz.</summary>
    private static bool SignedIn() => Has("gemini:antigravity") || Has("gemini:antigravity-unified");

    private static bool Has(string target)
    {
        if (!CredEnumerate(target, 0, out var count, out var list)) return false;
        CredFree(list);
        return count > 0;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredEnumerate(string filter, uint flags, out int count, out nint credentials);
    [DllImport("advapi32.dll")] private static extern void CredFree(nint buffer);
    [GeneratedRegex(@"\d+\.\d+\.\d+")] private static partial Regex VersionRx();
}
