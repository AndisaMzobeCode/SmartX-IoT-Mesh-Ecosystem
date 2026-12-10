using SmartX.Shared.Models;

namespace SmartX.Api.Services;

public record PatternMatch(string Token, int Count, int Occurrences, double Confidence, string ContextNote = "first-order");

// Learns operator workflows using a hybrid first- and second-order Markov transition table
// weighted by historical resolution effectiveness and exponential recency decay.
public class PatternEngine
{
    private const int AlertWindowSeconds = 120;
    private const int ChainWindowSeconds = 30;
    private const int SearchWindowSeconds = 45;
    private const double HalfLifeMinutes = 30.0;

    public const int MinSupport = 2;

    private sealed class RecentAlert
    {
        public required string Token { get; init; }
        public required DateTimeOffset At { get; init; }
        public bool Resolved { get; set; }
        public HashSet<string> Followed { get; } = new();
        public List<string> ActionsTaken { get; } = new();
    }

    private sealed class TransitionStat
    {
        public int RawCount { get; set; }
        public double WeightedScore { get; set; }
        public int ResolvedOutcomes { get; set; }
        public DateTimeOffset LastUpdated { get; set; }
    }

    private readonly Dictionary<string, Dictionary<string, TransitionStat>> _transitions = new();
    private readonly List<RecentAlert> _recentAlerts = new();
    private readonly Dictionary<string, int> _occurrences = new();
    private (string Token, DateTimeOffset At)? _lastSearch;
    private (string Token, DateTimeOffset At)? _previousEvent;
    private int _observedActions;
    private readonly object _gate = new();

    public static string AlertToken(string mac, AlertKind kind) => $"alert:{mac.ToUpperInvariant()}|{kind}";
    public static string CommandToken(CommandType type, string? mac) => $"cmd:{type}|{mac?.ToUpperInvariant()}";
    public static string SearchToken(string normalizedTerm) => $"search:{normalizedTerm}";
    public static string SequenceToken(string first, string second) => $"seq:{first}>>{second}";

    public static string? NormalizeSearch(string? term)
    {
        var cleaned = term?.Trim().ToLowerInvariant();
        return string.IsNullOrEmpty(cleaned) || cleaned.Length < 2 ? null : cleaned;
    }

    public static bool TryParseCommandToken(string token, out CommandType type, out string? mac)
    {
        type = default;
        mac = null;
        if (!token.StartsWith("cmd:")) return false;

        var parts = token[4..].Split('|');
        if (!Enum.TryParse(parts[0], out type)) return false;

        mac = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
        return true;
    }

    public static bool TryParseAlertToken(string token, out string mac, out AlertKind kind)
    {
        mac = "";
        kind = default;
        if (!token.StartsWith("alert:")) return false;

        var parts = token[6..].Split('|');
        if (parts.Length != 2 || !Enum.TryParse(parts[1], out kind)) return false;

        mac = parts[0];
        return true;
    }

    public void RecordAlert(string mac, AlertKind kind, DateTimeOffset at)
    {
        var token = AlertToken(mac, kind);

        lock (_gate)
        {
            TrimOld(at);

            foreach (var previous in _recentAlerts)
            {
                if (previous.Token != token && (at - previous.At).TotalSeconds <= ChainWindowSeconds && previous.Followed.Add(token))
                {
                    Increment(previous.Token, token, at);
                }
            }

            _occurrences[token] = _occurrences.GetValueOrDefault(token) + 1;
            _recentAlerts.Add(new RecentAlert { Token = token, At = at });
            _previousEvent = (token, at);
        }
    }

    public void RecordAlertResolved(string mac, AlertKind kind)
    {
        var token = AlertToken(mac, kind);
        var now = DateTimeOffset.UtcNow;

        lock (_gate)
        {
            foreach (var alert in _recentAlerts.Where(a => a.Token == token && !a.Resolved))
            {
                alert.Resolved = true;
                // Reward actions that preceded successful fault resolution
                foreach (var action in alert.ActionsTaken)
                {
                    if (_transitions.TryGetValue(alert.Token, out var row) && row.TryGetValue(action, out var stat))
                    {
                        stat.ResolvedOutcomes++;
                        stat.WeightedScore += 0.5;
                        stat.LastUpdated = now;
                    }
                }
            }
        }
    }

    public void RecordCommand(CommandType type, string? mac, DateTimeOffset at)
        => RecordAction(CommandToken(type, mac), at, isSearch: false);

    public void RecordSearch(string? term, DateTimeOffset at)
    {
        var normalized = NormalizeSearch(term);
        if (normalized is null) return;
        RecordAction(SearchToken(normalized), at, isSearch: true);
    }

    private void RecordAction(string actionToken, DateTimeOffset at, bool isSearch)
    {
        lock (_gate)
        {
            TrimOld(at);
            _observedActions++;

            foreach (var alert in _recentAlerts.Where(a => !a.Resolved))
            {
                if (alert.Followed.Add(actionToken))
                {
                    Increment(alert.Token, actionToken, at);
                    alert.ActionsTaken.Add(actionToken);
                }

                // Second-order bigram context: (alert + search) -> command
                if (!isSearch && _lastSearch is { } search && (at - search.At).TotalSeconds <= SearchWindowSeconds)
                {
                    var seq = SequenceToken(alert.Token, search.Token);
                    _occurrences[seq] = _occurrences.GetValueOrDefault(seq) + 1;
                    Increment(seq, actionToken, at);
                }
            }

            if (!isSearch && _lastSearch is { } s && (at - s.At).TotalSeconds <= SearchWindowSeconds)
            {
                Increment(s.Token, actionToken, at);
            }

            if (_previousEvent is { } prev && (at - prev.At).TotalSeconds <= SearchWindowSeconds && prev.Token != actionToken)
            {
                var bigram = SequenceToken(prev.Token, actionToken);
                _occurrences[bigram] = _occurrences.GetValueOrDefault(bigram) + 1;
            }

            if (isSearch)
            {
                _occurrences[actionToken] = _occurrences.GetValueOrDefault(actionToken) + 1;
                _lastSearch = (actionToken, at);
            }

            _previousEvent = (actionToken, at);
        }
    }

    public List<PatternMatch> Predict(string contextToken)
    {
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            if (!_transitions.TryGetValue(contextToken, out var row)) return new List<PatternMatch>();

            var occurrences = Math.Max(_occurrences.GetValueOrDefault(contextToken), 1);
            var isSecondOrder = contextToken.StartsWith("seq:");

            return row
                .Where(kv => kv.Value.RawCount >= MinSupport)
                .Select(kv =>
                {
                    var stat = kv.Value;
                    var ageMinutes = Math.Max(0, (now - stat.LastUpdated).TotalMinutes);
                    var decay = Math.Pow(0.5, ageMinutes / HalfLifeMinutes);
                    var resolutionBonus = stat.RawCount > 0 ? 1.0 + 0.25 * ((double)stat.ResolvedOutcomes / stat.RawCount) : 1.0;
                    var effectiveConfidence = Math.Min(1.0, ((double)stat.RawCount / occurrences) * resolutionBonus * (0.75 + 0.25 * decay));
                    var note = isSecondOrder
                        ? $"2-step sequence, cured {stat.ResolvedOutcomes}/{stat.RawCount}"
                        : $"cured {stat.ResolvedOutcomes}/{stat.RawCount} faults";
                    return new PatternMatch(kv.Key, stat.RawCount, occurrences, effectiveConfidence, note);
                })
                .OrderByDescending(m => m.Confidence)
                .ThenByDescending(m => m.Count)
                .ThenBy(m => m.Token, StringComparer.Ordinal)
                .ToList();
        }
    }

    public int LearnedPatternCount
    {
        get { lock (_gate) { return _transitions.Values.Sum(row => row.Values.Count(c => c.RawCount >= MinSupport)); } }
    }

    public int ObservedActionCount
    {
        get { lock (_gate) { return _observedActions; } }
    }

    private void Increment(string from, string to, DateTimeOffset at)
    {
        if (!_transitions.TryGetValue(from, out var row))
        {
            row = new Dictionary<string, TransitionStat>();
            _transitions[from] = row;
        }

        if (!row.TryGetValue(to, out var stat))
        {
            stat = new TransitionStat { LastUpdated = at };
            row[to] = stat;
        }

        stat.RawCount++;
        stat.WeightedScore += 1.0;
        stat.LastUpdated = at;
    }

    private void TrimOld(DateTimeOffset now)
    {
        _recentAlerts.RemoveAll(a => (now - a.At).TotalSeconds > AlertWindowSeconds);
    }
}