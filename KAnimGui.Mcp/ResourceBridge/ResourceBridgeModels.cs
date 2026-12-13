namespace KAnimGui.Mcp.ResourceBridge;

public sealed record ResourceSearchRequest(
    string? Query = null,
    string? Type = null,
    bool IncludeOffline = false,
    int Limit = 50,
    int Offset = 0,
    string? Source = null);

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
    IReadOnlyList<ResourceSummary> Resources,
    int? NextOffset = null);

public sealed record ResourceReference(
    string? Name = null,
    string? Type = null,
    string? Id = null,
    bool IncludeOffline = false,
    string? Source = null)
{
    internal string Label => string.IsNullOrWhiteSpace(Name) ? Id ?? string.Empty : Name;
}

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
