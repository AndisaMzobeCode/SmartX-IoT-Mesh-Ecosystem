using SmartX.Shared.Models;

namespace SmartX.Api.Services;

// fake sensor data generator since we don't have real ESP32s for this part.
// runs on a timer and just pushes random readings for whatever sensors
// are registered, throws in the odd big spike sometimes so the anomaly
// detection / dashboard alerts actually have something to react to
public class TelemetrySimulator : BackgroundService
{
    private readonly TelemetryStore _store;
    private readonly SensorRegistry _registry;
    private readonly EngagementService _engagement;
    private readonly ILogger<TelemetrySimulator> _logger;
    private readonly bool _pushRandomData;
    private readonly Random _rng = new();

    public TelemetrySimulator(TelemetryStore store, SensorRegistry registry, EngagementService engagement, IConfiguration config, ILogger<TelemetrySimulator> logger)
    {
        // Part 2: fake data should arrive over HTTP like a real device (see SmartX.DeviceSim).
        // this old in-process generator is off by default but still seeds the 5 sensors
        _pushRandomData = config.GetValue("SmartX:InProcessSimulatorEnabled", false);
        _store = store;
        _registry = registry;
        _engagement = engagement;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        SeedDefaultSensors();

        if (!_pushRandomData)
        {
            _logger.LogInformation("In-process random data is off, waiting for devices to POST telemetry.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var anyAnomalous = false;

            foreach (var sensor in _registry.GetAll())
            {
                var batch = GenerateBatch(sensor.Category);
                _store.IngestBatch(sensor.Id, batch);

                var (isAnomalous, _) = _store.DetectAnomaly(sensor.Id);
                if (isAnomalous) anyAnomalous = true;
            }

            _engagement.RecordTick(anyAnomalous);

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (TaskCanceledException)
            {
                break;
            }
        }
    }

    private void SeedDefaultSensors()
    {
        if (_registry.GetAll().Count > 0) return;

        var seeds = new (string Mac, string Location, SensorCategory Category)[]
        {
            ("AA:BB:CC:00:00:01", "Hydroponic Farm / Zone 1 / Node 01", SensorCategory.Environmental),
            ("AA:BB:CC:00:00:02", "Hydroponic Farm / Zone 2 / Node 02", SensorCategory.Environmental),
            ("AA:BB:CC:00:00:03", "Utility Room / Sub-Zone B / Node 03", SensorCategory.PowerConsumption),
            ("AA:BB:CC:00:00:04", "Smart Grid / Feeder A / Node 04", SensorCategory.PowerConsumption),
            ("AA:BB:CC:00:00:05", "Greenhouse / Zone 1 / Node 05", SensorCategory.Actuator),
        };

        foreach (var (mac, location, category) in seeds)
        {
            _registry.Register(new SensorProfile
            {
                MacAddress = mac,
                Location = location,
                Category = category,
                IsSimulated = true
            });
        }

        _logger.LogInformation("Seeded {Count} default simulated sensors.", seeds.Length);
    }

    private double[] GenerateBatch(SensorCategory category)
    {
        var size = _rng.Next(3, 8); // ragged batch size, mimics real ESP32 publish bursts
        var batch = new double[size];

        var spike = _rng.NextDouble() < 0.08; // ~8% chance of an anomalous spike this tick

        for (var i = 0; i < size; i++)
        {
            double baseValue = category switch
            {
                SensorCategory.Environmental => 55 + _rng.NextDouble() * 10,       // soil moisture %
                SensorCategory.PowerConsumption => 400 + _rng.NextDouble() * 50,   // watts
                SensorCategory.Actuator => _rng.NextDouble() < 0.5 ? 0 : 1,        // valve state
                _ => 0
            };

            if (spike)
            {
                baseValue += category == SensorCategory.Actuator ? 0 : baseValue * (2.5 + _rng.NextDouble());
            }

            batch[i] = Math.Round(baseValue, 2);
        }

        return batch;
    }
}
