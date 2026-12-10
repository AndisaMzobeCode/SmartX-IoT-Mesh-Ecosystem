using SmartX.Shared.Models;

namespace SmartX.Shared.Collections;

/// <summary>
/// Self-balancing AVL Binary Search Tree keyed by UTC timestamp ticks.
/// Supports O(log n) insertion and O(log n + k) range queries for historical telemetry.
/// </summary>
public class AvlTelemetryTree
{
    private sealed class Node
    {
        public long KeyTicks { get; }
        public DateTimeOffset Timestamp { get; }
        public SensorReading Reading { get; }
        public Node? Left { get; set; }
        public Node? Right { get; set; }
        public int Height { get; set; } = 1;

        public Node(DateTimeOffset timestamp, SensorReading reading)
        {
            Timestamp = timestamp;
            KeyTicks = timestamp.UtcTicks;
            Reading = reading;
        }
    }

    private Node? _root;
    public int Count { get; private set; }
    public int Height => GetHeight(_root);
    public int RotationCount { get; private set; }

    public void Insert(DateTimeOffset timestamp, SensorReading reading)
    {
        _root = Insert(_root, timestamp, reading);
        Count++;
    }

    /// <summary>
    /// Retrieves all readings within [from, to] inclusive in ascending chronological order.
    /// Prunes entire subtrees outside [from, to], achieving O(log n + k) time complexity.
    /// </summary>
    public List<TimestampedTelemetryPoint> QueryRange(DateTimeOffset from, DateTimeOffset to)
    {
        var results = new List<TimestampedTelemetryPoint>();
        if (from > to) (from, to) = (to, from);
        QueryRange(_root, from.UtcTicks, to.UtcTicks, results);
        return results;
    }

    public List<TimestampedTelemetryPoint> GetAllSorted()
    {
        var results = new List<TimestampedTelemetryPoint>(Count);
        InOrder(_root, results);
        return results;
    }

    private Node Insert(Node? node, DateTimeOffset timestamp, SensorReading reading)
    {
        if (node is null)
            return new Node(timestamp, reading);

        var key = timestamp.UtcTicks;
        if (key < node.KeyTicks)
        {
            node.Left = Insert(node.Left, timestamp, reading);
        }
        else
        {
            node.Right = Insert(node.Right, timestamp, reading);
        }

        UpdateHeight(node);
        return Rebalance(node);
    }

    private static void QueryRange(Node? node, long minTicks, long maxTicks, List<TimestampedTelemetryPoint> acc)
    {
        if (node is null) return;

        if (node.KeyTicks > minTicks)
            QueryRange(node.Left, minTicks, maxTicks, acc);

        if (node.KeyTicks >= minTicks && node.KeyTicks <= maxTicks)
            acc.Add(new TimestampedTelemetryPoint(node.Timestamp, node.Reading.Value, "Value"));

        if (node.KeyTicks < maxTicks)
            QueryRange(node.Right, minTicks, maxTicks, acc);
    }

    private static void InOrder(Node? node, List<TimestampedTelemetryPoint> acc)
    {
        if (node is null) return;
        InOrder(node.Left, acc);
        acc.Add(new TimestampedTelemetryPoint(node.Timestamp, node.Reading.Value, "Value"));
        InOrder(node.Right, acc);
    }

    private Node Rebalance(Node node)
    {
        var balance = GetBalance(node);

        if (balance > 1 && GetBalance(node.Left) >= 0)
            return RotateRight(node);

        if (balance > 1 && GetBalance(node.Left) < 0)
        {
            node.Left = RotateLeft(node.Left!);
            return RotateRight(node);
        }

        if (balance < -1 && GetBalance(node.Right) <= 0)
            return RotateLeft(node);

        if (balance < -1 && GetBalance(node.Right) > 0)
        {
            node.Right = RotateRight(node.Right!);
            return RotateLeft(node);
        }

        return node;
    }

    private Node RotateRight(Node y)
    {
        RotationCount++;
        var x = y.Left!;
        var t2 = x.Right;

        x.Right = y;
        y.Left = t2;

        UpdateHeight(y);
        UpdateHeight(x);
        return x;
    }

    private Node RotateLeft(Node x)
    {
        RotationCount++;
        var y = x.Right!;
        var t2 = y.Left;

        y.Left = x;
        x.Right = t2;

        UpdateHeight(x);
        UpdateHeight(y);
        return y;
    }

    private static int GetHeight(Node? n) => n?.Height ?? 0;
    private static int GetBalance(Node? n) => n is null ? 0 : GetHeight(n.Left) - GetHeight(n.Right);
    private static void UpdateHeight(Node n) => n.Height = 1 + Math.Max(GetHeight(n.Left), GetHeight(n.Right));
}