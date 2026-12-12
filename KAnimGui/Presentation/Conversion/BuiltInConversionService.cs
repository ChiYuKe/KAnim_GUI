using System.IO;
using KAnimGui.Application.Conversion;
using KAnimGui.KAnimCore;

namespace KAnimGui.Presentation.Conversion;

public sealed class BuiltInConversionService : IConversionService
{
    public async Task<ConversionBatchResult> ConvertBatchAsync(
        IEnumerable<ConversionRequest> requests,
        IProgress<ConversionBatchProgress>? batchProgress = null,
        IProgress<OperationEvent>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var items = requests.ToList();
        var results = new List<ConversionExecutionResult>(items.Count);
        foreach (var item in items)
        {
            if (cancellationToken.IsCancellationRequested) return new(results, true);
            var result = await ConvertAsync(item, progress, cancellationToken).ConfigureAwait(false);
            results.Add(result);
            batchProgress?.Report(new(results.Count, items.Count, Path.GetFileName(Source(item)), result));
            if (result.WasCanceled) return new(results, true);
        }
        return new(results, false);
    }

    private static string Source(ConversionRequest request) => request switch
    {
        KanimToScmlRequest kanim => kanim.AnimPath,
        ScmlToKanimRequest scml => scml.ScmlPath,
        _ => request.GetType().Name
    };

    public async Task<ConversionExecutionResult> ConvertAsync(
        ConversionRequest request,
        IProgress<OperationEvent>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string operationId = Guid.NewGuid().ToString("N");
        string output = request.OutputDirectory;
        void Log(string message) => progress?.Report(new(operationId, message, Stage: "conversion"));
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = Source(request);
            output = ConversionOutputPathResolver.Resolve(request.OutputDirectory, source);
            Log($"正在转换：{Path.GetFileName(source)}");
            // Both exporters are synchronous. Never abandon an in-flight write on cancellation.
            await Task.Run(() =>
            {
                switch (request)
                {
                    case KanimToScmlRequest kanim:
                        var path = KAnimToScmlExporter.Export(kanim.PngPath, kanim.BuildPath, kanim.AnimPath,
                            output, kanim.StrictMode, kanim.StrictOrder);
                        Log($"已导出：{path}");
                        break;
                    case ScmlToKanimRequest scml:
                        var files = ScmlToKanimExporter.Export(scml.ScmlPath, output, scml.Interpolate, scml.Debone);
                        Log($"已导出：{files.PngPath}");
                        Log($"已导出：{files.BuildPath}");
                        Log($"已导出：{files.AnimPath}");
                        break;
                    default:
                        throw new NotSupportedException($"不支持的转换请求：{request.GetType().Name}");
                }
            }, cancellationToken).ConfigureAwait(false);
            return new(true, output, null, true, false);
        }
        catch (OperationCanceledException)
        {
            return new(false, output, "转换已取消", true, true);
        }
        catch (Exception ex)
        {
            progress?.Report(new(operationId, ex.Message, true, Stage: "conversion", Exception: ex));
            return new(false, output, ex.Message, true, false);
        }
    }
}
