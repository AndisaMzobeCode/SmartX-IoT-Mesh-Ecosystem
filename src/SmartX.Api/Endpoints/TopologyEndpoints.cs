using SmartX.Api.Services;

namespace SmartX.Api.Endpoints;

public static class TopologyEndpoints
{
    public static void MapTopologyEndpoints(this WebApplication app)
    {
        app.MapGet("/api/topology", (MeshTopologyService topology) =>
            Results.Ok(topology.BuildSnapshot()));

        app.MapGet("/api/topology/route/{mac}", (string mac, MeshTopologyService topology) =>
            Results.Ok(topology.TraceNodeRoute(mac)));

        app.MapGet("/api/topology/traversal", (string? algorithm, string? rootMac, MeshTopologyService topology) =>
            Results.Ok(topology.RunTraversal(algorithm ?? "BFS", rootMac)));

        app.MapPost("/api/topology/nodes/{mac}/toggle-outage", (string mac, MeshTopologyService topology) =>
        {
            if (!topology.ToggleSimulatedOutage(mac))
                return Results.BadRequest(new { error = "Cannot take the root gateway offline." });

            return Results.Ok(topology.BuildSnapshot());
        });

        app.MapPost("/api/topology/reset-outages", (MeshTopologyService topology) =>
        {
            topology.ResetOutages();
            return Results.Ok(topology.BuildSnapshot());
        });

        // AVL Tree historical time-range query endpoint
        app.MapGet("/api/telemetry/{sensorId}/range", (
            string sensorId,
            DateTimeOffset? from,
            DateTimeOffset? to,
            SensorRegistry sensors,
            HistoricalTelemetryTreeStore treeStore) =>
        {
            var profile = sensors.GetById(sensorId);
            if (profile is null)
                return Results.NotFound(new { error = $"Unknown sensor id {sensorId}." });

            treeStore.SeedHistoryIfEmpty(profile);

            var endUtc = to ?? DateTimeOffset.UtcNow;
            var startUtc = from ?? endUtc.AddHours(-2);
            return Results.Ok(treeStore.Query(profile.Id, profile.MacAddress, startUtc, endUtc));
        });
    }
}