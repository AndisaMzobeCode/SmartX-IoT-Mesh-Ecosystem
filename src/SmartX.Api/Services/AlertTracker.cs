using SmartX.Shared.Models;

namespace SmartX.Api.Services;


// Keeps track of faults that are currently active.
// Each fault is identified by its device and type. HashSet.Add returns
// false if that fault is already being tracked, which stops the system
// from creating the same alert for every packet while the problem continues.

public class AlertTracker
{
    private const int MaxHistory = 200;

    private readonly HashSet<string> _activeKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AlertEvent> _activeDetails = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<AlertEvent> _history = new();
    private readonly object _gate = new();
    private readonly PatternEngine _patterns;
    private long _duplicatesSuppressed;

    public AlertTracker(PatternEngine patterns)
    {
        _patterns = patterns;
    }

    public static string KeyFor(string mac, AlertKind kind) => $"{mac}|{kind}";

    // true = brand new alert, false = we already knew about it (duplicate dropped)
    public bool Raise(DeviceState device, AlertKind kind, AlertSeverity severity, string message)
    {
        var key = KeyFor(device.MacAddress, kind);

        lock (_gate)
        {
            if (!_activeKeys.Add(key))
            {
                _duplicatesSuppressed++;
                return false;
            }

            var alert = new AlertEvent
            {
                Key = key,
                SensorId = device.SensorId,
                MacAddress = device.MacAddress,
                Location = device.Location,
                Kind = kind,
                Severity = severity,
                Message = message
            };

            _activeDetails[key] = alert;
            _history.Add(alert);
            if (_history.Count > MaxHistory) _history.RemoveAt(0);

            // new alert = something for the suggestion engine to learn from
            _patterns.RecordAlert(device.MacAddress, kind, alert.RaisedAt);
            return true;
        }
    }

    public bool Resolve(string mac, AlertKind kind)
    {
        var key = KeyFor(mac, kind);
        lock (_gate)
        {
            if (!_activeKeys.Remove(key)) return false;

            if (_activeDetails.Remove(key, out var alert))
            {
                alert.ResolvedAt = DateTimeOffset.UtcNow;
            }

            _patterns.RecordAlertResolved(mac, kind);
            return true;
        }
    }

    public bool IsActive(string mac, AlertKind kind)
    {
        lock (_gate) { return _activeKeys.Contains(KeyFor(mac, kind)); }
    }

    public List<AlertEvent> GetActive()
    {
        lock (_gate)
        {
            return _activeDetails.Values
                .OrderByDescending(a => a.Severity)
                .ThenByDescending(a => a.RaisedAt)
                .ToList();
        }
    }

    public List<AlertEvent> GetRecent(int take = 15)
    {
        lock (_gate) { return _history.AsEnumerable().Reverse().Take(take).ToList(); }
    }

    // worst alert level + count per device, used for the filter and the badges
    public Dictionary<string, (AlertSeverity Worst, int Count)> SummaryByMac()
    {
        lock (_gate)
        {
            var result = new Dictionary<string, (AlertSeverity, int)>(StringComparer.OrdinalIgnoreCase);
            foreach (var alert in _activeDetails.Values)
            {
                // missing entry gives (Info, 0) which works as a starting point
                result.TryGetValue(alert.MacAddress, out var current);
                var worst = alert.Severity > current.Item1 ? alert.Severity : current.Item1;
                result[alert.MacAddress] = (worst, current.Item2 + 1);
            }
            return result;
        }
    }

    public int ActiveCount
    {
        get { lock (_gate) { return _activeKeys.Count; } }
    }

    public long DuplicatesSuppressed
    {
        get { lock (_gate) { return _duplicatesSuppressed; } }
    }
}
