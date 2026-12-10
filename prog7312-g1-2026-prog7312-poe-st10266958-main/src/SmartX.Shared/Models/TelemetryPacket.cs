namespace SmartX.Shared.Models;

// unit for a reading, kept separate from the value itself so
// TelemetryPacket<T> stays strongly typed
public enum TelemetryUnit
{
    None,
    Celsius,
    Percent,
    Watts,
    Volts,
    Amps,
    Boolean
}

// generic wrapper so float/int/bool readings can all go through the same
// pipeline without boxing to object - this is the generics requirement
public class TelemetryPacket<T>
{
    public Guid PacketId { get; init; } = Guid.NewGuid();

    // which sensor sent this
    public required string SensorId { get; init; }

    // e.g. "SoilMoisture", "PowerDraw", "ValveState"
    public required string MetricName { get; init; }

    public required T Value { get; init; }

    public TelemetryUnit Unit { get; init; } = TelemetryUnit.None;

    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    // turns whatever T is into a plain double for the rolling window / anomaly check.
    // bools become 1/0, numbers just convert, anything else -> NaN
    public double ToNumeric()
    {
        return Value switch
        {
            bool b => b ? 1.0 : 0.0,
            IConvertible convertible => convertible.ToDouble(System.Globalization.CultureInfo.InvariantCulture),
            _ => double.NaN
        };
    }

    public override string ToString() => $"[{Timestamp:HH:mm:ss}] {SensorId} :: {MetricName} = {Value} ({Unit})";
}