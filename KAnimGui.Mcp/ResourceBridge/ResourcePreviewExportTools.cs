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
    [Description("获取 ONI 资源的 PNG Base64 预览。提供 name 或 id，同名时可指定 type 和 source。")]
    public async Task<ResourcePreviewResponse> PreviewAsync(
        ResourceReference reference,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        try
        {
            var (snapshot, resource) = await ResourceBridgeResolver.ResolveAsync(resourceBridgeClient, reference, cancellationToken)
                .ConfigureAwait(false);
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
        catch (Exception ex) when (ResourceBridgeResolver.IsToolError(ex, cancellationToken))
        {
            return new ResourcePreviewResponse(false, reference.Label, 0, 0, null, ex.Message);
        }
    }

    [McpServerTool(
        Name = "export_oni_resource",
        Title = "Export ONI resource",
        Destructive = true,
        Idempotent = false,
        ReadOnly = false,
        UseStructuredContent = true)]
    [Description("将 ONI 资源导出到本地目录。提供 name 或 id，同名时可指定 type 和 source。")]
    public async Task<ResourceExportResponse> ExportAsync(
        ResourceReference reference,
        string? outputDirectory = null,
        BridgeExportLayout layout = BridgeExportLayout.Grouped,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        try
        {
            string? normalizedOutput = string.IsNullOrWhiteSpace(outputDirectory)
                ? null
                : McpInputValidator.OutputDirectory(outputDirectory);
            var (snapshot, resource) = await ResourceBridgeResolver.ResolveAsync(resourceBridgeClient, reference, cancellationToken)
                .ConfigureAwait(false);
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
        catch (Exception ex) when (ResourceBridgeResolver.IsToolError(ex, cancellationToken))
        {
            return new ResourceExportResponse(false, reference.Label, null, null, null, ex.Message);
        }
    }
}
