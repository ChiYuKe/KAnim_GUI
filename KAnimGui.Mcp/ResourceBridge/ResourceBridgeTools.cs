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
    [Description("按名称、ID 或 Bundle 搜索 ONI 资源。type 为 KAnim、Sprite 或 all，source 可指定 Loaded、Offline 或 Runtime。limit 默认 50，最大 500。将 nextOffset 传给 offset 翻页。")]
    public async Task<ResourceSearchResponse> ListResourcesAsync(
        ResourceSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        int limit = Math.Clamp(request.Limit, 1, 500);
        string query = request.Query?.Trim() ?? string.Empty;

        try
        {
            if (request.Offset < 0) throw new ArgumentException("Offset 不能为负数。");
            var (_, resources) = await ResourceBridgeResolver.QueryAsync(resourceBridgeClient,
                request.Type, request.Source, request.IncludeOffline, cancellationToken).ConfigureAwait(false);
            var matches = resources
                .Where(resource => Matches(resource, query))
                .OrderBy(resource => resource.Key.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(resource => resource.Key.Type)
                .ThenBy(resource => resource.Key.Source)
                .ThenBy(resource => resource.Key.Id, StringComparer.Ordinal)
                .ToList();

            var page = matches.Skip(request.Offset).Take(limit).Select(ToSummary).ToList();
            int end = request.Offset + page.Count;
            return new ResourceSearchResponse(true, null, matches.Count, page, end < matches.Count ? end : null);
        }
        catch (Exception ex) when (ResourceBridgeResolver.IsToolError(ex, cancellationToken))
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
}
