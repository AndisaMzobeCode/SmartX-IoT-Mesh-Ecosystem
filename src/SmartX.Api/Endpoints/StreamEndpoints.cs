using SmartX.Api.Services;
using SmartX.Shared.Models;

namespace SmartX.Api.Endpoints;

// all the Part 2 routes live here so Program.cs doesn't get huge
public static class StreamEndpoints
{
    public static void MapStreamEndpoints(this WebApplication app)
    {
        // ---------- device ingestion (this is what a real ESP32 would call) ----------

        app.MapPost("/api/stream/packets", (DevicePacket packet, DeviceRegistry devices, TelemetryPipeline pipeline) =>
        {
            if (string.IsNullOrWhiteSpace(packet.MacAddress))
            {
                return Results.BadRequest(new { error = "MacAddress is required." });
            }

            if (!double.IsFinite(packet.Value))
            {
                return Results.BadRequest(new { error = "Value must be a finite number." });
            }

            // O(1) dictionary lookup: is this a device we know?
            var device = devices.Get(packet.MacAddress.Trim());
            if (device is null)
            {
                return Results.NotFound(new { error = $"Unknown device {packet.MacAddress}. Register it with POST /api/sensors first." });
            }

            var result = pipeline.Enqueue(packet with { MacAddress = device.MacAddress }, device.Category);
            return result.Queued
                ? Results.Accepted(value: result)
                : Results.Json(result, statusCode: StatusCodes.Status429TooManyRequests);
        });

        // drops N normal packets and then ONE critical packet at the back, so
        // you can watch the critical one jump the queue (see recentProcessed in /api/stream/stats)
        app.MapPost("/api/stream/test/burst", (int? count, DeviceRegistry devices, TelemetryPipeline pipeline) =>
        {
            var normalCount = Math.Clamp(count ?? 200, 1, 1000);
            var target = devices.GetAll().FirstOrDefault(d => d.Category == SensorCategory.Environmental);
            if (target is null)
            {
                return Results.NotFound(new { error = "No environmental device registered to test with." });
            }

            var rng = new Random();
            for (var i = 0; i < normalCount; i++)
            {
                pipeline.Enqueue(new DevicePacket(target.MacAddress, "SoilMoisture", Math.Round(55 + rng.NextDouble() * 10, 2), TelemetryUnit.Percent), target.Category);
            }

            var critical = pipeline.Enqueue(new DevicePacket(target.MacAddress, "SoilMoisture", 9.5, TelemetryUnit.Percent), target.Category);

            return Results.Accepted(value: new
            {
                normalPacketsQueued = normalCount,
                criticalEnqueueSeq = critical.EnqueueSeq,
                criticalLane = critical.Lane,
                hint = "Now GET /api/stream/stats - the critical packet should have a LOW processSeq compared to its enqueueSeq."
            });
        });

        // ---------- monitoring ----------

        app.MapGet("/api/stream/stats", (TelemetryPipeline pipeline, AlertTracker alerts) => Results.Ok(pipeline.GetStats(alerts)));

        app.MapGet("/api/stream/timeline/{sensorId}", (string sensorId, int? take, TimelineStore timeline) =>
            Results.Ok(new TimelineResponse(sensorId, timeline.Get(sensorId, Math.Clamp(take ?? 100, 1, 500)))));

        app.MapGet("/api/stream/snapshot", (string? q, string? category, string? alertState, StreamSnapshotBuilder builder) =>
            Results.Ok(builder.Build(new DeviceFilter(q, category, alertState))));

        // ---------- devices ----------

        app.MapGet("/api/devices", (string? q, string? category, string? alertState, StreamSnapshotBuilder builder) =>
            Results.Ok(builder.QueryDevices(new DeviceFilter(q, category, alertState))));

        // the device polls this to find out if somebody switched its pump/relay on
        app.MapGet("/api/devices/{mac}/state", (string mac, DeviceRegistry devices) =>
            devices.Get(mac) is { } d
                ? Results.Ok(new DeviceStateResponse(d.MacAddress, d.ActuatorOn))
                : Results.NotFound(new { error = "Unknown device." }));

        // ---------- alerts ----------

        app.MapGet("/api/alerts", (AlertTracker alerts) => Results.Ok(new { active = alerts.GetActive(), recent = alerts.GetRecent(30) }));

        // ---------- manual override commands + undo stack ----------

        app.MapPost("/api/commands", (IssueCommandRequest request, CommandService commands) =>
        {
            var result = commands.Issue(request.Type, request.MacAddress, request.FromSuggestion);
            return result.Success ? Results.Ok(result) : Results.BadRequest(result);
        });

        app.MapPost("/api/commands/undo", (CommandService commands) =>
        {
            var result = commands.Undo();
            return result.Success ? Results.Ok(result) : Results.BadRequest(result);
        });

        app.MapGet("/api/commands", (CommandService commands) => Results.Ok(commands.GetHistory()));

        // ---------- suggestion engine ----------

        app.MapPost("/api/insights/searches", (SearchLogRequest request, PatternEngine patterns) =>
        {
            patterns.RecordSearch(request.Term, DateTimeOffset.UtcNow);
            return Results.NoContent();
        });

        app.MapGet("/api/insights", (string? search, InsightsService insights) => Results.Ok(insights.Build(search)));
    }
}
