namespace KAnimGui.Mcp.Conversion;

public sealed record KanimToScmlToolRequest(
    string PngPath,
    string AnimPath,
    string BuildPath,
    string OutputDirectory,
    bool StrictOrder = false,
    bool StrictMode = false);

public sealed record ScmlToKanimToolRequest(
    string ScmlPath,
    string OutputDirectory,
    bool Interpolate = false,
    bool Debone = false);

public sealed record McpConversionResponse(
    bool Succeeded,
    string? OutputDirectory,
    string? ErrorMessage,
    bool UsedBuiltInKernel,
    bool WasCanceled,
    IReadOnlyList<string> Messages);
