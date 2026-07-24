using System.ComponentModel;
using KAnimGui.Application.ResourceBridge;
using KAnimGui.Mcp.Conversion;
using ModelContextProtocol.Server;

namespace KAnimGui.Mcp.ResourceBridge;

[McpServerToolType]
public sealed class ResourcePreviewExportTools
{
    private readonly IResourceBridgeClient resourceBridgeClient;
    private readonly IResourceBridgeExportService exportService;

    public ResourcePreviewExportTools(
        IResourceBridgeClient resourceBridgeClient,
        IResourceBridgeExportService exportService)
    {
        this.resourceBridgeClient = resourceBridgeClient ?? throw new ArgumentNullException(nameof(resourceBridgeClient));
        this.exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
    }

    [McpServerTool(
        Name = "preview_oni_resource",
        Title = "Preview ONI resource",
        Destructive = false,
        Idempotent = true,
        ReadOnly = true,
        UseStructuredContent = true)]
    [Description("获取 ONI 资源的 PNG 预览，并以 Base64 返回。")]
    public async Task<ResourcePreviewResponse> PreviewAsync(
        ResourceReference reference,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        BridgeSnapshot snapshot = await resourceBridgeClient
            .GetSnapshotAsync(cancellationToken)
            .ConfigureAwait(false);
        BridgeResource resource = ResourceBridgeResolver.Resolve(snapshot, reference);

        try
        {
            if (resource is BridgeSpriteResource sprite)
            {
                BridgeSpritePackage package = await resourceBridgeClient
                    .GetSpritePackageAsync(snapshot.BaseUrl, sprite.Key, cancellationToken)
                    .ConfigureAwait(false);
                return new ResourcePreviewResponse(package.Ok, package.Name, package.Width, package.Height, package.PngBytes, package.Error);
            }

            BridgePreview preview = await resourceBridgeClient
                .GetPreviewAsync(snapshot.BaseUrl, resource.Key, cancellationToken)
                .ConfigureAwait(false);
            return new ResourcePreviewResponse(preview.Ok, preview.Name, preview.Width, preview.Height, preview.PngBytes, preview.Error);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new ResourcePreviewResponse(false, resource.Key.Name, 0, 0, null, ex.Message);
        }
    }

    [McpServerTool(
        Name = "export_oni_resource",
        Title = "Export ONI resource",
        Destructive = true,
        Idempotent = false,
        ReadOnly = false,
        UseStructuredContent = true)]
    [Description("将指定 ONI 资源导出到本地目录。")]
    public async Task<ResourceExportResponse> ExportAsync(
        ResourceReference reference,
        string? outputDirectory = null,
        BridgeExportLayout layout = BridgeExportLayout.Grouped,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        BridgeSnapshot snapshot = await resourceBridgeClient
            .GetSnapshotAsync(cancellationToken)
            .ConfigureAwait(false);
        BridgeResource resource = ResourceBridgeResolver.Resolve(snapshot, reference);
        string? normalizedOutput = string.IsNullOrWhiteSpace(outputDirectory)
            ? null
            : McpInputValidator.OutputDirectory(outputDirectory);

        try
        {
            BridgeExportRequest request;
            if (resource is BridgeSpriteResource)
            {
                BridgeSpritePackage package = await resourceBridgeClient
                    .GetSpritePackageAsync(snapshot.BaseUrl, resource.Key, cancellationToken)
                    .ConfigureAwait(false);
                request = new BridgeExportRequest(resource, SpritePackage: package, Layout: layout, OutputDirectory: normalizedOutput);
            }
            else
            {
                BridgeKAnimPackage package = await resourceBridgeClient
                    .GetKAnimPackageAsync(snapshot.BaseUrl, resource.Key, cancellationToken)
                    .ConfigureAwait(false);
                request = new BridgeExportRequest(resource, KAnimPackage: package, Layout: layout, OutputDirectory: normalizedOutput);
            }

            ExportArtifact artifact = await exportService
                .ExportAsync(request, cancellationToken)
                .ConfigureAwait(false);
            return new ResourceExportResponse(true, resource.Key.Name, artifact.PngPath, artifact.AnimPath, artifact.BuildPath, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException)
        {
            return new ResourceExportResponse(false, resource.Key.Name, null, null, null, ex.Message);
        }
    }
}
