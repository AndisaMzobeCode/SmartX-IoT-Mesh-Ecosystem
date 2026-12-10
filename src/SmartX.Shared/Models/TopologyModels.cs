namespace SmartX.Shared.Models;

public record MeshVertex(
    string MacAddress,
    string SensorId,
    string Label,
    string Location,
    string Subnet,
    SensorCategory Category,
    bool Online,
    bool IsGateway,
    double X,
    double Y,
    double? LastValue);

public record MeshLink(string SourceMac, string TargetMac, double PowerCostMw, int RssiDbm);

public record MeshEdgeView(
    string SourceMac,
    string TargetMac,
    double PowerCostMw,
    int RssiDbm,
    bool IsActive);

public record TraversalResult(
    string Algorithm,
    string RootMac,
    List<string> VisitOrder,
    List<string> UnreachableMacs,
    Dictionary<string, int> HopDepths);

public record MstResult(
    string Algorithm,
    string RootMac,
    List<MeshEdgeView> Edges,
    double TotalPowerCostMw,
    List<string> DisconnectedMacs);

public record NodeRouteResponse(
    string SourceMac,
    string GatewayMac,
    bool Reachable,
    bool IsMultiHop,
    List<string> HopPath,
    double TotalPowerCostMw,
    string StatusMessage);

public record TimestampedTelemetryPoint(
    DateTimeOffset Timestamp,
    double Value,
    string Unit);

public record HistoricalRangeResponse(
    string SensorId,
    string MacAddress,
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    int TotalTreeNodes,
    int TreeHeight,
    int AvlRotations,
    List<TimestampedTelemetryPoint> Points);

public record TopologySnapshot(
    string GatewayMac,
    List<MeshVertex> Nodes,
    List<MeshEdgeView> AllLinks,
    MstResult PrimMst,
    MstResult KruskalMst,
    TraversalResult BfsTraversal,
    TraversalResult DfsTraversal,
    DateTimeOffset GeneratedAt);