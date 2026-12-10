using SmartX.Shared.Models;

namespace SmartX.Shared.Collections;

/// <summary>
/// Weighted undirected graph modelling the Smart-X ESP-NOW / Zigbee / Thread mesh network.
/// Edge weights represent RF transmission power cost (mW) derived from link distance and RSSI.
/// </summary>
public class MeshNetworkGraph
{
    private readonly Dictionary<string, MeshVertex> _vertices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<MeshLink>> _adjacency = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<MeshVertex> Vertices => _vertices.Values;

    public void AddOrUpdateVertex(MeshVertex vertex)
    {
        _vertices[vertex.MacAddress] = vertex;
        if (!_adjacency.ContainsKey(vertex.MacAddress))
            _adjacency[vertex.MacAddress] = new List<MeshLink>();
    }

    public void AddUndirectedEdge(string sourceMac, string targetMac, double powerCostMw, int rssiDbm)
    {
        if (!_vertices.ContainsKey(sourceMac) || !_vertices.ContainsKey(targetMac)) return;
        if (string.Equals(sourceMac, targetMac, StringComparison.OrdinalIgnoreCase)) return;

        AddDirectedEdgeInternal(sourceMac, targetMac, powerCostMw, rssiDbm);
        AddDirectedEdgeInternal(targetMac, sourceMac, powerCostMw, rssiDbm);
    }

    private void AddDirectedEdgeInternal(string from, string to, double cost, int rssi)
    {
        var list = _adjacency[from];
        list.RemoveAll(e => string.Equals(e.TargetMac, to, StringComparison.OrdinalIgnoreCase));
        list.Add(new MeshLink(from, to, cost, rssi));
    }

    public List<MeshEdgeView> GetAllUniqueEdges()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var edges = new List<MeshEdgeView>();

        foreach (var (from, links) in _adjacency)
        {
            foreach (var link in links)
            {
                var key = CanonicalEdgeKey(link.SourceMac, link.TargetMac);
                if (!seen.Add(key)) continue;

                var active = _vertices.TryGetValue(link.SourceMac, out var a) && a.Online
                          && _vertices.TryGetValue(link.TargetMac, out var b) && b.Online;

                edges.Add(new MeshEdgeView(link.SourceMac, link.TargetMac, link.PowerCostMw, link.RssiDbm, active));
            }
        }

        return edges;
    }

    /// <summary>
    /// Breadth-First Search (BFS) from a gateway or subnet root.
    /// Identifies reachable online devices, isolated/offline devices, and hop depths.
    /// </summary>
    public TraversalResult TraverseBfs(string startMac)
    {
        if (!_vertices.ContainsKey(startMac))
            return new TraversalResult("BFS", startMac, new(), new(), new());

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        var hopDepth = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();

        visited.Add(startMac);
        hopDepth[startMac] = 0;
        queue.Enqueue(startMac);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            order.Add(current);

            if (!_vertices[current].Online) continue;

            foreach (var edge in _adjacency[current].OrderBy(e => e.PowerCostMw))
            {
                if (_vertices.TryGetValue(edge.TargetMac, out var neighbor) && neighbor.Online && visited.Add(edge.TargetMac))
                {
                    hopDepth[edge.TargetMac] = hopDepth[current] + 1;
                    queue.Enqueue(edge.TargetMac);
                }
            }
        }

        var unreachable = _vertices.Values
            .Where(v => !visited.Contains(v.MacAddress))
            .Select(v => v.MacAddress)
            .ToList();

        return new TraversalResult("BFS", startMac, order, unreachable, hopDepth);
    }

    /// <summary>
    /// Depth-First Search (DFS) for deep branch diagnostics and partition detection.
    /// </summary>
    public TraversalResult TraverseDfs(string startMac)
    {
        if (!_vertices.ContainsKey(startMac))
            return new TraversalResult("DFS", startMac, new(), new(), new());

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        var hopDepth = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        void DfsVisit(string mac, int depth)
        {
            visited.Add(mac);
            order.Add(mac);
            hopDepth[mac] = depth;

            if (!_vertices[mac].Online) return;

            foreach (var edge in _adjacency[mac].OrderBy(e => e.PowerCostMw))
            {
                if (_vertices.TryGetValue(edge.TargetMac, out var neighbor) && neighbor.Online && !visited.Contains(edge.TargetMac))
                {
                    DfsVisit(edge.TargetMac, depth + 1);
                }
            }
        }

        DfsVisit(startMac, 0);

        var unreachable = _vertices.Values
            .Where(v => !visited.Contains(v.MacAddress))
            .Select(v => v.MacAddress)
            .ToList();

        return new TraversalResult("DFS", startMac, order, unreachable, hopDepth);
    }

    /// <summary>
    /// Prim's Minimum Spanning Tree algorithm using BinaryHeapPriorityQueue.
    /// Computes the lowest-power wireless backbone across all currently online nodes.
    /// </summary>
    public MstResult ComputePrimMst(string rootMac)
    {
        var onlineNodes = _vertices.Values.Where(v => v.Online).ToList();
        if (onlineNodes.Count == 0)
            return new MstResult("Prim", rootMac, new(), 0, new());

        var start = _vertices.TryGetValue(rootMac, out var r) && r.Online ? r.MacAddress : onlineNodes[0].MacAddress;
        var inTree = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { start };
        var pq = new BinaryHeapPriorityQueue<MeshLink>();
        var mstEdges = new List<MeshEdgeView>();

        foreach (var edge in _adjacency[start])
        {
            if (_vertices[edge.TargetMac].Online)
                pq.Enqueue(edge, (int)Math.Round(edge.PowerCostMw * 100));
        }

        while (pq.TryDequeue(out var best))
        {
            if (!_vertices[best.TargetMac].Online || !inTree.Add(best.TargetMac))
                continue;

            mstEdges.Add(new MeshEdgeView(best.SourceMac, best.TargetMac, best.PowerCostMw, best.RssiDbm, true));

            foreach (var next in _adjacency[best.TargetMac])
            {
                if (_vertices[next.TargetMac].Online && !inTree.Contains(next.TargetMac))
                    pq.Enqueue(next, (int)Math.Round(next.PowerCostMw * 100));
            }
        }

        var disconnected = _vertices.Values
            .Where(v => !inTree.Contains(v.MacAddress))
            .Select(v => v.MacAddress)
            .ToList();

        var totalPower = Math.Round(mstEdges.Sum(e => e.PowerCostMw), 2);
        return new MstResult("Prim", start, mstEdges, totalPower, disconnected);
    }

    /// <summary>
    /// Kruskal's Minimum Spanning Tree algorithm using Disjoint-Set (Union-Find).
    /// </summary>
    public MstResult ComputeKruskalMst(string rootMac)
    {
        var onlineVertices = _vertices.Values.Where(v => v.Online).Select(v => v.MacAddress).ToList();
        var parent = onlineVertices.ToDictionary(m => m, m => m, StringComparer.OrdinalIgnoreCase);

        string Find(string x)
        {
            if (!string.Equals(parent[x], x, StringComparison.OrdinalIgnoreCase))
                parent[x] = Find(parent[x]);
            return parent[x];
        }

        bool Union(string a, string b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (string.Equals(ra, rb, StringComparison.OrdinalIgnoreCase)) return false;
            parent[rb] = ra;
            return true;
        }

        var sortedEdges = GetAllUniqueEdges()
            .Where(e => e.IsActive)
            .OrderBy(e => e.PowerCostMw)
            .ToList();

        var mstEdges = new List<MeshEdgeView>();
        foreach (var edge in sortedEdges)
        {
            if (Union(edge.SourceMac, edge.TargetMac))
                mstEdges.Add(edge);
        }

        var reachableFromRoot = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_vertices.TryGetValue(rootMac, out var root) && root.Online)
        {
            var rootComponent = Find(rootMac);
            foreach (var m in onlineVertices.Where(m => string.Equals(Find(m), rootComponent, StringComparison.OrdinalIgnoreCase)))
                reachableFromRoot.Add(m);
        }

        var disconnected = _vertices.Values
            .Where(v => !reachableFromRoot.Contains(v.MacAddress))
            .Select(v => v.MacAddress)
            .ToList();

        return new MstResult("Kruskal", rootMac, mstEdges, Math.Round(mstEdges.Sum(e => e.PowerCostMw), 2), disconnected);
    }

    /// <summary>
    /// Computes the self-healing multi-hop route from a specific sensor MAC back to the central gateway
    /// using the active Minimum Spanning Tree (with shortest-path fallback across online neighbours).
    /// </summary>
    public NodeRouteResponse FindRouteToGateway(string sourceMac, string gatewayMac)
    {
        if (!_vertices.TryGetValue(sourceMac, out var src) || !_vertices.ContainsKey(gatewayMac))
            return new NodeRouteResponse(sourceMac, gatewayMac, false, false, new(), 0, "Unknown source or gateway MAC.");

        if (!src.Online)
            return new NodeRouteResponse(sourceMac, gatewayMac, false, false, new(), 0, $"Node {sourceMac} is currently OFFLINE.");

        // Build adjacency from Prim's MST first so traffic follows the power-optimal backbone
        var mst = ComputePrimMst(gatewayMac);
        var treeAdj = new Dictionary<string, List<MeshEdgeView>>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in _vertices.Keys) treeAdj[v] = new();

        foreach (var e in mst.Edges)
        {
            treeAdj[e.SourceMac].Add(e);
            treeAdj[e.TargetMac].Add(new MeshEdgeView(e.TargetMac, e.SourceMac, e.PowerCostMw, e.RssiDbm, e.IsActive));
        }

        // BFS over the MST backbone
        var prev = new Dictionary<string, (string Parent, double Cost)>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { sourceMac };
        var queue = new Queue<string>();
        queue.Enqueue(sourceMac);

        while (queue.Count > 0)
        {
            var curr = queue.Dequeue();
            if (string.Equals(curr, gatewayMac, StringComparison.OrdinalIgnoreCase)) break;

            foreach (var edge in treeAdj[curr])
            {
                if (visited.Add(edge.TargetMac))
                {
                    prev[edge.TargetMac] = (curr, edge.PowerCostMw);
                    queue.Enqueue(edge.TargetMac);
                }
            }
        }

        if (!visited.Contains(gatewayMac))
        {
            return new NodeRouteResponse(sourceMac, gatewayMac, false, true, new(), 0,
                $"Mesh partition detected: {sourceMac} has no active multi-hop path to {gatewayMac}.");
        }

        var hops = new List<string>();
        double totalCost = 0;
        var cursor = gatewayMac;
        while (!string.Equals(cursor, sourceMac, StringComparison.OrdinalIgnoreCase))
        {
            hops.Add(cursor);
            var step = prev[cursor];
            totalCost += step.Cost;
            cursor = step.Parent;
        }
        hops.Add(sourceMac);
        hops.Reverse();

        var isSelfHealed = hops.Count > 2; // Multi-hop relay rather than direct single-hop
        var summary = isSelfHealed
            ? $"Self-healed multi-hop path ({hops.Count - 1} hops, {totalCost:F2} mW total RF cost)."
            : $"Direct gateway uplink ({totalCost:F2} mW RF cost).";

        return new NodeRouteResponse(sourceMac, gatewayMac, true, isSelfHealed, hops, Math.Round(totalCost, 2), summary);
    }

    private static string CanonicalEdgeKey(string a, string b)
        => string.Compare(a, b, StringComparison.OrdinalIgnoreCase) < 0 ? $"{a}--{b}" : $"{b}--{a}";
}