using SmartX.Api.Endpoints;
using SmartX.Api.Services;
using SmartX.Shared.Models;

var builder = WebApplication.CreateBuilder(args);

// Services 
builder.Services.AddSingleton<TelemetryStore>();
builder.Services.AddSingleton<SensorRegistry>();
builder.Services.AddSingleton<EngagementService>();
builder.Services.AddSingleton<FileEncryptionService>();
builder.Services.AddHostedService<TelemetrySimulator>();

// Part 2 - real-time command stream
builder.Services.AddSingleton<DeviceRegistry>();
builder.Services.AddSingleton<PatternEngine>();
builder.Services.AddSingleton<AlertTracker>();
builder.Services.AddSingleton<TimelineStore>();
builder.Services.AddSingleton<TelemetryPipeline>();
builder.Services.AddSingleton<PacketProcessor>();
builder.Services.AddSingleton<CommandService>();
builder.Services.AddSingleton<InsightsService>();
builder.Services.AddSingleton<StreamSnapshotBuilder>();
builder.Services.AddHostedService<PipelineWorker>();
builder.Services.AddHostedService<DisconnectMonitor>();
builder.Services.AddSingleton<HistoricalTelemetryTreeStore>();
builder.Services.AddSingleton<MeshTopologyService>();

builder.Services.AddEndpointsApiExplorer();

var allowedOrigins = builder.Configuration.GetSection("SmartX:AllowedClientOrigins").Get<string[]>()
    ?? Array.Empty<string>();

builder.Services.AddCors(options =>
{
    options.AddPolicy("SmartXClient", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

var app = builder.Build();

app.UseCors("SmartXClient");

var uploadsRoot = Path.Combine(AppContext.BaseDirectory, "Uploads");
Directory.CreateDirectory(uploadsRoot);

app.MapStreamEndpoints();
app.MapTopologyEndpoints();

// Health 
app.MapGet("/api/health", () => Results.Ok(new { status = "ok", timeUtc = DateTimeOffset.UtcNow }));

// Sensor registration
app.MapPost("/api/sensors", (RegisterSensorRequest request, SensorRegistry registry) =>
{
    if (string.IsNullOrWhiteSpace(request.MacAddress) || string.IsNullOrWhiteSpace(request.Location))
    {
        return Results.BadRequest(new { error = "MacAddress and Location are required." });
    }

    var mac = request.MacAddress.Trim();
    if (registry.GetByMac(mac) is not null)
    {
        return Results.Conflict(new { error = $"A device with MAC {mac} is already registered." });
    }

    var profile = registry.Register(new SensorProfile
    {
        MacAddress = mac,
        Location = request.Location,
        Category = request.Category,
        IsSimulated = false
    });

    return Results.Created($"/api/sensors/{profile.Id}", profile);
});

app.MapGet("/api/sensors", (SensorRegistry registry) => Results.Ok(registry.GetAll()));

app.MapGet("/api/sensors/{id}", (string id, SensorRegistry registry) =>
    registry.GetById(id) is { } profile ? Results.Ok(profile) : Results.NotFound());

// Telemetry ingestion
app.MapPost("/api/telemetry/float", (TelemetryPacket<float> packet, TelemetryStore store) =>
{
    store.IngestBatch(packet.SensorId, new double[] { packet.ToNumeric() });
    return Results.Accepted(value: packet);
});

app.MapPost("/api/telemetry/int", (TelemetryPacket<int> packet, TelemetryStore store) =>
{
    store.IngestBatch(packet.SensorId, new double[] { packet.ToNumeric() });
    return Results.Accepted(value: packet);
});

app.MapPost("/api/telemetry/bool", (TelemetryPacket<bool> packet, TelemetryStore store) =>
{
    store.IngestBatch(packet.SensorId, new double[] { packet.ToNumeric() });
    return Results.Accepted(value: packet);
});

// High-throughput raw batch ingestion -> jagged array -> List<T> pipeline
app.MapPost("/api/telemetry/batch", (IngestBatchRequest request, TelemetryStore store) =>
{
    store.IngestBatch(request.SensorId, request.Values);
    return Results.Accepted();
});

app.MapGet("/api/telemetry/{sensorId}/history", (string sensorId, TelemetryStore store) =>
{
    var recent = store.GetRecentReadings(sensorId);
    var raw = store.GetRawBatches(sensorId);
    var (isAnomalous, z) = store.DetectAnomaly(sensorId);

    return Results.Ok(new SensorHistoryResponse(
        SensorId: sensorId,
        RecentReadings: recent,
        RawBatchCount: raw.Length,
        RawBatchTotalSamples: raw.Sum(b => b.Length),
        IsAnomalous: isAnomalous,
        LastZScore: Math.Round(z, 2)
    ));
});

// Operator-overloading demo: aggregate load / delta comparison of two live meters
app.MapGet("/api/telemetry/aggregate", (string sensorAId, string sensorBId, TelemetryStore store) =>
{
    var a = store.GetLatest(sensorAId);
    var b = store.GetLatest(sensorBId);

    if (a is null || b is null)
    {
        return Results.NotFound(new { error = "One or both sensors have no readings yet." });
    }

    var combined = a.Value + b.Value;   // operator+
    var delta = a.Value - b.Value;      // operator-
    var aExceedsB = a.Value > b.Value;  // operator>

    return Results.Ok(new AggregateResponse(sensorAId, sensorBId, combined.Value, delta.Value, aExceedsB));
});

// Recursive deployment-tree validation 
app.MapPost("/api/deployment/validate", (ValidateDeploymentRequest request) =>
{
    var result = RecursiveDeploymentValidator.Validate(request.Root);
    return Results.Ok(result);
});

// Media / log file upload (multipart, encrypted at rest) 
app.MapPost("/api/sensors/{id}/upload", async (string id, HttpRequest httpRequest, SensorRegistry registry, FileEncryptionService encryption) =>
{
    if (!httpRequest.HasFormContentType)
    {
        return Results.BadRequest(new { error = "Expected multipart/form-data." });
    }

    var profile = registry.GetById(id);
    if (profile is null) return Results.NotFound(new { error = "Unknown sensor id." });

    var form = await httpRequest.ReadFormAsync();
    var file = form.Files.FirstOrDefault();
    if (file is null || file.Length == 0)
    {
        return Results.BadRequest(new { error = "No file was included in the request." });
    }

    if (file.Length > FileClassifier.MaxBytes)
    {
        return Results.BadRequest(new { error = $"File is too large (max {FileClassifier.MaxBytes / 1024 / 1024} MB)." });
    }

    if (!FileClassifier.TryClassify(file.FileName, out var classification))
    {
        return Results.BadRequest(new { error = $"File type not allowed. Accepted: {FileClassifier.AllowedExtensionsText}" });
    }

    var sensorFolder = Path.Combine(uploadsRoot, id);
    Directory.CreateDirectory(sensorFolder);

    var safeFileName = $"{Guid.NewGuid():N}_{Path.GetFileName(file.FileName)}.enc";
    var destination = Path.Combine(sensorFolder, safeFileName);

    await using (var stream = file.OpenReadStream())
    {
        await encryption.EncryptToFileAsync(stream, destination);
    }

    var attachment = new MediaAttachment
    {
        SensorId = id,
        FileName = file.FileName,
        StoredPath = destination,
        SizeBytes = file.Length,
        Encrypted = true,
        Classification = classification
    };

    registry.AddAttachment(id, attachment);

    return Results.Created($"/api/sensors/{id}/attachments/{attachment.Id}", attachment);
});

// download: decrypt the stored file and send it back with its original name
app.MapGet("/api/sensors/{id}/attachments/{attachmentId}/download", async (string id, string attachmentId, SensorRegistry registry, FileEncryptionService encryption) =>
{
    var attachment = registry.GetAttachment(id, attachmentId);
    if (attachment is null || !File.Exists(attachment.StoredPath))
    {
        return Results.NotFound(new { error = "Attachment not found." });
    }

    var decrypted = await encryption.DecryptFromFileAsync(attachment.StoredPath);
    return Results.File(decrypted, "application/octet-stream", attachment.FileName);
});

// Issue reporting (List<IssueReport> backed "crew log")
app.MapPost("/api/issues", (ReportIssueRequest request, TelemetryStore store) =>
{
    var issue = new IssueReport
    {
        SensorId = request.SensorId,
        Note = request.Note,
        Severity = request.Severity
    };
    store.AddIssue(issue);
    return Results.Created($"/api/issues/{issue.Id}", issue);
});

app.MapGet("/api/issues", (TelemetryStore store) => Results.Ok(store.GetIssues()));

// Engagement / gamification summary 
app.MapGet("/api/engagement/summary", (SensorRegistry registry, TelemetryStore store, EngagementService engagement) =>
{
    var sensors = registry.GetAll();
    var (ticks, badge) = engagement.GetStreak();

    var anomalousCount = sensors.Count(s => store.DetectAnomaly(s.Id).isAnomalous);
    var healthPercent = sensors.Count == 0
        ? 100.0
        : Math.Round(100.0 * (sensors.Count - anomalousCount) / sensors.Count, 1);

    var summary = new EngagementSummary(
        TotalSensors: sensors.Count,
        ActiveStreakTicks: ticks,
        StreakBadge: badge,
        AnomalyCount24h: engagement.AnomalyEvents24h,
        SystemHealthPercent: healthPercent,
        RecentIssues: store.GetIssues(5)
    );

    return Results.Ok(summary);
});

app.Run();
