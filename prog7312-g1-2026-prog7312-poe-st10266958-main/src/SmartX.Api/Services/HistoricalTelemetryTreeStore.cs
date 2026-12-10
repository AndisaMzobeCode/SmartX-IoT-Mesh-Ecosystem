using SmartX.Shared.Collections;
using SmartX.Shared.Models;

namespace SmartX.Api.Services;

public class HistoricalTelemetryTreeStore
{
    private readonly Dictionary<string, AvlTelemetryTree> _trees = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public void Record(string sensorId, DateTimeOffset timestamp, double value, TelemetryUnit unit = TelemetryUnit.None)
    {
        lock (_gate)
        {
            if (!_trees.TryGetValue(sensorId, out var tree))
            {
                tree = new AvlTelemetryTree();
                _trees[sensorId] = tree;
            }

            // SensorReading constructor: (string sensorId, double value, DateTimeOffset? timestamp = null)
            tree.Insert(timestamp, new SensorReading(sensorId, value, timestamp));
        }
    }

    public HistoricalRangeResponse Query(string sensorId, string macAddress, DateTimeOffset from, DateTimeOffset to)
    {
        lock (_gate)
        {
            if (!_trees.TryGetValue(sensorId, out var tree))
            {
                return new HistoricalRangeResponse(sensorId, macAddress, from, to, 0, 0, 0, new());
            }

            var points = tree.QueryRange(from, to);
            return new HistoricalRangeResponse(
                SensorId: sensorId,
                MacAddress: macAddress,
                FromUtc: from,
                ToUtc: to,
                TotalTreeNodes: tree.Count,
                TreeHeight: tree.Height,
                AvlRotations: tree.RotationCount,
                Points: points);
        }
    }

    public void SeedHistoryIfEmpty(SensorProfile profile)
    {
        lock (_gate)
        {
            if (_trees.TryGetValue(profile.Id, out var existing) && existing.Count > 0) return;

            var tree = new AvlTelemetryTree();
            var rng = new Random(profile.MacAddress.GetHashCode());
            var now = DateTimeOffset.UtcNow;
            var start = now.AddHours(-6);

            // Seed 360 historical readings (1 per minute over the past 6 hours)
            for (var i = 0; i < 360; i++)
            {
                var ts = start.AddMinutes(i);
                var val = profile.Category switch
                {
                    SensorCategory.Environmental => Math.Round(52 + Math.Sin(i / 25.0) * 14 + (rng.NextDouble() - 0.5) * 3, 2),
                    SensorCategory.PowerConsumption => Math.Round(410 + Math.Cos(i / 18.0) * 85 + (rng.NextDouble() - 0.5) * 20, 1),
                    SensorCategory.Actuator => i % 45 < 12 ? 1.0 : 0.0,
                    _ => 0.0
                };

                tree.Insert(ts, new SensorReading(profile.Id, val, ts));
            }

            _trees[profile.Id] = tree;
        }
    }
}