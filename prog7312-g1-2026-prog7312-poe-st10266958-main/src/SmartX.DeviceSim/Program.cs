using System.Net.Http.Json;
using SmartX.Shared.Models;

// pretend ESP32 fleet. this is a SEPARATE program that talks to the API over
// real HTTP (POST /api/stream/packets) exactly like a physical node would,
// the API has no idea it's fake.
//
// what it does on purpose so the dashboard has something to react to:
//   Node 01 (moisture)  slowly dries out -> goes critical (<20%) unless the pump (Node 05) is switched on
//   Node 02 (moisture)  stable, with the odd sudden low reading
//   Node 03 (power)     stable, with the odd power spike and sometimes a LATE packet (old timestamp)
//   Node 04 (power)     goes silent for ~18 seconds every ~90 seconds -> disconnect alert
//   Node 05 (actuator)  reports whatever state the API says its pump is in

var apiBase = Environment.GetEnvironmentVariable("SMARTX_API_URL") ?? "http://localhost:5080";
var intervalMs = int.TryParse(Environment.GetEnvironmentVariable("SMARTX_SIM_INTERVAL_MS"), out var parsed) ? parsed : 1500;

using var http = new HttpClient { BaseAddress = new Uri(apiBase), Timeout = TimeSpan.FromSeconds(5) };
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

var rng = new Random();

var fleet = new (string Mac, string Location, SensorCategory Category)[]
{
    ("AA:BB:CC:00:00:01", "Hydroponic Farm / Zone 1 / Node 01", SensorCategory.Environmental),
    ("AA:BB:CC:00:00:02", "Hydroponic Farm / Zone 2 / Node 02", SensorCategory.Environmental),
    ("AA:BB:CC:00:00:03", "Utility Room / Sub-Zone B / Node 03", SensorCategory.PowerConsumption),
    ("AA:BB:CC:00:00:04", "Smart Grid / Feeder A / Node 04", SensorCategory.PowerConsumption),
    ("AA:BB:CC:00:00:05", "Greenhouse / Zone 1 / Node 05", SensorCategory.Actuator),
};

Console.WriteLine($"Smart-X device simulator -> {apiBase} (every {intervalMs} ms). Ctrl+C to stop.");

// wait for the API (docker starts both at the same time)
while (!cts.IsCancellationRequested)
{
    try
    {
        var health = await http.GetAsync("/api/health", cts.Token);
        if (health.IsSuccessStatusCode) break;
    }
    catch (Exception) { }

    Console.WriteLine("Waiting for the API...");
    await Task.Delay(2000, cts.Token).ContinueWith(_ => { });
}

// register every device (409 = already registered, which is fine)
foreach (var (mac, location, category) in fleet)
{
    try
    {
        var response = await http.PostAsJsonAsync("/api/sensors", new RegisterSensorRequest(mac, location, category), cts.Token);
        Console.WriteLine($"Register {mac}: {(int)response.StatusCode}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Register {mac} failed: {ex.Message}");
    }
}

var moisture = 62.0;
var tick = 0;

while (!cts.IsCancellationRequested)
{
    tick++;
    var pumpOn = await GetActuatorStateAsync("AA:BB:CC:00:00:05");

    // Node 01 - dries out ~1.2%/tick, recovers fast while the pump is on
    moisture += pumpOn ? 4 : -1.2;
    moisture += (rng.NextDouble() - 0.5) * 0.8;
    moisture = Math.Clamp(moisture, 2, 65);
    await SendAsync("AA:BB:CC:00:00:01", "SoilMoisture", Math.Round(moisture, 2), TelemetryUnit.Percent);

    // Node 02 - normal, ~1% chance of a sudden low reading
    var node2 = rng.NextDouble() < 0.008 ? 12 + rng.NextDouble() * 6 : 55 + rng.NextDouble() * 10;
    await SendAsync("AA:BB:CC:00:00:02", "SoilMoisture", Math.Round(node2, 2), TelemetryUnit.Percent);

    // Node 03 - normal, ~1% power spike, ~5% chance the packet arrives late (timestamp 10s in the past)
    var node3 = rng.NextDouble() < 0.01 ? 850 + rng.NextDouble() * 250 : 400 + rng.NextDouble() * 50;
    var late = rng.NextDouble() < 0.05 ? DateTimeOffset.UtcNow.AddSeconds(-10) : (DateTimeOffset?)null;
    await SendAsync("AA:BB:CC:00:00:03", "PowerDraw", Math.Round(node3, 1), TelemetryUnit.Watts, late);

    // Node 04 - silent for 12 ticks out of every 60 (simulated disconnect)
    var silent = tick % 60 >= 40 && tick % 60 < 52;
    if (!silent)
    {
        await SendAsync("AA:BB:CC:00:00:04", "PowerDraw", Math.Round(400 + rng.NextDouble() * 50, 1), TelemetryUnit.Watts);
    }

    // Node 05 - echoes back its real pump state
    await SendAsync("AA:BB:CC:00:00:05", "PumpState", pumpOn ? 1 : 0, TelemetryUnit.Boolean);

    Console.WriteLine($"tick {tick,4}: moisture01={moisture,5:F1}%  pump={(pumpOn ? "ON " : "off")}  node04={(silent ? "SILENT" : "ok")}");

    try { await Task.Delay(intervalMs, cts.Token); }
    catch (OperationCanceledException) { break; }
}

Console.WriteLine("Simulator stopped.");
return;

async Task SendAsync(string mac, string metric, double value, TelemetryUnit unit, DateTimeOffset? timestamp = null)
{
    try
    {
        var response = await http.PostAsJsonAsync("/api/stream/packets", new DevicePacket(mac, metric, value, unit, timestamp), cts.Token);
        if (!response.IsSuccessStatusCode)
        {
            Console.WriteLine($"  ! {mac} -> HTTP {(int)response.StatusCode}");
        }
    }
    catch (OperationCanceledException) { }
    catch (Exception ex)
    {
        Console.WriteLine($"  ! {mac} send failed: {ex.Message}");
    }
}

async Task<bool> GetActuatorStateAsync(string mac)
{
    try
    {
        var state = await http.GetFromJsonAsync<DeviceStateResponse>($"/api/devices/{mac}/state", cts.Token);
        return state?.ActuatorOn ?? false;
    }
    catch (Exception)
    {
        return false;
    }
}
