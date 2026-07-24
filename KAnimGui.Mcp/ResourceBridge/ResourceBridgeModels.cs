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

public sealed record ResourceReference(
    string Name,
    string? Type = null,
    string? Id = null,
    bool IncludeOffline = false);

public sealed record ResourcePreviewResponse(
    bool Succeeded,
    string Name,
    int Width,
    int Height,
    string? PngBase64,
    string? ErrorMessage);

public sealed record ResourceExportResponse(
    bool Succeeded,
    string Name,
    string? PngPath,
    string? AnimPath,
    string? BuildPath,
    string? ErrorMessage);
