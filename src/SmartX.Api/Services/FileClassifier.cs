using SmartX.Shared.Models;

namespace SmartX.Api.Services;

// decides what kind of upload we are looking at and whether we accept it at all.
// anything not on the list gets rejected before it is ever encrypted/stored
public static class FileClassifier
{
    public const long MaxBytes = 15 * 1024 * 1024;

    private static readonly Dictionary<string, AttachmentClass> ExtensionMap = new(StringComparer.OrdinalIgnoreCase)
    {
        [".json"] = AttachmentClass.DeviceConfig,
        [".cfg"] = AttachmentClass.DeviceConfig,
        [".ini"] = AttachmentClass.DeviceConfig,
        [".yaml"] = AttachmentClass.DeviceConfig,
        [".yml"] = AttachmentClass.DeviceConfig,
        [".conf"] = AttachmentClass.DeviceConfig,

        [".log"] = AttachmentClass.HardwareLog,
        [".txt"] = AttachmentClass.HardwareLog,
        [".csv"] = AttachmentClass.HardwareLog,

        [".jpg"] = AttachmentClass.DeploymentPhoto,
        [".jpeg"] = AttachmentClass.DeploymentPhoto,
        [".png"] = AttachmentClass.DeploymentPhoto,
        [".webp"] = AttachmentClass.DeploymentPhoto
    };

    public static bool TryClassify(string fileName, out AttachmentClass classification)
    {
        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(ext))
        {
            classification = default;
            return false;
        }
        return ExtensionMap.TryGetValue(ext, out classification);
    }

    public static string AllowedExtensionsText => string.Join(", ", ExtensionMap.Keys.OrderBy(k => k));
}
