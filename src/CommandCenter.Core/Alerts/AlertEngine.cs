using CommandCenter.Core.Protocol;

namespace CommandCenter.Core.Alerts;

public abstract record AlertEvent;
public sealed record AlertRaisedEvent(AlertRaised Alert) : AlertEvent;
public sealed record AlertClearedEvent(AlertCleared Alert) : AlertEvent;

/// <summary>
/// PC tarafında eşik değerlendirme: <c>for_ms</c> süresince koşul sağlanmalı, <c>clear_below</c> ile histerezis.
/// '&lt;' türü kurallarda <c>clear_below</c> "temizleme eşiği" olarak yorumlanır (değer bunun üstüne çıkınca kapanır).
/// </summary>
public sealed class AlertEngine
{
    private sealed class State
    {
        public DateTimeOffset? PendingSince;
        public DateTimeOffset? ActiveSince;
        public AlertRaised? Raised;
    }

    private readonly Lock _gate = new();
    private Dictionary<string, AlertRule> _rules = [];
    private readonly Dictionary<string, State> _state = [];

    public AlertEngine(IEnumerable<AlertRule> rules) => SetRules(rules);

    public IReadOnlyList<AlertRule> Rules { get { lock (_gate) return _rules.Values.ToList(); } }

    public void SetRules(IEnumerable<AlertRule> rules)
    {
        lock (_gate)
        {
            _rules = rules.ToDictionary(r => r.RuleId);
            foreach (var k in _state.Keys.Except(_rules.Keys).ToList()) _state.Remove(k);
        }
    }

    public IReadOnlyList<AlertRaised> Active
    {
        get { lock (_gate) return _state.Values.Where(s => s.Raised is not null).Select(s => s.Raised!).ToList(); }
    }

    public static void Validate(AlertRule r)
    {
        if (string.IsNullOrWhiteSpace(r.RuleId) || r.RuleId.Length > 32) throw new ProtocolException(ErrorCodes.BadRequest, "rule_id geçersiz");
        if (r.Op is not (">" or ">=" or "<" or "<=")) throw new ProtocolException(ErrorCodes.BadRequest, "op geçersiz");
        if (r.Severity is not ("warn" or "critical")) throw new ProtocolException(ErrorCodes.BadRequest, "severity geçersiz");
        if (r.ForMs < 0 || r.ForMs > 3_600_000) throw new ProtocolException(ErrorCodes.BadRequest, "for_ms geçersiz");
        if (!MetricPaths.IsValid(r.Metric)) throw new ProtocolException(ErrorCodes.BadRequest, "metric geçersiz");
    }

    public IReadOnlyList<AlertEvent> Evaluate(IReadOnlyDictionary<string, double?> metrics, DateTimeOffset now)
    {
        var events = new List<AlertEvent>();
        lock (_gate)
        {
            foreach (var rule in _rules.Values)
            {
                if (!_state.TryGetValue(rule.RuleId, out var st)) _state[rule.RuleId] = st = new State();
                metrics.TryGetValue(rule.Metric, out var value);

                if (!rule.Enabled || value is null)
                {
                    // Değer okunamıyorsa aktif uyarı korunur, bekleyen sayaç sıfırlanır.
                    st.PendingSince = null;
                    if (!rule.Enabled && st.Raised is not null) events.Add(Clear(st, value, now, rule));
                    continue;
                }

                var v = value.Value;
                if (st.Raised is null)
                {
                    if (Matches(rule, v))
                    {
                        st.PendingSince ??= now;
                        if ((now - st.PendingSince.Value).TotalMilliseconds >= rule.ForMs)
                        {
                            st.ActiveSince = now;
                            st.Raised = new AlertRaised(rule.RuleId, rule.Metric, Math.Round(v, 1), rule.Value,
                                rule.Severity, st.PendingSince.Value.ToUnixTimeMilliseconds());
                            events.Add(new AlertRaisedEvent(st.Raised));
                        }
                    }
                    else st.PendingSince = null;
                }
                else if (Cleared(rule, v))
                {
                    events.Add(Clear(st, v, now, rule));
                }
            }
        }
        return events;
    }

    private static AlertClearedEvent Clear(State st, double? v, DateTimeOffset now, AlertRule rule)
    {
        var duration = (long)(now - (st.ActiveSince ?? now)).TotalMilliseconds;
        st.Raised = null; st.ActiveSince = null; st.PendingSince = null;
        return new AlertClearedEvent(new AlertCleared(rule.RuleId, v is null ? null : Math.Round(v.Value, 1), duration));
    }

    private static bool Matches(AlertRule r, double v) => r.Op switch
    {
        ">" => v > r.Value,
        ">=" => v >= r.Value,
        "<" => v < r.Value,
        "<=" => v <= r.Value,
        _ => false,
    };

    private static bool Cleared(AlertRule r, double v)
    {
        var limit = r.ClearBelow ?? r.Value;
        return r.Op is ">" or ">=" ? v < limit || (r.ClearBelow is null && !Matches(r, v))
                                   : v > limit || (r.ClearBelow is null && !Matches(r, v));
    }
}

/// <summary>Telemetri karesini "cpu.temp", "gpu[gpu0].temp", "disk[C:].used_pct" biçimli yollara düzleştirir.</summary>
public static class MetricPaths
{
    private static readonly HashSet<string> Groups = ["cpu", "gpu", "ram", "disk", "net"];

    public static bool IsValid(string path)
    {
        var dot = path.LastIndexOf('.');
        if (dot <= 0 || dot == path.Length - 1) return false;
        var head = path[..dot];
        var bracket = head.IndexOf('[');
        var group = bracket < 0 ? head : head[..bracket];
        if (bracket >= 0 && !head.EndsWith(']')) return false;
        return Groups.Contains(group) && path[(dot + 1)..].All(c => char.IsAsciiLetterLower(c) || c == '_');
    }

    public static Dictionary<string, double?> Flatten(TelemetryFrame f)
    {
        var m = new Dictionary<string, double?>();
        if (f.Cpu is { } c)
        {
            m["cpu.load"] = c.Load; m["cpu.temp"] = c.Temp; m["cpu.clock_mhz"] = c.ClockMhz; m["cpu.power_w"] = c.PowerW;
        }
        if (f.Ram is { } r)
        {
            m["ram.used_mb"] = r.UsedMb; m["ram.total_mb"] = r.TotalMb;
            m["ram.used_pct"] = r.UsedMb is { } u && r.TotalMb is > 0 ? u / r.TotalMb.Value * 100 : null;
        }
        if (f.Gpu is { Count: > 0 } gpus)
        {
            foreach (var g in gpus) AddGpu(m, $"gpu[{g.Id}]", g);
            // "gpu.x" kısayolu: değerin en yüksek olduğu GPU (çoklu GPU'da en kötü durum).
            foreach (var key in new[] { "load", "temp", "vram_used_pct", "power_w" })
                m[$"gpu.{key}"] = gpus.Select(g => Get(m, $"gpu[{g.Id}].{key}")).Where(x => x is not null).DefaultIfEmpty(null).Max();
        }
        foreach (var d in f.Disk ?? [])
        {
            m[$"disk[{d.Id}].used_pct"] = d.UsedPct; m[$"disk[{d.Id}].temp"] = d.Temp;
            m[$"disk[{d.Id}].read_bps"] = d.ReadBps; m[$"disk[{d.Id}].write_bps"] = d.WriteBps;
        }
        if (f.Disk is { Count: > 0 } disks)
            m["disk.temp"] = disks.Select(d => d.Temp).Where(x => x is not null).DefaultIfEmpty(null).Max();
        foreach (var n in f.Net ?? [])
        {
            m[$"net[{n.Id}].rx_bps"] = n.RxBps; m[$"net[{n.Id}].tx_bps"] = n.TxBps;
        }
        return m;
    }

    private static void AddGpu(Dictionary<string, double?> m, string p, GpuMetrics g)
    {
        m[$"{p}.load"] = g.Load; m[$"{p}.temp"] = g.Temp; m[$"{p}.power_w"] = g.PowerW; m[$"{p}.fan_pct"] = g.FanPct;
        m[$"{p}.vram_used_mb"] = g.VramUsedMb;
        m[$"{p}.vram_used_pct"] = g.VramUsedMb is { } u && g.VramTotalMb is > 0 ? u / g.VramTotalMb.Value * 100 : null;
    }

    private static double? Get(Dictionary<string, double?> m, string k) => m.GetValueOrDefault(k);
}
