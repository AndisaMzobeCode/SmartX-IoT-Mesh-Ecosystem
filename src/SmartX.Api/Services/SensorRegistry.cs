using SmartX.Shared.Models;

namespace SmartX.Api.Services;

//In-memory registry of SensorProfile records 
public class SensorRegistry
{
    private readonly List<SensorProfile> _profiles = new();

    // second index keyed by MAC so we can find a device without looping the list.
    // case insensitive because AA:BB and aa:bb are the same device
    private readonly Dictionary<string, SensorProfile> _byMac = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    // if the MAC is already registered we hand back the existing profile
    // instead of creating a duplicate
    public SensorProfile Register(SensorProfile profile)
    {
        lock (_gate)
        {
            if (_byMac.TryGetValue(profile.MacAddress, out var existing))
            {
                return existing;
            }

            _profiles.Add(profile);
            _byMac[profile.MacAddress] = profile;
            return profile;
        }
    }

    public List<SensorProfile> GetAll()
    {
        lock (_gate) { return _profiles.ToList(); }
    }

    public SensorProfile? GetById(string id)
    {
        lock (_gate) { return _profiles.FirstOrDefault(p => p.Id == id); }
    }

    public SensorProfile? GetByMac(string mac)
    {
        lock (_gate) { return _byMac.TryGetValue(mac, out var p) ? p : null; }
    }

    public MediaAttachment? GetAttachment(string sensorId, string attachmentId)
    {
        lock (_gate)
        {
            return _profiles.FirstOrDefault(p => p.Id == sensorId)
                ?.Attachments.FirstOrDefault(a => a.Id == attachmentId);
        }
    }

    public bool AddAttachment(string sensorId, MediaAttachment attachment)
    {
        lock (_gate)
        {
            var profile = _profiles.FirstOrDefault(p => p.Id == sensorId);
            if (profile is null) return false;
            profile.Attachments.Add(attachment);
            return true;
        }
    }
}
