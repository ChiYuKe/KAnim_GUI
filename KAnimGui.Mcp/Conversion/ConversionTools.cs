using System.ComponentModel;
using KAnimGui.Application.Conversion;
using ModelContextProtocol.Server;

namespace KAnimGui.Mcp.Conversion;

[McpServerToolType]
public sealed class ConversionTools
{
    private readonly IConversionService conversionService;

    public ConversionTools(IConversionService conversionService)
    {
        this.conversionService = conversionService ?? throw new ArgumentNullException(nameof(conversionService));
    }

    [McpServerTool(
        Name = "kanim_to_scml",
        Title = "Convert KAnim to SCML",
        Destructive = true,
        Idempotent = false,
        ReadOnly = false,
        UseStructuredContent = true)]
    [Description("将 PNG、_anim.bytes 和 _build.bytes 转换为 SCML 文件。")]
    public Task<McpConversionResponse> ConvertKanimToScmlAsync(
        KanimToScmlToolRequest request,
        CancellationToken cancellationToken = default) =>
        ConvertAsync(
            new KanimToScmlRequest(
                McpInputValidator.ExistingFile(request.PngPath, nameof(request.PngPath)),
                McpInputValidator.ExistingFile(request.AnimPath, nameof(request.AnimPath)),
                McpInputValidator.ExistingFile(request.BuildPath, nameof(request.BuildPath)),
                McpInputValidator.OutputDirectory(request.OutputDirectory),
                request.StrictOrder,
                request.StrictMode),
            cancellationToken);

    [McpServerTool(
        Name = "scml_to_kanim",
        Title = "Convert SCML to KAnim",
        Destructive = true,
        Idempotent = false,
        ReadOnly = false,
        UseStructuredContent = true)]
    [Description("将 SCML 文件转换为 PNG、_anim.bytes 和 _build.bytes。")]
    public Task<McpConversionResponse> ConvertScmlToKanimAsync(
        ScmlToKanimToolRequest request,
        CancellationToken cancellationToken = default) =>
        ConvertAsync(
            new ScmlToKanimRequest(
                McpInputValidator.ExistingFile(request.ScmlPath, nameof(request.ScmlPath)),
                McpInputValidator.OutputDirectory(request.OutputDirectory),
                request.Interpolate,
                request.Debone),
            cancellationToken);

    private async Task<McpConversionResponse> ConvertAsync(
        ConversionRequest request,
        CancellationToken cancellationToken)
    {
        var messages = new List<string>();
        var progress = new Progress<OperationEvent>(eventInfo => messages.Add(eventInfo.Message));
        ConversionExecutionResult result = await conversionService
            .ConvertAsync(request, progress, cancellationToken)
            .ConfigureAwait(false);

        return new McpConversionResponse(
            result.Succeeded,
            result.OutputDirectory,
            result.ErrorMessage,
            result.UsedBuiltInKernel,
            result.WasCanceled,
            messages);
    }
}
