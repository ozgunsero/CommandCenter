using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using CommandCenter.Core.Config;
using CommandCenter.Core.Protocol;
using CommandCenter.Core.Security;

namespace CommandCenter.Core.Transfers;

public sealed record TransferState
{
    public required string TransferId { get; init; }
    public required string DeviceId { get; init; }
    public required string DeviceName { get; init; }
    public required string ClientRef { get; init; }
    public required string Name { get; init; }
    public required long Size { get; init; }
    public string? Mime { get; init; }
    public string? Sha256 { get; init; }
    public required string Category { get; init; }
    public DateTimeOffset? CapturedAt { get; init; }
    public string? Source { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public long Offset { get; init; }
}

public sealed record SavedFile(string TransferId, string DeviceName, string FullPath, string SavedName, string FolderLabel, long Size, string Category, DateTimeOffset At);

public sealed class TransferException(int status, string code, string message, long? offset = null) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public long? Offset { get; } = offset;
}

/// <summary>
/// Devam ettirilebilir parçalı yükleme (04-protokol.md §6). Kısmi veriler <c>stagingRoot</c> altında
/// <c>{id}.part</c> + <c>{id}.json</c> olarak tutulur; uygulama yeniden başlasa da devam edilebilir.
/// </summary>
public sealed class TransferManager
{
    public const int DefaultChunkSize = 4 * 1024 * 1024;
    public const int MaxChunkSize = 16 * 1024 * 1024;
    public static readonly HashSet<string> Categories = ["image", "video", "audio", "document", "archive", "other"];

    private readonly string _staging;
    private readonly Func<TransferSettings> _settings;
    private readonly TimeProvider _clock;
    private readonly Action<string>? _markOfTheWeb;
    private readonly ConcurrentDictionary<string, TransferState> _transfers = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    public event Action<SavedFile>? Saved;
    public event Action<TransferState>? Progress;

    public TransferManager(string stagingRoot, Func<TransferSettings> settings, TimeProvider clock, Action<string>? markOfTheWeb = null)
    {
        _staging = stagingRoot;
        _settings = settings;
        _clock = clock;
        _markOfTheWeb = markOfTheWeb;
        Directory.CreateDirectory(_staging);
        LoadExisting();
    }

    public IReadOnlyList<TransferState> Active => _transfers.Values.OrderBy(t => t.CreatedAt).ToList();

    public TransferState Create(TransferCreate req, string deviceId, string deviceName, out bool existing)
    {
        Cleanup();
        if (req.Size < 0 || req.Size > 1L << 40) throw new TransferException(400, ErrorCodes.BadRequest, "size geçersiz");
        if (string.IsNullOrWhiteSpace(req.ClientRef) || req.ClientRef.Length > 128) throw new TransferException(400, ErrorCodes.BadRequest, "client_ref geçersiz");
        var category = Categories.Contains(req.Category) ? req.Category : "other";

        var found = _transfers.Values.FirstOrDefault(t => t.DeviceId == deviceId && t.ClientRef == req.ClientRef && t.Size == req.Size);
        if (found is not null) { existing = true; return found; }
        existing = false;

        var now = _clock.GetUtcNow();
        var target = TargetFolder(category, req.CapturedAt ?? now, deviceName);
        EnsureSpace(target, req.Size);

        var state = new TransferState
        {
            TransferId = Ids.TransferId(),
            DeviceId = deviceId,
            DeviceName = deviceName,
            ClientRef = req.ClientRef,
            Name = FileNameSanitizer.Sanitize(req.Name),
            Size = req.Size,
            Mime = req.Mime,
            Sha256 = req.Sha256,
            Category = category,
            CapturedAt = req.CapturedAt,
            Source = req.Source,
            CreatedAt = now,
            ExpiresAt = now.AddHours(_settings().PartialRetentionHours),
        };
        File.Create(PartPath(state.TransferId)).Dispose();
        Persist(state);
        _transfers[state.TransferId] = state;
        Progress?.Invoke(state);
        return state;
    }

    public TransferState Get(string id, string deviceId)
    {
        if (!_transfers.TryGetValue(id, out var t) || t.DeviceId != deviceId)
            throw new TransferException(404, ErrorCodes.NotFound, "aktarım bulunamadı");
        return t;
    }

    public async Task<long> AppendAsync(string id, string deviceId, long offset, Stream body, long? contentLength, CancellationToken ct)
    {
        var gate = _locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var t = Get(id, deviceId);
            if (offset != t.Offset) throw new TransferException(409, ErrorCodes.Conflict, "ofset uyuşmuyor", t.Offset);
            if (contentLength is > MaxChunkSize) throw new TransferException(413, ErrorCodes.BadRequest, "parça çok büyük");

            var remaining = t.Size - t.Offset;
            long written = 0;
            await using (var fs = new FileStream(PartPath(id), FileMode.Open, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                fs.Seek(t.Offset, SeekOrigin.Begin);
                var buffer = new byte[81920];
                int read;
                while ((read = await body.ReadAsync(buffer, ct)) > 0)
                {
                    if (written + read > remaining || written + read > MaxChunkSize)
                    {
                        fs.SetLength(t.Offset);
                        throw new TransferException(413, ErrorCodes.BadRequest, "bildirilen boyut aşıldı");
                    }
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                    written += read;
                }
                await fs.FlushAsync(ct);
            }

            t = t with { Offset = t.Offset + written };
            _transfers[id] = t;
            Persist(t);
            Progress?.Invoke(t);
            return t.Offset;
        }
        finally { gate.Release(); }
    }

    public async Task<SavedFile> CompleteAsync(string id, string deviceId, CancellationToken ct)
    {
        var gate = _locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var t = Get(id, deviceId);
            if (t.Offset != t.Size) throw new TransferException(409, ErrorCodes.Conflict, "aktarım tamamlanmadı", t.Offset);

            if (!string.IsNullOrEmpty(t.Sha256))
            {
                await using var fs = File.OpenRead(PartPath(id));
                var actual = Base64Url.Encode(await SHA256.HashDataAsync(fs, ct));
                var expected = t.Sha256.Length == 64 ? Base64Url.Encode(Convert.FromHexString(t.Sha256)) : t.Sha256;
                if (!string.Equals(actual, expected, StringComparison.Ordinal))
                {
                    Delete(id);
                    throw new TransferException(422, ErrorCodes.Conflict, "SHA-256 özeti uyuşmuyor");
                }
            }

            var settings = _settings();
            var date = t.CapturedAt ?? t.CreatedAt;
            var ctx = new NamingContext(date.ToLocalTime(), t.DeviceName, t.Name, t.Category);
            var folder = TargetFolder(t.Category, date, t.DeviceName);
            Directory.CreateDirectory(folder);
            var name = NamingTemplate.RenderName(settings.NameTemplate, ctx);
            var final = UniquePath(folder, name);
            File.Move(PartPath(id), final);
            File.Delete(MetaPath(id));
            _transfers.TryRemove(id, out _);
            _locks.TryRemove(id, out _);

            if (settings.MarkOfTheWeb)
            {
                try { _markOfTheWeb?.Invoke(final); } catch (IOException) { /* FAT32/exFAT: ADS desteklenmez */ }
            }

            var saved = new SavedFile(id, t.DeviceName, final, Path.GetFileName(final), FolderLabel(folder), t.Size, t.Category, _clock.GetUtcNow());
            Saved?.Invoke(saved);
            return saved;
        }
        finally { gate.Release(); }
    }

    public void Cancel(string id, string deviceId)
    {
        Get(id, deviceId);
        Delete(id);
    }

    public void Cleanup()
    {
        var now = _clock.GetUtcNow();
        foreach (var t in _transfers.Values.Where(t => t.ExpiresAt <= now).ToList()) Delete(t.TransferId);
    }

    private string TargetFolder(string category, DateTimeOffset date, string device)
    {
        var folders = _settings().Folders;
        var template = folders.GetValueOrDefault(category) ?? folders.GetValueOrDefault("other") ?? @"%USERPROFILE%\Downloads\CommandCenter";
        return NamingTemplate.RenderFolder(template, new NamingContext(date.ToLocalTime(), device, "", category));
    }

    private static void EnsureSpace(string folder, long size)
    {
        try
        {
            var root = Path.GetPathRoot(folder);
            if (string.IsNullOrEmpty(root)) return;
            var free = new DriveInfo(root).AvailableFreeSpace;
            if (free < size + size / 20)
                throw new TransferException(507, ErrorCodes.InsufficientStorage, "hedef diskte yeterli alan yok");
        }
        catch (ArgumentException) { }
        catch (IOException) { }
    }

    private static string UniquePath(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        if (!Path.GetFullPath(path).StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
            throw new TransferException(400, ErrorCodes.BadRequest, "geçersiz ad");
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{stem}_{i}{ext}");
        return path;
    }

    private static string FolderLabel(string folder)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return folder.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + folder[home.Length..] : folder;
    }

    private void Delete(string id)
    {
        _transfers.TryRemove(id, out _);
        _locks.TryRemove(id, out _);
        TryDelete(PartPath(id));
        TryDelete(MetaPath(id));
    }

    private static void TryDelete(string p) { try { File.Delete(p); } catch (IOException) { } }

    private void LoadExisting()
    {
        foreach (var meta in Directory.EnumerateFiles(_staging, "tr_*.json"))
        {
            try
            {
                var t = JsonSerializer.Deserialize<TransferState>(File.ReadAllText(meta), ProtocolJson.Options);
                if (t is null || !File.Exists(PartPath(t.TransferId))) { TryDelete(meta); continue; }
                // Diskteki gerçek uzunluk esas alınır (yarım yazılmış parça sonrası).
                var len = new FileInfo(PartPath(t.TransferId)).Length;
                _transfers[t.TransferId] = t with { Offset = Math.Min(len, t.Size) };
            }
            catch (JsonException) { TryDelete(meta); }
        }
        Cleanup();
    }

    private void Persist(TransferState t) => AtomicFile.WriteAllText(MetaPath(t.TransferId), JsonSerializer.Serialize(t, ProtocolJson.Options));
    private string PartPath(string id) => Path.Combine(_staging, SafeId(id) + ".part");
    private string MetaPath(string id) => Path.Combine(_staging, SafeId(id) + ".json");

    private static string SafeId(string id) =>
        id.StartsWith("tr_") && id.Length <= 40 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? id : throw new TransferException(404, ErrorCodes.NotFound, "aktarım bulunamadı");
}
