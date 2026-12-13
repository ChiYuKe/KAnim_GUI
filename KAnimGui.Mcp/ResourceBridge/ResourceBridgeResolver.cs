using KAnimGui.Application.ResourceBridge;

namespace KAnimGui.Mcp.ResourceBridge;

internal static class ResourceBridgeResolver
{
    public static bool IsToolError(Exception error, CancellationToken token) =>
        !token.IsCancellationRequested && error is HttpRequestException or IOException or
            InvalidOperationException or OperationCanceledException or System.Text.Json.JsonException or
            ArgumentException or KeyNotFoundException or UnauthorizedAccessException;

    public static async Task<(BridgeSnapshot Snapshot, BridgeResource Resource)> ResolveAsync(
        IResourceBridgeClient client, ResourceReference reference, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(reference.Name) && string.IsNullOrWhiteSpace(reference.Id))
        {
            throw new ArgumentException("Name 或 Id 至少需要提供一个。");
        }

        var (snapshot, resources) = await QueryAsync(client, reference.Type, reference.Source, reference.IncludeOffline, token)
            .ConfigureAwait(false);
        var matches = resources
            .Where(resource => string.IsNullOrWhiteSpace(reference.Id) ||
                               resource.Key.Id.Equals(reference.Id, StringComparison.OrdinalIgnoreCase))
            .Where(resource => string.IsNullOrWhiteSpace(reference.Name) ||
                               resource.Key.Name.Equals(reference.Name, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToList();

        return matches.Count switch
        {
            1 => (snapshot, matches[0]),
            0 => throw new KeyNotFoundException($"未找到资源 {reference.Label}"),
            _ => throw new InvalidOperationException($"资源 {reference.Label} 不唯一，请提供 list_oni_resources 返回的 Id、Type 和 Source。")
        };
    }

    public static async Task<(BridgeSnapshot Snapshot, IEnumerable<BridgeResource> Resources)> QueryAsync(
        IResourceBridgeClient client, string? type, string? source, bool includeOffline, CancellationToken token)
    {
        BridgeResourceType? resourceType = type?.Trim().ToLowerInvariant() switch
        {
            null or "" or "all" => null,
            "kanim" => BridgeResourceType.KAnim,
            "sprite" => BridgeResourceType.Sprite,
            _ => throw new ArgumentException("Type 只能是 KAnim、Sprite 或 all。")
        };
        BridgeResourceSource? resourceSource = source?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "loaded" => BridgeResourceSource.Loaded,
            "offline" => BridgeResourceSource.Offline,
            "runtime" => BridgeResourceSource.Runtime,
            _ => throw new ArgumentException("Source 只能是 Loaded、Offline 或 Runtime。")
        };
        token.ThrowIfCancellationRequested();
        BridgeSnapshot snapshot = await client.GetSnapshotAsync(token).ConfigureAwait(false);
        IEnumerable<BridgeResource> resources = snapshot.Animations.Cast<BridgeResource>().Concat(snapshot.Sprites);
        if (includeOffline || resourceSource == BridgeResourceSource.Offline)
        {
            resources = resources.Concat(snapshot.OfflineAnimations).Concat(snapshot.OfflineSprites);
        }
        return (snapshot, resources.Where(resource =>
            (resourceType is null || resource.Key.Type == resourceType) &&
            (resourceSource is null || resource.Key.Source == resourceSource)));
    }
}
