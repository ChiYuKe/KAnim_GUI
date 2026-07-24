namespace KAnimGui.Mcp.ResourceBridge;

public sealed record ResourceSearchRequest(
    string? Query = null,
    string? Type = null,
    bool IncludeOffline = false,
    int Limit = 50);

public sealed record ResourceSummary(
    string Type,
    string Source,
    string Id,
    string Name,
    string? Bundle,
    int? AnimationCount,
    int? FrameCount,
    int? ElementCount,
    int? Width,
    int? Height);

public sealed record ResourceSearchResponse(
    bool Succeeded,
    string? ErrorMessage,
    int TotalMatches,
    IReadOnlyList<ResourceSummary> Resources);
