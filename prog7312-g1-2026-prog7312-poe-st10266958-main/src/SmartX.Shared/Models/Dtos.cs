namespace SmartX.Shared.Models;

// Request DTOs 

public record RegisterSensorRequest(string MacAddress, string Location, SensorCategory Category);

public record IngestBatchRequest(string SensorId, double[] Values, TelemetryUnit Unit);

public record ReportIssueRequest(string SensorId, string Note, IssueSeverity Severity);

public record ValidateDeploymentRequest(DeploymentNode Root);

// Response DTOs 

public record SensorHistoryResponse(
    string SensorId,
    List<SensorReading> RecentReadings,
    int RawBatchCount,
    int RawBatchTotalSamples,
    bool IsAnomalous,
    double LastZScore
);

public record AggregateResponse(
    string SensorAId,
    string SensorBId,
    double CombinedLoad,
    double Delta,
    bool SensorAExceedsSensorB
);

public record EngagementSummary(
    int TotalSensors,
    int ActiveStreakTicks,
    string StreakBadge,
    int AnomalyCount24h,
    double SystemHealthPercent,
    List<IssueReport> RecentIssues
);
