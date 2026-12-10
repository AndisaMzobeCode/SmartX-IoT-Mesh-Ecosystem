using SmartX.Shared.Collections;
using SmartX.Shared.Models;

namespace SmartX.Api.Services;

// main in-memory store for all the telemetry data.
// raw batches come in as a jagged array per sensor (double[][]) since each
// publish cycle can send a different amount of readings, then gets flattened
// into a RollingWindow so the dashboard/anomaly check can loop through it easily
public class TelemetryStore
{
    private readonly Dictionary<string, double[][]> _rawBatches = new();
    private readonly Dictionary<string, RollingWindow<SensorReading>> _rollingHistory = new();
    private readonly List<IssueReport> _issues = new();
    private readonly object _gate = new();

    private const int WindowSize = 50;
    private const double AnomalyZScoreThreshold = 2.5;

    public void IngestBatch(string sensorId, double[] batch)
    {
        if (batch.Length == 0) return;

        lock (_gate)
        {
            
            _rawBatches.TryGetValue(sensorId, out var existing);
            existing ??= Array.Empty<double[]>();

            var grown = new double[existing.Length + 1][];
            Array.Copy(existing, grown, existing.Length);
            grown[^1] = batch; 
            _rawBatches[sensorId] = grown;

            // --- 2. Transfer into the optimised rolling collection ---
            if (!_rollingHistory.TryGetValue(sensorId, out var window))
            {
                window = new RollingWindow<SensorReading>(WindowSize);
                _rollingHistory[sensorId] = window;
            }

            foreach (var value in batch)
            {
                window.Add(new SensorReading(sensorId, value));
            }
        }
    }

    public double[][] GetRawBatches(string sensorId)
    {
        lock (_gate)
        {
            return _rawBatches.TryGetValue(sensorId, out var b) ? b : Array.Empty<double[]>();
        }
    }

    public List<SensorReading> GetRecentReadings(string sensorId)
    {
        lock (_gate)
        {
            return _rollingHistory.TryGetValue(sensorId, out var w) ? w.Snapshot().ToList() : new List<SensorReading>();
        }
    }

    public SensorReading? GetLatest(string sensorId)
    {
        lock (_gate)
        {
            return _rollingHistory.TryGetValue(sensorId, out var w) ? w.Last : null;
        }
    }

    public IEnumerable<string> KnownSensorIds
    {
        get { lock (_gate) { return _rollingHistory.Keys.ToList(); } }
    }

    
    // Simple rolling z-score anomaly check: flags a spike/disconnect
    // when the latest reading sits more than AnomalyZScoreThreshold
    // standard deviations from the window mean.
    
    public (bool isAnomalous, double zScore) DetectAnomaly(string sensorId)
    {
        lock (_gate)
        {
            if (!_rollingHistory.TryGetValue(sensorId, out var window) || window.Count < 5)
            {
                return (false, 0);
            }

            var values = window.Snapshot().Select(r => r.Value).ToList();
            var mean = values.Average();
            var variance = values.Sum(v => Math.Pow(v - mean, 2)) / values.Count;
            var stdDev = Math.Sqrt(variance);

            if (stdDev < 1e-6) return (false, 0);

            var last = values[^1];
            var z = (last - mean) / stdDev;
            return (Math.Abs(z) >= AnomalyZScoreThreshold, z);
        }
    }

    public void AddIssue(IssueReport issue)
    {
        lock (_gate)
        {
            _issues.Add(issue); 
        }
    }

    public List<IssueReport> GetIssues(int take = 20)
    {
        lock (_gate)
        {
            return _issues.OrderByDescending(i => i.ReportedAt).Take(take).ToList();
        }
    }

    public int TotalIssueCount
    {
        get { lock (_gate) { return _issues.Count; } }
    }
}
