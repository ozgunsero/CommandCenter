using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Updates;

namespace CommandCenter.Agent.Host.Updates;

public sealed record ReleaseAsset(long Id, string Name, long Size);
public sealed record ReleaseInfo(string Tag, SemVer Version, string? Notes, DateTimeOffset? PublishedAt, ReleaseAsset? Msi, ReleaseAsset? Apk, ReleaseAsset? Sums);

/// <summary>İndirilmiş ve SHA-256 ile doğrulanmış güncelleme dosyaları.</summary>
public sealed record PreparedUpdate(SemVer Version, string? MsiPath, string? ApkPath, string? ApkSha256, long ApkSize, string? Notes);

public enum UpdateState { Idle, Checking, UpToDate, Available, Downloading, Ready, Error, NoToken }

/// <summary>
/// GitHub Releases üzerinden güncelleme (private depo). Token yalnızca bu PC'de DPAPI ile saklanır;
/// telefon güncellemeyi eşleştiği PC'den alır. İndirilen her dosya SHA256SUMS.txt ile doğrulanır.
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string DefaultRepo = "ozgunsero/CommandCenter";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    private readonly string _dir;
    private readonly string _tokenPath;
    private readonly Func<string> _repo;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SemVer Current { get; }
    public UpdateState State { get; private set; } = UpdateState.Idle;
    public string? Error { get; private set; }
    public ReleaseInfo? Latest { get; private set; }
    public PreparedUpdate? Prepared { get; private set; }
    public DateTimeOffset? CheckedAt { get; private set; }
    public double DownloadProgress { get; private set; }
    public event Action? Changed;

    public UpdateService(string rootDir, Func<string> repo, HttpMessageHandler? handler = null, SemVer? current = null)
    {
        _dir = Path.Combine(rootDir, "updates");
        _tokenPath = Path.Combine(rootDir, "github-token.bin");
        _repo = repo;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromMinutes(10);
        // Kullanıcıya ait bilgi göndermeyen genel istemci adı.
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("CommandCenter-Updater/1.0");
        Current = current ?? CurrentVersion();
        LoadPrepared();
    }

    public static SemVer CurrentVersion()
    {
        var info = typeof(UpdateService).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion;
        return SemVer.TryParse(info, out var v) ? v : new SemVer(0, 0, 0, null);
    }

    // ── Token (DPAPI) ─────────────────────────────────────────────────
    public bool HasToken => File.Exists(_tokenPath);

    public void SetToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) { if (File.Exists(_tokenPath)) File.Delete(_tokenPath); }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_tokenPath)!);
            File.WriteAllBytes(_tokenPath, ProtectedData.Protect(Encoding.UTF8.GetBytes(token.Trim()), Entropy, DataProtectionScope.CurrentUser));
        }
        State = HasToken ? UpdateState.Idle : UpdateState.NoToken;
        Changed?.Invoke();
    }

    private string? Token()
    {
        if (!File.Exists(_tokenPath)) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(_tokenPath), Entropy, DataProtectionScope.CurrentUser)); }
        catch (CryptographicException) { return null; }
    }

    private static readonly byte[] Entropy = "ccbridge-github-v1"u8.ToArray();

    // ── Denetleme ─────────────────────────────────────────────────────
    public void StartBackgroundChecks(Func<bool> enabled) => _ = Task.Run(async () =>
    {
        try { await Task.Delay(TimeSpan.FromSeconds(20), _cts.Token); } catch (OperationCanceledException) { return; }
        while (!_cts.IsCancellationRequested)
        {
            if (enabled() && HasToken) await CheckAsync(download: true);
            try { await Task.Delay(CheckInterval, _cts.Token); } catch (OperationCanceledException) { return; }
        }
    });

    /// <summary>En son sürümü denetler; <paramref name="download"/> ise yeni sürümü indirip doğrular.</summary>
    /// <remarks>İş, çağıran arayüz olsa da arka planda yürür: indirme pencereyi kilitlemez.</remarks>
    public Task CheckAsync(bool download) => Task.Run(() => CheckCoreAsync(download));

    private async Task CheckCoreAsync(bool download)
    {
        if (!await _gate.WaitAsync(0)) return;
        try
        {
            var token = Token();
            if (token is null) { Set(UpdateState.NoToken, "GitHub token'ı girilmemiş"); return; }
            Set(UpdateState.Checking, null);
            var latest = await FetchLatestAsync(token, _cts.Token);
            Latest = latest;
            CheckedAt = DateTimeOffset.UtcNow;
            if (latest is null) { Set(UpdateState.UpToDate, null); return; }

            var newer = latest.Version > Current;
            var apkNewer = Prepared?.ApkPath is null || Prepared.Version < latest.Version;
            if (!newer && !apkNewer) { Set(UpdateState.UpToDate, null); return; }
            if (Prepared is { } p && p.Version >= latest.Version) { Set(newer ? UpdateState.Ready : UpdateState.UpToDate, null); return; }
            if (!download) { Set(UpdateState.Available, null); return; }

            DownloadProgress = 0;
            Set(UpdateState.Downloading, null);
            Prepared = await DownloadAsync(token, latest, _cts.Token);
            Set(newer ? UpdateState.Ready : UpdateState.UpToDate, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException or TaskCanceledException)
        {
            Set(UpdateState.Error, ex.Message);
        }
        finally { _gate.Release(); }
    }

    private async Task<ReleaseInfo?> FetchLatestAsync(string token, CancellationToken ct)
    {
        using var req = Api(HttpMethod.Get, $"https://api.github.com/repos/{_repo()}/releases?per_page=10", token);
        using var res = await _http.SendAsync(req, ct);
        if (res.StatusCode is System.Net.HttpStatusCode.Unauthorized) throw new HttpRequestException("GitHub token'ı geçersiz ya da süresi dolmuş");
        if (res.StatusCode is System.Net.HttpStatusCode.NotFound) throw new HttpRequestException($"Depo bulunamadı ya da token'ın bu depoya erişimi yok: {_repo()}");
        res.EnsureSuccessStatusCode();
        var releases = await JsonSerializer.DeserializeAsync<List<GhRelease>>(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct) ?? [];

        // GitHub'ın liste sonucu önbellekten gelir: yeni yayımlanan sürüm dakikalarca listede görünmeyebilir
        // ("en son sürüm" sorgusu ise hemen döner). İkisi birleştirilir.
        try
        {
            using var latestReq = Api(HttpMethod.Get, $"https://api.github.com/repos/{_repo()}/releases/latest", token);
            using var latestRes = await _http.SendAsync(latestReq, ct);
            if (latestRes.IsSuccessStatusCode
                && await JsonSerializer.DeserializeAsync<GhRelease>(await latestRes.Content.ReadAsStreamAsync(ct), cancellationToken: ct) is { } latest
                && releases.All(r => r.TagName != latest.TagName))
                releases.Add(latest);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException) { }

        return releases
            .Where(r => !r.Draft && !r.Prerelease)
            .Select(r => SemVer.TryParse(r.TagName, out var v) ? ToInfo(r, v) : null)
            .Where(r => r is not null)
            .OrderByDescending(r => r!.Version)
            .FirstOrDefault();
    }

    private static ReleaseInfo ToInfo(GhRelease r, SemVer v)
    {
        ReleaseAsset? Find(Func<string, bool> pred) => r.Assets.Where(a => pred(a.Name)).Select(a => new ReleaseAsset(a.Id, a.Name, a.Size)).FirstOrDefault();
        return new ReleaseInfo(r.TagName, v, r.Body, r.PublishedAt,
            Find(n => n.EndsWith("-x64.msi", StringComparison.OrdinalIgnoreCase)),
            Find(n => n.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)),
            Find(n => n.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)));
    }

    private async Task<PreparedUpdate> DownloadAsync(string token, ReleaseInfo r, CancellationToken ct)
    {
        if (r.Sums is null) throw new InvalidDataException("Sürümde SHA256SUMS.txt yok; doğrulanamayan güncelleme kurulmaz");
        var dir = Path.Combine(_dir, r.Version.ToString());
        Directory.CreateDirectory(dir);
        var sums = ParseSums(Encoding.UTF8.GetString(await DownloadBytesAsync(token, r.Sums, ct)));

        async Task<(string Path, string Sha)?> Get(ReleaseAsset? a, double weightStart, double weight)
        {
            if (a is null) return null;
            if (!sums.TryGetValue(a.Name, out var expected)) throw new InvalidDataException($"{a.Name} için özet yok");
            var path = Path.Combine(dir, Path.GetFileName(a.Name));
            if (!File.Exists(path) || await Sha256HexAsync(path, ct) != expected)
            {
                var tmp = path + ".part";
                await DownloadToFileAsync(token, a, tmp, p => Progress(weightStart + p * weight), ct);
                var actual = await Sha256HexAsync(tmp, ct);
                if (actual != expected) { File.Delete(tmp); throw new InvalidDataException($"{a.Name} özeti uyuşmuyor; indirme reddedildi"); }
                File.Move(tmp, path, overwrite: true);
            }
            return (path, expected);
        }

        var totalSize = (double)((r.Msi?.Size ?? 0) + (r.Apk?.Size ?? 0));
        var msiWeight = totalSize > 0 ? (r.Msi?.Size ?? 0) / totalSize : 0.5;
        var msi = r.Version > Current ? await Get(r.Msi, 0, msiWeight) : null;
        var apk = await Get(r.Apk, msiWeight, 1 - msiWeight);
        var prepared = new PreparedUpdate(r.Version, msi?.Path, apk?.Path, apk?.Sha, apk is null ? 0 : new FileInfo(apk.Value.Path).Length, r.Notes);
        await File.WriteAllTextAsync(Path.Combine(_dir, "prepared.json"), JsonSerializer.Serialize(prepared with { }, PreparedJson), ct);
        Cleanup(r.Version);
        return prepared;
    }

    /// <summary>Yalnızca yüzde değişince bildirir; her okumada bildirmek ekranı binlerce kez çizdirirdi.</summary>
    private void Progress(double p)
    {
        var step = (int)(p * 100) != (int)(DownloadProgress * 100);
        DownloadProgress = p;
        if (step) Changed?.Invoke();
    }

    private async Task<byte[]> DownloadBytesAsync(string token, ReleaseAsset a, CancellationToken ct)
    {
        using var req = Api(HttpMethod.Get, $"https://api.github.com/repos/{_repo()}/releases/assets/{a.Id}", token, binary: true);
        using var res = await _http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task DownloadToFileAsync(string token, ReleaseAsset a, string path, Action<double> progress, CancellationToken ct)
    {
        // api.github.com → S3 yönlendirmesi; .NET yönlendirmede Authorization başlığını göndermez (imzalı URL'ye gerek yok).
        using var req = Api(HttpMethod.Get, $"https://api.github.com/repos/{_repo()}/releases/assets/{a.Id}", token, binary: true);
        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        var total = res.Content.Headers.ContentLength ?? a.Size;
        await using var src = await res.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(path);
        var buf = new byte[81920];
        long done = 0; int n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            done += n;
            if (total > 0) progress(done / (double)total);
        }
    }

    private static HttpRequestMessage Api(HttpMethod m, string url, string token, bool binary = false)
    {
        var req = new HttpRequestMessage(m, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.ParseAdd(binary ? "application/octet-stream" : "application/vnd.github+json");
        req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        return req;
    }

    public static Dictionary<string, string> ParseSums(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(p => p.Length == 2 && p[0].Length == 64)
            .ToDictionary(p => p[1].TrimStart('*'), p => p[0].ToLowerInvariant(), StringComparer.OrdinalIgnoreCase);

    public static async Task<string> Sha256HexAsync(string path, CancellationToken ct = default)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct));
    }

    // ── Kurulum ───────────────────────────────────────────────────────
    /// <summary>
    /// MSI'ı kurar: normal yetkili bir PowerShell, msiexec'i yönetici onayıyla (UAC) başlatır, bitince
    /// CommandCenter'ı yine normal yetkiyle açar. Çağıran uygulama ardından kapanmalıdır.
    /// </summary>
    public bool LaunchPcInstaller()
    {
        if (Prepared?.MsiPath is not { } msi || !File.Exists(msi)) return false;
        var exe = Path.Combine(AppContext.BaseDirectory, "CommandCenter.exe");
        var installedExe = @"C:\Program Files\CommandCenter\CommandCenter.exe";
        var log = Path.Combine(_dir, "install.log");
        var ps1 = Path.Combine(_dir, "install-update.ps1");
        string Q(string s) => "'" + s.Replace("'", "''") + "'";
        File.WriteAllText(ps1, string.Join("\r\n",
            "# CommandCenter güncelleme: msiexec yönetici onayıyla çalışır, uygulama normal yetkiyle yeniden açılır.",
            $"$msi = {Q(msi)}", $"$log = {Q(log)}", $"$installed = {Q(installedExe)}", $"$current = {Q(exe)}",
            "Start-Sleep -Seconds 2",
            "try { $p = Start-Process msiexec.exe -ArgumentList @('/i', ('\"' + $msi + '\"'), '/passive', '/norestart', '/l*v', ('\"' + $log + '\"')) -Verb RunAs -Wait -PassThru; $code = $p.ExitCode } catch { $code = -1 }",
            "Start-Sleep -Seconds 2",
            "if (($code -eq 0 -or $code -eq 3010) -and (Test-Path $installed)) { Start-Process $installed } else { Start-Process $current }"), Encoding.UTF8);
        Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{ps1}\"")
        {
            UseShellExecute = false, CreateNoWindow = true,
        })?.Dispose();
        return true;
    }

    // ── Telefon için APK ──────────────────────────────────────────────
    /// <summary>Kurulumla gelen APK (MSI içinde). Önceden indirilmiş güncellemeden daha yeniyse telefonlara bu sunulur.</summary>
    public string BundledApkPath { get; set; } = Path.Combine(AppContext.BaseDirectory, "android", "CommandCenter.apk");
    private (string Path, long Size, string Sha)? _bundled;

    private (string Path, SemVer Version, long Size, string Sha, string? Notes)? PhoneApk()
    {
        var prepared = Prepared is { ApkPath: { } p, ApkSha256: { } sha } u && File.Exists(p) ? (p, u.Version, u.ApkSize, sha, u.Notes) : ((string, SemVer, long, string, string?)?)null;
        if (prepared is { } pr && pr.Item2 > Current) return prepared;
        if (File.Exists(BundledApkPath))
        {
            try
            {
                if (_bundled is not { } b || b.Path != BundledApkPath || new FileInfo(BundledApkPath).Length != b.Size)
                {
                    using var fs = File.OpenRead(BundledApkPath);
                    _bundled = (BundledApkPath, fs.Length, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(fs)));
                }
                var bb = _bundled.Value;
                if (prepared is not { } pr2 || pr2.Item2 <= Current) return (bb.Path, Current, bb.Size, bb.Sha, null);
            }
            catch (IOException) { }
        }
        return prepared;
    }

    public AndroidUpdateInfo? AndroidUpdate() =>
        PhoneApk() is { } a ? new AndroidUpdateInfo(a.Version.ToString(), a.Size, a.Sha, "/v1/update/android.apk", a.Notes) : null;

    public string? ApkPath => PhoneApk()?.Path;

    public UpdateInfo Info() => new(
        new PcUpdateInfo(Current.ToString(), Latest?.Version.ToString(), Latest is { } l && l.Version > Current, CheckedAt?.ToUnixTimeMilliseconds()),
        AndroidUpdate());

    // ── İç yardımcılar ────────────────────────────────────────────────
    private void Set(UpdateState s, string? error)
    {
        State = s; Error = error;
        Changed?.Invoke();
    }

    private static readonly JsonSerializerOptions PreparedJson = new() { WriteIndented = true, Converters = { new SemVerConverter() } };

    /// <summary>Testler için: hazır güncellemeyi diskten yeniden oku.</summary>
    internal void ReloadPrepared() => LoadPrepared();

    private void LoadPrepared()
    {
        try
        {
            var f = Path.Combine(_dir, "prepared.json");
            if (!File.Exists(f)) { State = HasToken ? UpdateState.Idle : UpdateState.NoToken; return; }
            var p = JsonSerializer.Deserialize<PreparedUpdate>(File.ReadAllText(f), PreparedJson);
            // Zaten kurulmuş (ya da daha eski) bir MSI tekrar önerilmez; APK telefona sunulmaya devam eder.
            if (p is not null && p.Version <= Current) p = p with { MsiPath = null };
            Prepared = p;
            State = p?.MsiPath is not null ? UpdateState.Ready : HasToken ? UpdateState.Idle : UpdateState.NoToken;
        }
        catch (Exception ex) when (ex is JsonException or IOException) { Prepared = null; }
    }

    private void Cleanup(SemVer keep)
    {
        foreach (var d in Directory.EnumerateDirectories(_dir))
            if (SemVer.TryParse(Path.GetFileName(d), out var v) && v != keep)
                try { Directory.Delete(d, true); } catch (IOException) { }
    }

    public void Dispose() { _cts.Cancel(); _http.Dispose(); }

    private sealed class GhRelease
    {
        [JsonPropertyName("tag_name")] public string TagName { get; set; } = "";
        [JsonPropertyName("body")] public string? Body { get; set; }
        [JsonPropertyName("draft")] public bool Draft { get; set; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }
        [JsonPropertyName("published_at")] public DateTimeOffset? PublishedAt { get; set; }
        [JsonPropertyName("assets")] public List<GhAsset> Assets { get; set; } = [];
    }

    private sealed class GhAsset
    {
        [JsonPropertyName("id")] public long Id { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("size")] public long Size { get; set; }
    }

    private sealed class SemVerConverter : JsonConverter<SemVer>
    {
        public override SemVer Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => SemVer.Parse(r.GetString()!);
        public override void Write(Utf8JsonWriter w, SemVer v, JsonSerializerOptions o) => w.WriteStringValue(v.ToString());
    }
}
