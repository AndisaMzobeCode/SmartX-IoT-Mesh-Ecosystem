using SmartX.Shared.Collections;
using SmartX.Shared.Models;

namespace SmartX.Api.Services;

public class MeshTopologyService
{
    public const string GatewayMac = "AA:BB:CC:00:00:00";

    private readonly DeviceRegistry _devices;
    private readonly SensorRegistry _sensors;
    private readonly HistoricalTelemetryTreeStore _historyTrees;
    private readonly HashSet<string> _forcedOfflineMacs = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public MeshTopologyService(DeviceRegistry devices, SensorRegistry sensors, HistoricalTelemetryTreeStore historyTrees)
    {
        _devices = devices;
        _sensors = sensors;
        _historyTrees = historyTrees;
    }

    public TopologySnapshot BuildSnapshot()
    {
        lock (_gate)
        {
            var graph = BuildCurrentGraph();
            var prim = graph.ComputePrimMst(GatewayMac);
            var kruskal = graph.ComputeKruskalMst(GatewayMac);
            var bfs = graph.TraverseBfs(GatewayMac);
            var dfs = graph.TraverseDfs(GatewayMac);

            return new TopologySnapshot(
                GatewayMac: GatewayMac,
                Nodes: graph.Vertices.OrderBy(v => v.MacAddress).ToList(),
                AllLinks: graph.GetAllUniqueEdges(),
                PrimMst: prim,
                KruskalMst: kruskal,
                BfsTraversal: bfs,
                DfsTraversal: dfs,
                GeneratedAt: DateTimeOffset.UtcNow);
        }
    }

    public NodeRouteResponse TraceNodeRoute(string macAddress)
    {
        lock (_gate)
        {
            var graph = BuildCurrentGraph();
            return graph.FindRouteToGateway(macAddress.Trim(), GatewayMac);
        }
    }

    public TraversalResult RunTraversal(string algorithm, string? rootMac = null)
    {
        lock (_gate)
        {
            var graph = BuildCurrentGraph();
            var start = string.IsNullOrWhiteSpace(rootMac) ? GatewayMac : rootMac.Trim();
            return string.Equals(algorithm, "DFS", StringComparison.OrdinalIgnoreCase)
                ? graph.TraverseDfs(start)
                : graph.TraverseBfs(start);
        }
    }

    public bool ToggleSimulatedOutage(string macAddress)
    {
        lock (_gate)
        {
            if (string.Equals(macAddress, GatewayMac, StringComparison.OrdinalIgnoreCase))
                return false;

            if (!_forcedOfflineMacs.Remove(macAddress))
                _forcedOfflineMacs.Add(macAddress);

            return true;
        }
    }

    public void ResetOutages()
    {
        lock (_gate)
        {
            _forcedOfflineMacs.Clear();
        }
    }

    private MeshNetworkGraph BuildCurrentGraph()
    {
        var graph = new MeshNetworkGraph();

        // Central ESP-NOW / Thread Border Router Gateway
        graph.AddOrUpdateVertex(new MeshVertex(
            MacAddress: GatewayMac,
            SensorId: "gw-root",
            Label: "Central Gateway (Border Router)",
            Location: "Server Rack / Core Gateway",
            Subnet: "10.24.0.0/24",
            Category: SensorCategory.Actuator,
            Online: true,
            IsGateway: true,
            X: 430,
            Y: 65,
            LastValue: null));

        // Predefined coordinates for clean SVG topology rendering
        var layout = new Dictionary<string, (double X, double Y, string Subnet, string ShortName)>(StringComparer.OrdinalIgnoreCase)
        {
            ["AA:BB:CC:00:00:01"] = (170, 185, "Subnet-A (Hydroponics)", "Node 01 · Moisture A"),
            ["AA:BB:CC:00:00:02"] = (340, 310, "Subnet-A (Hydroponics)", "Node 02 · Moisture B"),
            ["AA:BB:CC:00:00:03"] = (690, 185, "Subnet-B (Power Grid)", "Node 03 · Power Meter A"),
            ["AA:BB:CC:00:00:04"] = (540, 310, "Subnet-B (Power Grid)", "Node 04 · Feeder B"),
            ["AA:BB:CC:00:00:05"] = (130, 325, "Subnet-A (Hydroponics)", "Node 05 · Pump Relay")
        };

        var allDevices = _devices.GetAll();
        var extraIndex = 0;

        foreach (var profile in _sensors.GetAll())
        {
            _historyTrees.SeedHistoryIfEmpty(profile);
        }

        foreach (var dev in allDevices)
        {
            if (string.Equals(dev.MacAddress, GatewayMac, StringComparison.OrdinalIgnoreCase)) continue;

            var isForcedDown = _forcedOfflineMacs.Contains(dev.MacAddress);
            // Treat nodes with recent packets or simulated seed status as online unless forced offline
            var effectiveOnline = !isForcedDown && (dev.Online || dev.PacketCount == 0);

            if (!layout.TryGetValue(dev.MacAddress, out var pos))
            {
                extraIndex++;
                pos = (160 + (extraIndex * 140) % 580, 390, "Subnet-C (Dynamic)", $"Node {dev.SensorId}");
            }

            graph.AddOrUpdateVertex(new MeshVertex(
                MacAddress: dev.MacAddress,
                SensorId: dev.SensorId,
                Label: pos.ShortName,
                Location: dev.Location,
                Subnet: pos.Subnet,
                Category: dev.Category,
                Online: effectiveOnline,
                IsGateway: false,
                X: pos.X,
                Y: pos.Y,
                LastValue: dev.LastValue));
        }

        // Physical mesh RF links (power cost in mW, signal strength in dBm)
        // Notice redundant triangular paths so the mesh self-heals if Node 01 or Node 03 drops out
        graph.AddUndirectedEdge(GatewayMac, "AA:BB:CC:00:00:01", 12.4, -54);
        graph.AddUndirectedEdge(GatewayMac, "AA:BB:CC:00:00:03", 14.1, -57);
        graph.AddUndirectedEdge(GatewayMac, "AA:BB:CC:00:00:02", 28.5, -72); // Higher-power backup link
        graph.AddUndirectedEdge(GatewayMac, "AA:BB:CC:00:00:04", 26.8, -70); // Higher-power backup link

        graph.AddUndirectedEdge("AA:BB:CC:00:00:01", "AA:BB:CC:00:00:02", 8.2, -48);
        graph.AddUndirectedEdge("AA:BB:CC:00:00:01", "AA:BB:CC:00:00:05", 9.5, -51);
        graph.AddUndirectedEdge("AA:BB:CC:00:00:02", "AA:BB:CC:00:00:05", 11.0, -53);
        graph.AddUndirectedEdge("AA:BB:CC:00:00:02", "AA:BB:CC:00:00:04", 15.6, -61); // Cross-subnet bridge
        graph.AddUndirectedEdge("AA:BB:CC:00:00:03", "AA:BB:CC:00:00:04", 7.9, -46);

        // Connect any dynamically registered sensors to the nearest mesh relay
        foreach (var v in graph.Vertices.Where(v => !layout.ContainsKey(v.MacAddress) && !v.IsGateway))
        {
            graph.AddUndirectedEdge(v.MacAddress, "AA:BB:CC:00:00:02", 16.0, -62);
            graph.AddUndirectedEdge(v.MacAddress, "AA:BB:CC:00:00:04", 18.2, -65);
        }

        return graph;
    }
}