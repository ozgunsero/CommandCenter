using System.Collections.Concurrent;
using System.ComponentModel;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Agent.Host.Services;

/// <summary>
/// AI kotaları. Okumak saniyeler sürdüğü için telefona hep son bilinen yanıt verilir, yenisi arkada okunur;
/// telefon sormadıkça hiçbir araç çalıştırılmaz.
/// </summary>
public sealed class QuotaService(IReadOnlyList<IQuotaSource>? sources = null, TimeProvider? clock = null, Func<IReadOnlyList<string>>? order = null) : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(5), AtMostEvery = TimeSpan.FromSeconds(30);

    private sealed class Entry { public QuotaProvider? Last; public long? ReadAt; public bool Busy; }

    private readonly IReadOnlyList<IQuotaSource> _sources = sources ?? [new ClaudeQuota(), new CodexQuota(), new AntigravityQuota()];
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Entry> _entries = new();
    private readonly SemaphoreSlim _one = new(1, 1);   // araçlar sırayla çalışır; PC'yi birden yormasın
    private readonly CancellationTokenSource _cts = new();

    /// <summary>Bu PC'deki Claude Code; oturum açma penceresini başlatmak için.</summary>
    public static string? ClaudeCli() => ClaudeQuota.Find();

    public QuotaState State(QuotaGet r)
    {
        var first = order?.Invoke() ?? [];
        var wanted = _sources.Where(s => string.IsNullOrEmpty(r.Provider) || s.Id == r.Provider)
            .OrderBy(s => { var i = first.ToList().IndexOf(s.Id); return i < 0 ? int.MaxValue : i; }).ToList();
        if (wanted.Count == 0) throw new ProtocolException(ErrorCodes.NotFound, $"bilinmeyen sağlayıcı: {r.Provider}");
        return new QuotaState([.. wanted.Select(s => Read(s, r.Refresh))]);
    }

    private QuotaProvider Read(IQuotaSource s, bool refresh)
    {
        var e = _entries.GetOrAdd(s.Id, _ => new Entry());
        lock (e)
        {
            var due = e.ReadAt is not { } at || _clock.GetElapsedTime(at) >= (refresh ? AtMostEvery : Every);
            if (due && !e.Busy) { e.Busy = true; _ = Task.Run(() => RefreshAsync(s, e)); }
            return e.Last ?? new QuotaProvider(s.Id, s.Name, "loading", []);
        }
    }

    private async Task RefreshAsync(IQuotaSource s, Entry e)
    {
        QuotaProvider? got = null;
        try
        {
            await _one.WaitAsync(_cts.Token);
            try { got = await s.ReadAsync(_cts.Token); } finally { _one.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or TimeoutException or Win32Exception or InvalidOperationException) { got = new(s.Id, s.Name, "error", [], $"{s.Name} okunamadı."); }
        lock (e)
        {
            // Geçici hata son bilinen değerleri silmesin; yanlarında nedeni görünür.
            if (got is { Status: "error" } && e.Last is { Limits.Count: > 0 } last) got = last with { Message = got.Message };
            if (got is not null) e.Last = got;
            e.ReadAt = _clock.GetTimestamp();
            e.Busy = false;
        }
    }

    public void Dispose() => _cts.Cancel();
}
