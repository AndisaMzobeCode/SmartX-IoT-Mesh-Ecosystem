using System.Text.Json.Serialization;

namespace SmartX.Shared.Models;

// everything the Part 2 real-time command stream sends over the wire.
// the new enums use the string converter so they are readable in curl/JSON
// (e.g. "PumpOn" instead of 0)

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CommandType
{
    PumpOn,
    PumpOff,
    RelayOn,
    RelayOff,
    RelayToggle,
    ValveOpen,
    ValveClose,
    ShutdownAllValves
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AlertSeverity
{
    Info,
    Warning,
    Critical
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AlertKind
{
    MoistureCritical,
    PowerSpike,
    OutOfRange,
    Anomaly,
    Disconnected
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SuggestionKind
{
    LearnedPattern,
    PredictedBreach,
    ActiveFault,
    Connectivity
}

// ---------- packets coming from devices ----------

// what an ESP32 (or the device simulator) POSTs. we identify the device by MAC
// and timestamp is optional - if the device has no clock we use server time
public record DevicePacket(
    string MacAddress,
    string MetricName,
    double Value,
    TelemetryUnit Unit = TelemetryUnit.None,
    DateTimeOffset? Timestamp = null);

public record EnqueueResponse(bool Queued, string Lane, long EnqueueSeq, string? Reason = null);

// ---------- alerts ----------

public class AlertEvent
{
    public required string Key { get; init; }
    public required string SensorId { get; init; }
    public required string MacAddress { get; init; }
    public required string Location { get; init; }
    public required AlertKind Kind { get; init; }
    public required AlertSeverity Severity { get; init; }
    public required string Message { get; init; }
    public DateTimeOffset RaisedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }
}

// ---------- commands ----------

// one actuator flipping from one state to another
public record ActuatorChange(string MacAddress, string SensorId, bool Previous, bool Current);

public class DeviceCommand
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public CommandType Type { get; init; }
    public string? TargetMac { get; init; }
    public string Description { get; init; } = "";
    public string Source { get; init; } = "Manual";
    public DateTimeOffset IssuedAt { get; init; } = DateTimeOffset.UtcNow;
    public List<ActuatorChange> Changes { get; init; } = new();
    public bool Undone { get; set; }
}

public record IssueCommandRequest(CommandType Type, string? MacAddress, bool FromSuggestion = false);

public record CommandResult(bool Success, string Message, DeviceCommand? Command);

// UndoStack is top-first (next thing Undo will revert), Log is newest-first
public record CommandHistoryResponse(List<DeviceCommand> UndoStack, List<DeviceCommand> Log);

// ---------- devices ----------

public record DeviceView(
    string SensorId,
    string MacAddress,
    string Location,
    SensorCategory Category,
    bool Online,
    DateTimeOffset? LastSeen,
    double? LastValue,
    bool ActuatorOn,
    AlertSeverity? AlertLevel,
    int ActiveAlertCount,
    bool Suggested);

public record DeviceStateResponse(string MacAddress, bool ActuatorOn);

// ---------- pipeline monitoring ----------

public record ProcessedPacket(long EnqueueSeq, long ProcessSeq, string Lane, string MacAddress, double Value, double LatencyMs);

public record PipelineStats(
    int StandardDepth,
    int PriorityDepth,
    long TotalEnqueued,
    long TotalProcessed,
    long PriorityProcessed,
    long StandardProcessed,
    long Rejected,
    long DuplicateAlertsSuppressed,
    int ActiveFaultCount,
    List<ProcessedPacket> RecentProcessed,
    List<ProcessedPacket> RecentPriority);

public record TimelinePoint(DateTimeOffset Timestamp, double Value);

public record TimelineResponse(string SensorId, List<TimelinePoint> Points);

// ---------- suggestion engine ----------

public class Suggestion
{
    public required string Id { get; init; }
    public required SuggestionKind Kind { get; init; }
    public required string Title { get; init; }
    public required string Reason { get; init; }

    // device to highlight on the dashboard
    public string? TargetMac { get; init; }

    // optional one click command
    public CommandType? Command { get; init; }
    public string? CommandMac { get; init; }

    // optional text to drop into the search box
    public string? SearchTerm { get; init; }

    public double Confidence { get; init; }
    public double Score { get; init; }
}

public record InsightsResponse(List<Suggestion> Suggestions, int LearnedPatternCount, int ObservedActionCount);

public record SearchLogRequest(string Term);

// ---------- one call for the whole dashboard ----------

public record StreamSnapshot(
    List<DeviceView> Devices,
    List<DeviceView> Actuators,
    List<AlertEvent> ActiveAlerts,
    List<AlertEvent> RecentAlerts,
    PipelineStats Stats,
    CommandHistoryResponse Commands,
    InsightsResponse Insights,
    DateTimeOffset ServerTime);
