using SmartX.Shared.Models;

namespace SmartX.Api.Services;

// checks every couple of seconds if a device has gone quiet.
// it raises the alert on EVERY scan while the node is quiet - on purpose.
// the HashSet inside AlertTracker is what stops that turning into
// a new alert every 2 seconds
public class DisconnectMonitor : BackgroundService
{
    private readonly DeviceRegistry _devices;
    private readonly AlertTracker _alerts;
    private readonly int _disconnectAfterSeconds;

    public DisconnectMonitor(DeviceRegistry devices, AlertTracker alerts, IConfiguration config)
    {
        _devices = devices;
        _alerts = alerts;
        _disconnectAfterSeconds = config.GetValue("SmartX:Pipeline:DisconnectAfterSeconds", 12);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var now = DateTimeOffset.UtcNow;

            foreach (var device in _devices.GetAll())
            {
                // never seen = nothing to be disconnected from yet
                if (device.LastSeen is null) continue;

                var silentFor = (now - device.LastSeen.Value).TotalSeconds;
                if (silentFor <= _disconnectAfterSeconds) continue;

                var offline = _devices.MarkOffline(device.MacAddress) ?? device;
                _alerts.Raise(offline, AlertKind.Disconnected, AlertSeverity.Critical,
                    $"No telemetry received for {silentFor:F0}s - node appears disconnected.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
