using SmartX.Shared.Models;

namespace SmartX.Api.Services;

// what happens to ONE packet once it comes off the queue
public class PacketProcessor
{
    private readonly DeviceRegistry _devices;
    private readonly TelemetryStore _store;
    private readonly TimelineStore _timeline;
    private readonly HistoricalTelemetryTreeStore _historyTrees;
    private readonly AlertTracker _alerts;
    private readonly TelemetryPipeline _pipeline;
    private readonly ILogger<PacketProcessor> _logger;

    public PacketProcessor(
        DeviceRegistry devices,
        TelemetryStore store,
        TimelineStore timeline,
        HistoricalTelemetryTreeStore historyTrees,
        AlertTracker alerts,
        TelemetryPipeline pipeline,
        ILogger<PacketProcessor> logger)
    {
        _devices = devices;
        _store = store;
        _timeline = timeline;
        _historyTrees = historyTrees;
        _alerts = alerts;
        _pipeline = pipeline;
        _logger = logger;
    }

    public void Process(QueuedPacket item)
    {
        var now = DateTimeOffset.UtcNow;
        var packet = item.Packet;

        // 1. O(1) dictionary lookup by MAC + update the live state
        var device = _devices.RecordPacket(packet.MacAddress, packet.Value, now);
        if (device is null)
        {
            _logger.LogWarning("Dropped packet from unknown MAC {Mac}", packet.MacAddress);
            return;
        }

        // 2. feed the Part 1 store (rolling window + z-score), sorted timeline, and AVL history tree
        _store.IngestBatch(device.SensorId, new[] { packet.Value });
        _timeline.Add(device.SensorId, packet.Timestamp ?? now, packet.Value);
        _historyTrees.Record(device.SensorId, packet.Timestamp ?? now, packet.Value, packet.Unit);

        // 3. it's talking again, so it can't be disconnected any more
        _alerts.Resolve(device.MacAddress, AlertKind.Disconnected);

        // 4. threshold rules. raise the one that applies, clear the ones that don't
        var hit = AlertRules.Evaluate(device.Category, packet.Value);
        foreach (var kind in AlertRules.ValueKinds)
        {
            if (hit is { } h && h.Kind == kind)
            {
                _alerts.Raise(device, h.Kind, h.Severity, h.Message);
            }
            else
            {
                _alerts.Resolve(device.MacAddress, kind);
            }
        }

        // 5. statistical anomaly (only if no threshold rule already fired, and not for on/off actuators)
        if (hit is null && device.Category != SensorCategory.Actuator)
        {
            var (isAnomalous, z) = _store.DetectAnomaly(device.SensorId);
            if (isAnomalous)
            {
                _alerts.Raise(device, AlertKind.Anomaly, AlertSeverity.Warning, $"Reading is unusual for this sensor (z-score {z:F1}).");
            }
            else
            {
                _alerts.Resolve(device.MacAddress, AlertKind.Anomaly);
            }
        }

        _pipeline.RecordProcessed(item, DateTimeOffset.UtcNow);
    }
}