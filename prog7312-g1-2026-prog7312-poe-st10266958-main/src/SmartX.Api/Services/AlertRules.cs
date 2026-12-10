using SmartX.Shared.Models;

namespace SmartX.Api.Services;

// the thresholds that decide if a reading is a problem.
// critical ones skip the normal queue (see TelemetryPipeline)
public static class AlertRules
{
    public const double CriticalMoisturePercent = 20;
    public const double PowerSpikeWatts = 800;

    // the alert kinds that come from the VALUE of a reading. when a reading
    // goes back to normal we clear whichever of these is no longer true
    public static readonly AlertKind[] ValueKinds =
    {
        AlertKind.MoistureCritical,
        AlertKind.PowerSpike,
        AlertKind.OutOfRange
    };

    public static (AlertKind Kind, AlertSeverity Severity, string Message)? Evaluate(SensorCategory category, double value)
    {
        switch (category)
        {
            case SensorCategory.Environmental:
                if (value < 0 || value > 100)
                    return (AlertKind.OutOfRange, AlertSeverity.Warning, $"Moisture reading {value:F1}% is outside 0-100%.");
                if (value < CriticalMoisturePercent)
                    return (AlertKind.MoistureCritical, AlertSeverity.Critical, $"Moisture dropped to {value:F1}% (limit {CriticalMoisturePercent}%).");
                return null;

            case SensorCategory.PowerConsumption:
                if (value < 0)
                    return (AlertKind.OutOfRange, AlertSeverity.Warning, $"Negative power reading {value:F1} W.");
                if (value > PowerSpikeWatts)
                    return (AlertKind.PowerSpike, AlertSeverity.Critical, $"Power spike {value:F0} W (limit {PowerSpikeWatts:F0} W).");
                return null;

            case SensorCategory.Actuator:
                if (value != 0 && value != 1)
                    return (AlertKind.OutOfRange, AlertSeverity.Warning, $"Actuator reported {value} (expected 0 or 1).");
                return null;

            default:
                return null;
        }
    }

    public static bool IsCritical(SensorCategory category, double value)
        => Evaluate(category, value)?.Severity == AlertSeverity.Critical;
}
