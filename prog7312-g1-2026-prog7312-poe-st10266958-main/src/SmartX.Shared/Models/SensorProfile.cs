namespace SmartX.Shared.Models;

public enum SensorCategory
{
    Environmental,
    PowerConsumption,
    Actuator
}


// Registration record for a physical (or simulated) ESP32 node on the mesh.

public class SensorProfile
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];

    public required string MacAddress { get; set; }

    //Deployment location, e.g. "Greenhouse-2 / Zone A / Node 04".
    public required string Location { get; set; }

    public required SensorCategory Category { get; set; }

    public DateTimeOffset RegisteredAt { get; init; } = DateTimeOffset.UtcNow;

    public List<MediaAttachment> Attachments { get; init; } = new();

    public bool IsSimulated { get; set; } = true;
}


// what kind of file was uploaded, worked out from the extension
// when it hits the upload endpoint
public enum AttachmentClass
{
    DeviceConfig,
    HardwareLog,
    DeploymentPhoto
}

// A device configuration file, deployment photo, or hardware log
// attached to a SensorProfile via the multipart upload endpoint.

public class MediaAttachment
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public required string SensorId { get; init; }
    public required string FileName { get; init; }
    public required string StoredPath { get; init; }
    public long SizeBytes { get; init; }
    public bool Encrypted { get; init; }
    public AttachmentClass Classification { get; init; }
    public DateTimeOffset UploadedAt { get; init; } = DateTimeOffset.UtcNow;
}

// note flagging a sensor for attention, shows up in the crew log
// panel on the dashboard
public class IssueReport
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public required string SensorId { get; init; }
    public required string Note { get; init; }
    public IssueSeverity Severity { get; init; } = IssueSeverity.Info;
    public DateTimeOffset ReportedAt { get; init; } = DateTimeOffset.UtcNow;
}

public enum IssueSeverity { Info, Warning, Critical }
