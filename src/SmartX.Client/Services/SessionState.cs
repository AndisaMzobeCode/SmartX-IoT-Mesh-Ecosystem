using SmartX.Shared.Models;

namespace SmartX.Client.Services;

// Blazor throws a page's fields away the moment you navigate to another page.
// this service lives for the whole browser session (scoped = app lifetime in
// WebAssembly) so the pages park their state here and pick it up again when
// you come back - filters, selected device, last data, form drafts
public class SessionState
{
    // ---- Real-Time Command Stream page ----
    public string SearchText { get; set; } = "";
    public string CategoryFilter { get; set; } = "all";
    public string AlertFilter { get; set; } = "all";
    public string? SelectedSensorId { get; set; }
    public string? SelectedLabel { get; set; }
    public StreamSnapshot? LastSnapshot { get; set; }
    public List<TimelinePoint> LastTimeline { get; set; } = new();
    public string? LastCommandMessage { get; set; }
    public bool LastCommandOk { get; set; } = true;

    // ---- Ingestion page ----
    public SensorDraft Draft { get; } = new();
    public List<SensorProfile>? IngestionSensors { get; set; }
    public string? IngestionStatus { get; set; }
    public string? UploadSensorId { get; set; }
    public string? UploadStatus { get; set; }
}

public class SensorDraft
{
    public string MacAddress { get; set; } = "";
    public string Location { get; set; } = "";
    public SensorCategory Category { get; set; } = SensorCategory.Environmental;
}
