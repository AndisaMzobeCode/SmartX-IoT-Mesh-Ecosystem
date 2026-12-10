using SmartX.Shared.Models;

namespace SmartX.Api.Services;

// what the operator typed / picked in the filter bar.
// AlertState: all | any | none | critical | warning | offline
public record DeviceFilter(string? Query, string? Category, string? AlertState);

// puts everything the dashboard needs into ONE response so the page can
// poll a single endpoint every 1.5s instead of firing 6 requests
public class StreamSnapshotBuilder
{
    private readonly DeviceRegistry _devices;
    private readonly AlertTracker _alerts;
    private readonly TelemetryPipeline _pipeline;
    private readonly CommandService _commands;
    private readonly InsightsService _insights;

    public StreamSnapshotBuilder(
        DeviceRegistry devices,
        AlertTracker alerts,
        TelemetryPipeline pipeline,
        CommandService commands,
        InsightsService insights)
    {
        _devices = devices;
        _alerts = alerts;
        _pipeline = pipeline;
        _commands = commands;
        _insights = insights;
    }

    public StreamSnapshot Build(DeviceFilter filter)
    {
        var insights = _insights.Build(filter.Query);

        // devices the engine wants the operator to look at get a highlight
        var suggestedMacs = insights.Suggestions
            .Where(s => s.TargetMac is not null)
            .Select(s => s.TargetMac!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new StreamSnapshot(
            Devices: QueryDevices(filter, suggestedMacs),
            // the command console always needs every actuator, even when the grid is filtered
            Actuators: QueryDevices(new DeviceFilter(null, SensorCategory.Actuator.ToString(), null), suggestedMacs),
            ActiveAlerts: _alerts.GetActive(),
            RecentAlerts: _alerts.GetRecent(),
            Stats: _pipeline.GetStats(_alerts),
            Commands: _commands.GetHistory(),
            Insights: insights,
            ServerTime: DateTimeOffset.UtcNow);
    }

    public List<DeviceView> QueryDevices(DeviceFilter filter, ISet<string>? suggestedMacs = null)
    {
        var alertSummary = _alerts.SummaryByMac();
        var query = filter.Query?.Trim();
        var results = new List<DeviceView>();

        foreach (var d in _devices.GetAll())
        {
            var hasAlert = alertSummary.TryGetValue(d.MacAddress, out var summary);

            if (!string.IsNullOrEmpty(query) && !Matches(d, query)) continue;

            if (!string.IsNullOrEmpty(filter.Category)
                && !filter.Category.Equals("all", StringComparison.OrdinalIgnoreCase)
                && !d.Category.ToString().Equals(filter.Category, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var passesAlertFilter = (filter.AlertState?.ToLowerInvariant()) switch
            {
                "any" => hasAlert,
                "none" => !hasAlert,
                "critical" => hasAlert && summary.Worst == AlertSeverity.Critical,
                "warning" => hasAlert && summary.Worst == AlertSeverity.Warning,
                "offline" => !d.Online && d.LastSeen is not null,
                _ => true
            };
            if (!passesAlertFilter) continue;

            results.Add(new DeviceView(
                d.SensorId, d.MacAddress, d.Location, d.Category, d.Online, d.LastSeen, d.LastValue,
                d.ActuatorOn,
                hasAlert ? summary.Worst : null,
                hasAlert ? summary.Count : 0,
                suggestedMacs?.Contains(d.MacAddress) ?? false));
        }

        // worst problems first, then alphabetical
        return results
            .OrderByDescending(v => v.AlertLevel.HasValue ? (int)v.AlertLevel.Value : -1)
            .ThenBy(v => v.Location, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool Matches(DeviceState d, string query)
        => d.MacAddress.Contains(query, StringComparison.OrdinalIgnoreCase)
        || d.SensorId.Contains(query, StringComparison.OrdinalIgnoreCase)
        || d.Location.Contains(query, StringComparison.OrdinalIgnoreCase)
        || d.Category.ToString().Contains(query, StringComparison.OrdinalIgnoreCase);
}
