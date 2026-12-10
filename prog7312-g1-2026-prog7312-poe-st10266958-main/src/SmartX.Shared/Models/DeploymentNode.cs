namespace SmartX.Shared.Models;

// one node in the deployment tree, e.g. Facility -> Zone -> Sub-Zone -> Device
// checked recursively in RecursiveDeploymentValidator
public class DeploymentNode
{
    public required string Name { get; init; }
    public string? DeviceMac { get; init; }
    public List<DeploymentNode> Children { get; init; } = new();
}

public record DeploymentValidationResult(bool IsValid, List<string> Errors, int MaxDepthReached);
