using KAnimGui.Application.ResourceBridge;

namespace KAnimGui.Mcp.ResourceBridge;

internal static class ResourceBridgeResolver
{
    public static BridgeResource Resolve(BridgeSnapshot snapshot, ResourceReference reference)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(reference);

        if (string.IsNullOrWhiteSpace(reference.Name) && string.IsNullOrWhiteSpace(reference.Id))
        {
            throw new ArgumentException("Name 或 Id 至少需要提供一个。", nameof(reference));
        }

        string? type = NormalizeType(reference.Type);
        IEnumerable<BridgeResource> resources = snapshot.Animations.Cast<BridgeResource>()
            .Concat(snapshot.Sprites);
        if (reference.IncludeOffline)
        {
            resources = resources
                .Concat(snapshot.OfflineAnimations)
                .Concat(snapshot.OfflineSprites);
        }

        List<BridgeResource> matches = resources
            .Where(resource => type is null || resource.Key.Type.ToString().Equals(type, StringComparison.OrdinalIgnoreCase))
            .Where(resource => string.IsNullOrWhiteSpace(reference.Id) ||
                               resource.Key.Id.Equals(reference.Id, StringComparison.OrdinalIgnoreCase))
            .Where(resource => string.IsNullOrWhiteSpace(reference.Name) ||
                               resource.Key.Name.Equals(reference.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();

        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new KeyNotFoundException($"未找到资源: {reference.Name ?? reference.Id}"),
            _ => throw new InvalidOperationException($"资源名称不唯一，请同时提供 Id 或 Type: {reference.Name}")
        };
    }

    public static string? NormalizeType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (value.Equals("kanim", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("sprite", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        throw new ArgumentException("Type 只能是 KAnim、Sprite 或 all。", nameof(value));
    }
}
