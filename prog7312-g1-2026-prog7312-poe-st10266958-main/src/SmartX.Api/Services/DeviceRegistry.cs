using SmartX.Shared.Models;

namespace SmartX.Api.Services;

// live state of one device. it's a record so every change makes a new
// copy (with { ... }) and nobody can see a half updated device
public sealed record DeviceState(
    string MacAddress,
    string SensorId,
    string Location,
    SensorCategory Category,
    bool Online,
    DateTimeOffset? LastSeen,
    double? LastValue,
    bool ActuatorOn,
    long PacketCount);

// Dictionary<MAC, DeviceState> - this is what makes a packet lookup O(1).
// without it every packet would have to loop the whole sensor list to find
// which device sent it
public class DeviceRegistry
{
    private readonly Dictionary<string, DeviceState> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly SensorRegistry _sensors;
    private readonly object _gate = new();

    public DeviceRegistry(SensorRegistry sensors)
    {
        _sensors = sensors;
    }

    // O(1) when the device is already cached. first time we see a MAC we
    // check the sensor registry once and cache the result
    public DeviceState? Get(string mac)
    {
        lock (_gate)
        {
            return GetUnlocked(mac);
        }
    }

    public List<DeviceState> GetAll()
    {
        lock (_gate)
        {
            // pick up anything registered since last time (e.g. via POST /api/sensors)
            foreach (var profile in _sensors.GetAll())
            {
                GetUnlocked(profile.MacAddress);
            }
            return _devices.Values.ToList();
        }
    }

    // called by the pipeline for every packet it processes
    public DeviceState? RecordPacket(string mac, double value, DateTimeOffset receivedAt)
    {
        lock (_gate)
        {
            var state = GetUnlocked(mac);
            if (state is null) return null;

            state = state with
            {
                Online = true,
                LastSeen = receivedAt,
                LastValue = value,
                PacketCount = state.PacketCount + 1
            };
            _devices[state.MacAddress] = state;
            return state;
        }
    }

    public DeviceState? MarkOffline(string mac)
    {
        lock (_gate)
        {
            var state = GetUnlocked(mac);
            if (state is null) return null;

            state = state with { Online = false };
            _devices[state.MacAddress] = state;
            return state;
        }
    }

    // returns false if the device doesn't exist
    public bool TrySetActuator(string mac, bool on, out bool previous)
    {
        lock (_gate)
        {
            var state = GetUnlocked(mac);
            if (state is null)
            {
                previous = false;
                return false;
            }

            previous = state.ActuatorOn;
            _devices[state.MacAddress] = state with { ActuatorOn = on };
            return true;
        }
    }

    private DeviceState? GetUnlocked(string mac)
    {
        if (string.IsNullOrWhiteSpace(mac)) return null;
        if (_devices.TryGetValue(mac, out var existing)) return existing;

        var profile = _sensors.GetByMac(mac);
        if (profile is null) return null;

        var created = new DeviceState(
            profile.MacAddress, profile.Id, profile.Location, profile.Category,
            Online: false, LastSeen: null, LastValue: null, ActuatorOn: false, PacketCount: 0);
        _devices[created.MacAddress] = created;
        return created;
    }
}
