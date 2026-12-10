using SmartX.Shared.Models;

namespace SmartX.Api.Services;


// Recursively walks a nested deployment / configuration tree

public static class RecursiveDeploymentValidator
{
    public static DeploymentValidationResult Validate(DeploymentNode root, int maxDepth = 12)
    {
        var errors = new List<string>();
        var path = new List<string>();
        var deepest = Walk(root, depth: 0, maxDepth, errors, path);
        return new DeploymentValidationResult(errors.Count == 0, errors, deepest);
    }

    /// <summary>
    /// Recursive step. Base cases: (1) an unnamed node, (2) a leaf node
    /// missing a device MAC, (3) depth exceeding maxDepth — each of
    /// these stops descending that branch instead of recursing further.
    /// </summary>
    private static int Walk(DeploymentNode node, int depth, int maxDepth, List<string> errors, List<string> path)
    {
        path.Add(string.IsNullOrWhiteSpace(node.Name) ? "(unnamed)" : node.Name);
        var currentPath = string.Join(" -> ", path);
        var deepest = depth;

        if (string.IsNullOrWhiteSpace(node.Name))
        {
            errors.Add($"Node at '{currentPath}' has no name.");
        }

        if (depth > maxDepth)
        {
            errors.Add($"Deployment tree exceeds max depth ({maxDepth}) at '{currentPath}'.");
            path.RemoveAt(path.Count - 1);
            return deepest; // base case: stop recursing down this branch
        }

        if (node.Children.Count == 0)
        {
            // Base case: leaf node MUST be a physical/simulated device.
            if (string.IsNullOrWhiteSpace(node.DeviceMac))
            {
                errors.Add($"Leaf node '{currentPath}' has no associated device MAC address.");
            }
        }
        else
        {
            foreach (var child in node.Children)
            {
                var childDepth = Walk(child, depth + 1, maxDepth, errors, path);
                if (childDepth > deepest) deepest = childDepth;
            }
        }

        path.RemoveAt(path.Count - 1);
        return deepest;
    }
}
