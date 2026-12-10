namespace SmartX.Shared.Models;

// single sensor reading. this is where the operator overloading is -
// can add two readings together (e.g. Meter1 + Meter2 for total load),
// subtract for a delta, and compare with > < like normal numbers
public readonly struct SensorReading : IComparable<SensorReading>, IEquatable<SensorReading>
{
    public string SensorId { get; }
    public double Value { get; }
    public DateTimeOffset Timestamp { get; }

    public SensorReading(string sensorId, double value, DateTimeOffset? timestamp = null)
    {
        SensorId = sensorId;
        Value = value;
        Timestamp = timestamp ?? DateTimeOffset.UtcNow;
    }

        // add two meters together, e.g. Meter3 = Meter1 + Meter2
    public static SensorReading operator +(SensorReading a, SensorReading b)
        => new($"{a.SensorId}+{b.SensorId}", a.Value + b.Value);

    // diff between two readings, useful for spotting spikes
    public static SensorReading operator -(SensorReading a, SensorReading b)
        => new($"{a.SensorId}-{b.SensorId}", a.Value - b.Value);

    public static SensorReading operator *(SensorReading a, double scalar)
        => new(a.SensorId, a.Value * scalar, a.Timestamp);

    public static bool operator >(SensorReading a, SensorReading b) => a.Value > b.Value;
    public static bool operator <(SensorReading a, SensorReading b) => a.Value < b.Value;
    public static bool operator >=(SensorReading a, SensorReading b) => a.Value >= b.Value;
    public static bool operator <=(SensorReading a, SensorReading b) => a.Value <= b.Value;
    public static bool operator ==(SensorReading a, SensorReading b) => a.Value.Equals(b.Value) && a.SensorId == b.SensorId;
    public static bool operator !=(SensorReading a, SensorReading b) => !(a == b);

    public int CompareTo(SensorReading other) => Value.CompareTo(other.Value);
    public bool Equals(SensorReading other) => this == other;
    public override bool Equals(object? obj) => obj is SensorReading r && Equals(r);
    public override int GetHashCode() => HashCode.Combine(SensorId, Value);

    public override string ToString() => $"{SensorId}: {Value:F2}";
}
