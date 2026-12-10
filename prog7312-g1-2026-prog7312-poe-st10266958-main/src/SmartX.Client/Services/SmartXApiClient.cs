using System.Net;
using System.Net.Http.Json;
using SmartX.Shared.Models;

namespace SmartX.Client.Services;

// wrapper for calling the API so I'm not writing HttpClient calls
// in every page. all async so it doesn't lock up the UI while polling
public class SmartXApiClient
{
    private readonly HttpClient _http;

    public SmartXApiClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<List<SensorProfile>> GetSensorsAsync(CancellationToken ct = default)
        => await _http.GetFromJsonAsync<List<SensorProfile>>("/api/sensors", ct) ?? new();

    public async Task<SensorProfile?> RegisterSensorAsync(RegisterSensorRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("/api/sensors", request, ct);
        await ThrowIfFailedAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<SensorProfile>(cancellationToken: ct);
    }

    public async Task IngestBatchAsync(string sensorId, double[] values, TelemetryUnit unit, CancellationToken ct = default)
    {
        var request = new IngestBatchRequest(sensorId, values, unit);
        var response = await _http.PostAsJsonAsync("/api/telemetry/batch", request, ct);
        response.EnsureSuccessStatusCode();
    }

    public async Task<SensorHistoryResponse?> GetHistoryAsync(string sensorId, CancellationToken ct = default)
        => await _http.GetFromJsonAsync<SensorHistoryResponse>($"/api/telemetry/{sensorId}/history", ct);

    public async Task<AggregateResponse?> GetAggregateAsync(string sensorAId, string sensorBId, CancellationToken ct = default)
        => await _http.GetFromJsonAsync<AggregateResponse>($"/api/telemetry/aggregate?sensorAId={sensorAId}&sensorBId={sensorBId}", ct);

    public async Task<EngagementSummary?> GetEngagementSummaryAsync(CancellationToken ct = default)
        => await _http.GetFromJsonAsync<EngagementSummary>("/api/engagement/summary", ct);

    public async Task<DeploymentValidationResult?> ValidateDeploymentAsync(DeploymentNode root, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("/api/deployment/validate", new ValidateDeploymentRequest(root), ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<DeploymentValidationResult>(cancellationToken: ct);
    }

    public async Task ReportIssueAsync(string sensorId, string note, IssueSeverity severity, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("/api/issues", new ReportIssueRequest(sensorId, note, severity), ct);
        response.EnsureSuccessStatusCode();
    }

    public async Task<List<IssueReport>> GetIssuesAsync(CancellationToken ct = default)
        => await _http.GetFromJsonAsync<List<IssueReport>>("/api/issues", ct) ?? new();

    public async Task<MediaAttachment?> UploadAttachmentAsync(string sensorId, MultipartFormDataContent content, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"/api/sensors/{sensorId}/upload", content, ct);
        await ThrowIfFailedAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<MediaAttachment>(cancellationToken: ct);
    }

    // plain link the browser can open to download (the API decrypts it on the way out)
    public string GetDownloadUrl(string sensorId, string attachmentId)
        => new Uri(_http.BaseAddress!, $"/api/sensors/{sensorId}/attachments/{attachmentId}/download").ToString();

    // ---------------- Part 2: real-time command stream ----------------

    public async Task<StreamSnapshot?> GetSnapshotAsync(string? query, string? category, string? alertState, CancellationToken ct = default)
    {
        var url = $"/api/stream/snapshot?q={Uri.EscapeDataString(query ?? "")}"
                + $"&category={Uri.EscapeDataString(category ?? "")}"
                + $"&alertState={Uri.EscapeDataString(alertState ?? "")}";
        return await _http.GetFromJsonAsync<StreamSnapshot>(url, ct);
    }

    public async Task<TimelineResponse?> GetTimelineAsync(string sensorId, int take = 120, CancellationToken ct = default)
        => await _http.GetFromJsonAsync<TimelineResponse>($"/api/stream/timeline/{sensorId}?take={take}", ct);

    // the API answers 400 with a CommandResult explaining why (e.g. "already ON"),
    // so we read the body whatever the status code is
    public async Task<CommandResult?> IssueCommandAsync(IssueCommandRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("/api/commands", request, ct);
        return await response.Content.ReadFromJsonAsync<CommandResult>(cancellationToken: ct);
    }

    public async Task<CommandResult?> UndoCommandAsync(CancellationToken ct = default)
    {
        var response = await _http.PostAsync("/api/commands/undo", null, ct);
        return await response.Content.ReadFromJsonAsync<CommandResult>(cancellationToken: ct);
    }

    public async Task LogSearchAsync(string term, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("/api/insights/searches", new SearchLogRequest(term), ct);
        response.EnsureSuccessStatusCode();
    }

    // sends one packet the same way a device would
    public async Task<EnqueueResponse?> SendPacketAsync(DevicePacket packet, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("/api/stream/packets", packet, ct);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.TooManyRequests) return null;
        return await response.Content.ReadFromJsonAsync<EnqueueResponse>(cancellationToken: ct);
    }

    public async Task RunBurstTestAsync(int count, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"/api/stream/test/burst?count={count}", null, ct);
        response.EnsureSuccessStatusCode();
    }

    // turns {"error":"..."} from the API into an exception message the UI can show
    private static async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;

        string? message = null;
        try
        {
            var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(cancellationToken: ct);
            body?.TryGetValue("error", out message);
        }
        catch (Exception)
        {
            // body wasn't JSON, fall back to the status code below
        }

        throw new InvalidOperationException(message ?? $"Request failed ({(int)response.StatusCode}).");
    }
    public async Task<TopologySnapshot?> GetTopologyAsync(CancellationToken ct = default)
    => await _http.GetFromJsonAsync<TopologySnapshot>("/api/topology", ct);

    public async Task<NodeRouteResponse?> TraceNodeRouteAsync(string mac, CancellationToken ct = default)
    => await _http.GetFromJsonAsync<NodeRouteResponse>($"/api/topology/route/{Uri.EscapeDataString(mac)}", ct);

    public async Task<TopologySnapshot?> ToggleNodeOutageAsync(string mac, CancellationToken ct = default)
    {
    var response = await _http.PostAsync($"/api/topology/nodes/{Uri.EscapeDataString(mac)}/toggle-outage", null, ct);
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadFromJsonAsync<TopologySnapshot>(cancellationToken: ct);
    }

    public async Task<TopologySnapshot?> ResetOutagesAsync(CancellationToken ct = default)
    {
    var response = await _http.PostAsync("/api/topology/reset-outages", null, ct);
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadFromJsonAsync<TopologySnapshot>(cancellationToken: ct);
    }

    public async Task<HistoricalRangeResponse?> GetTelemetryRangeAsync(string sensorId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
    var url = $"/api/telemetry/{Uri.EscapeDataString(sensorId)}/range?from={Uri.EscapeDataString(from.ToString("O"))}&to={Uri.EscapeDataString(to.ToString("O"))}";
    return await _http.GetFromJsonAsync<HistoricalRangeResponse>(url, ct);
    }
}
