using System.ComponentModel;
using KAnimGui.Application.ResourceBridge;
using ModelContextProtocol.Server;

namespace KAnimGui.Mcp.ResourceBridge;

[McpServerToolType]
public sealed class ResourceBridgeTools
{
    private readonly IResourceBridgeClient resourceBridgeClient;

    public ResourceBridgeTools(IResourceBridgeClient resourceBridgeClient)
    {
        this.resourceBridgeClient = resourceBridgeClient ?? throw new ArgumentNullException(nameof(resourceBridgeClient));
    }

    [McpServerTool(
        Name = "list_oni_resources",
        Title = "List ONI resources",
        Destructive = false,
        Idempotent = true,
        ReadOnly = true,
        UseStructuredContent = true)]
    [Description("查询本机 ONI 资源桥中的 KAnim 和 Sprite 资源，可按名称、Bundle 或类型筛选。")]
    public async Task<ResourceSearchResponse> ListResourcesAsync(
        ResourceSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        int limit = Math.Clamp(request.Limit, 1, 500);
        string query = request.Query?.Trim() ?? string.Empty;
        string? type = NormalizeType(request.Type);

        try
        {
            BridgeSnapshot snapshot = await resourceBridgeClient
                .GetSnapshotAsync(cancellationToken)
                .ConfigureAwait(false);
            IEnumerable<BridgeResource> resources = snapshot.Animations;
            if (request.IncludeOffline)
            {
                resources = resources.Concat(snapshot.OfflineAnimations);
            }

            resources = resources
                .Cast<BridgeResource>()
                .Concat(snapshot.Sprites);
            if (request.IncludeOffline)
            {
                resources = resources.Concat(snapshot.OfflineSprites);
            }

            List<ResourceSummary> matches = resources
                .Where(resource => type is null || resource.Key.Type.ToString().Equals(type, StringComparison.OrdinalIgnoreCase))
                .Where(resource => Matches(resource, query))
                .OrderBy(resource => resource.Key.Name, StringComparer.OrdinalIgnoreCase)
                .Select(ToSummary)
                .ToList();

            return new ResourceSearchResponse(true, null, matches.Count, matches.Take(limit).ToList());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new ResourceSearchResponse(false, ex.Message, 0, []);
        }
    }

    private static bool Matches(BridgeResource resource, string query)
    {
        if (query.Length == 0)
        {
            return true;
        }

        return resource.Key.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               resource.Key.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               resource.Bundle?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
    }

    private static ResourceSummary ToSummary(BridgeResource resource) => resource switch
    {
        BridgeAnimationResource animation => new(
            "KAnim",
            animation.Key.Source.ToString(),
            animation.Key.Id,
            animation.Key.Name,
            animation.Bundle,
            animation.AnimationCount,
            animation.FrameCount,
            animation.ElementCount,
            null,
            null),
        BridgeSpriteResource sprite => new(
            "Sprite",
            sprite.Key.Source.ToString(),
            sprite.Key.Id,
            sprite.Key.Name,
            sprite.Bundle,
            null,
            null,
            null,
            sprite.Width,
            sprite.Height),
        _ => throw new ArgumentOutOfRangeException(nameof(resource))
    };

    private static string? NormalizeType(string? value)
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
