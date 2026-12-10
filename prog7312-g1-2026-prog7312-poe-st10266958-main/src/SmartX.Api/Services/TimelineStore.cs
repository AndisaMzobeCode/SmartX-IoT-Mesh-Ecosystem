using SmartX.Shared.Models;

namespace SmartX.Api.Services;

// history of readings per sensor kept in time order using a SortedDictionary
// (key = timestamp). devices can send late / out of order packets, and the
// SortedDictionary slots them into the right place by itself so the graph
// on the frontend is always in order without us sorting on every request
public class TimelineStore
{
    private const int MaxPointsPerSensor = 500;

    private readonly Dictionary<string, SortedDictionary<DateTimeOffset, double>> _timelines = new();
    private readonly object _gate = new();

    public void Add(string sensorId, DateTimeOffset timestamp, double value)
    {
        lock (_gate)
        {
            if (!_timelines.TryGetValue(sensorId, out var timeline))
            {
                timeline = new SortedDictionary<DateTimeOffset, double>();
                _timelines[sensorId] = timeline;
            }

            // the timestamp is the key so it has to be unique. two packets with
            // the exact same tick just get nudged by one tick
            while (!timeline.TryAdd(timestamp, value))
            {
                timestamp = timestamp.AddTicks(1);
            }

            if (timeline.Count > MaxPointsPerSensor)
            {
                // first key is the oldest because the dictionary is sorted
                timeline.Remove(timeline.Keys.First());
            }
        }
    }

    // most recent `take` points, oldest first
    public List<TimelinePoint> Get(string sensorId, int take = 100)
    {
        lock (_gate)
        {
            if (!_timelines.TryGetValue(sensorId, out var timeline)) return new List<TimelinePoint>();

            return timeline
                .Skip(Math.Max(0, timeline.Count - take))
                .Select(kv => new TimelinePoint(kv.Key, kv.Value))
                .ToList();
        }
    }
}
