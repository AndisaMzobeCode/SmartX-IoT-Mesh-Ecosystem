using SmartX.Shared.Collections;
using SmartX.Shared.Models;

namespace SmartX.Api.Services;

public record QueuedPacket(long Seq, DevicePacket Packet, DateTimeOffset EnqueuedAt, bool IsPriority);

public class TelemetryPipeline
{
    // Protects the API from flooding
    public const int MaxStandardDepth = 5000;
    private const int RecentKept = 40;
    private const int RecentPriorityKept = 8;

    private readonly Queue<QueuedPacket> _standard = new();
    private readonly BinaryHeapPriorityQueue<QueuedPacket> _priority = new();
    private readonly List<ProcessedPacket> _recent = new();
    
    // Separate tracking for priority packets so they aren't crowded out in the main recent list
    private readonly List<ProcessedPacket> _recentPriority = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly object _gate = new();

    private long _enqueueSeq;
    private long _processSeq;
    private long _priorityProcessed;
    private long _standardProcessed;
    private long _rejected;

    public EnqueueResponse Enqueue(DevicePacket packet, SensorCategory category)
    {
        var critical = AlertRules.IsCritical(category, packet.Value);
        long seq;

        lock (_gate)
        {
            if (!critical && _standard.Count >= MaxStandardDepth)
            {
                _rejected++;
                return new EnqueueResponse(false, "standard", 0, "Standard queue is full, retry shortly.");
            }

            seq = ++_enqueueSeq;
            var item = new QueuedPacket(seq, packet, DateTimeOffset.UtcNow, critical);

            if (critical)
            {
                _priority.Enqueue(item, priority: 0);
            }
            else
            {
                _standard.Enqueue(item);
            }
        }

        _signal.Release();
        return new EnqueueResponse(true, critical ? "priority" : "standard", seq);
    }

    // Always checks the priority lane first before falling back to standard FIFO
    public bool TryDequeue(out QueuedPacket? item)
    {
        lock (_gate)
        {
            if (_priority.TryDequeue(out var urgent))
            {
                item = urgent;
                return true;
            }

            if (_standard.Count > 0)
            {
                item = _standard.Dequeue();
                return true;
            }
        }

        item = null;
        return false;
    }

    public Task WaitForWorkAsync(CancellationToken ct) => _signal.WaitAsync(ct);

    public void RecordProcessed(QueuedPacket item, DateTimeOffset processedAt)
    {
        lock (_gate)
        {
            _processSeq++;
            if (item.IsPriority) _priorityProcessed++; else _standardProcessed++;

            var entry = new ProcessedPacket(
                item.Seq,
                _processSeq,
                item.IsPriority ? "priority" : "standard",
                item.Packet.MacAddress,
                item.Packet.Value,
                Math.Round((processedAt - item.EnqueuedAt).TotalMilliseconds, 1));

            _recent.Add(entry);
            if (_recent.Count > RecentKept) _recent.RemoveAt(0);

            if (item.IsPriority)
            {
                _recentPriority.Add(entry);
                if (_recentPriority.Count > RecentPriorityKept) _recentPriority.RemoveAt(0);
            }
        }
    }

    public PipelineStats GetStats(AlertTracker alerts)
    {
        lock (_gate)
        {
            return new PipelineStats(
                StandardDepth: _standard.Count,
                PriorityDepth: _priority.Count,
                TotalEnqueued: _enqueueSeq,
                TotalProcessed: _processSeq,
                PriorityProcessed: _priorityProcessed,
                StandardProcessed: _standardProcessed,
                Rejected: _rejected,
                DuplicateAlertsSuppressed: alerts.DuplicatesSuppressed,
                ActiveFaultCount: alerts.ActiveCount,
                RecentProcessed: _recent.AsEnumerable().Reverse().ToList(),
                RecentPriority: _recentPriority.AsEnumerable().Reverse().ToList());
        }
    }
}