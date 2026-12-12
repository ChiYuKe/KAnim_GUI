using System.Drawing;
using System.Drawing.Imaging;
using System.Xml.Linq;
using KAnimGui.Application.Conversion;
using KAnimGui.KAnimCore;
using KAnimGui.Mcp;
using KAnimGui.Mcp.Conversion;
using KAnimGui.Presentation.Conversion;
using Microsoft.Extensions.DependencyInjection;

namespace KAnimGui.Tests;

[Collection(nameof(McpPathPolicyTests))]
public sealed class BuiltInConversionServiceTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("KAnimConversion-");
    private string FilePath(string name) => Path.Combine(temp.FullName, name);
    public void Dispose() => temp.Delete(true);

    private string CreateProject()
    {
        using var image = new Bitmap(8, 8);
        image.Save(FilePath("body_0.png"), ImageFormat.Png);
        var path = FilePath("hero_anim.scml");
        File.WriteAllText(path, """
            <spriter_data><folder id="0"><file id="0" name="body_0.png"/></folder>
              <entity id="0" name="hero"><animation id="0" name="idle" length="100" interval="50">
                <mainline><key id="0" time="0">
                  <bone_ref id="0" timeline="0" key="0"/>
                  <object_ref id="0" timeline="1" key="0" parent="0"/>
                </key></mainline>
                <timeline id="0" object_type="bone"><key id="0"><bone x="10"/></key></timeline>
                <timeline id="1"><key id="0"><object folder="0" file="0" x="2"/></key></timeline>
              </animation></entity>
            </spriter_data>
            """);
        return path;
    }

    [Fact]
    public async Task Mcp_RoundTripsThroughRegisteredKernelWithCompleteMessages()
    {
        using var provider = new ServiceCollection().AddKanimServices().BuildServiceProvider();
        var tools = new ConversionTools(provider.GetRequiredService<IConversionService>());
        var reverse = await tools.ConvertScmlToKanimAsync(new(CreateProject(), FilePath("out"), true, true));
        Assert.True(reverse.Succeeded, reverse.ErrorMessage);
        Assert.True(reverse.UsedBuiltInKernel);
        Assert.False(reverse.WasCanceled);
        Assert.Equal(Path.Combine(temp.FullName, "out", "hero"), reverse.OutputDirectory);
        var stem = Path.Combine(reverse.OutputDirectory!, "hero");
        var animPath = stem + "_anim.bytes";
        Assert.Contains(reverse.Messages, line => line.Contains(animPath));
        var bank = Assert.Single(KAnimBinaryFileCodec.ReadAnim(animPath).Banks);
        Assert.Equal(2, bank.Frames.Count);
        Assert.Equal(24f, Assert.Single(bank.Frames[0].Elements).M02);
        var request = new KanimToScmlToolRequest(stem + ".png", animPath, stem + "_build.bytes",
            FilePath("back"), StrictOrder: true);
        var forward = await tools.ConvertKanimToScmlAsync(request);
        Assert.True(forward.Succeeded, forward.ErrorMessage);
        Assert.True(forward.UsedBuiltInKernel);
        var path = Path.Combine(forward.OutputDirectory!, "hero.scml");
        Assert.Contains(forward.Messages, line => line.Contains(path));
        Assert.Equal(2, XDocument.Load(path).Descendants("object_ref").Count());

        var anim = KAnimBinaryFileCodec.ReadAnim(animPath);
        anim.Banks[0].Frames[0].Elements[0].FrameNumber = 100;
        Assert.True(KAnimBinaryFileCodec.WriteAnim(animPath, anim));
        var invalid = await tools.ConvertKanimToScmlAsync(request with { StrictMode = true, StrictOrder = false });
        Assert.False(invalid.Succeeded);
        Assert.True(invalid.UsedBuiltInKernel);
        Assert.Contains("ELEMENT_FRAME_MISSING", invalid.ErrorMessage);
        Assert.Contains(invalid.ErrorMessage!, invalid.Messages);
    }

    [Fact]
    public async Task Batch_PreservesOrderAndContinuesAfterFailure()
    {
        var service = new BuiltInConversionService();
        var request = new ScmlToKanimRequest(CreateProject(), FilePath("out"), false, true);
        var result = await service.ConvertBatchAsync([request with { Debone = false }, request]);
        Assert.False(result.WasCanceled);
        Assert.Collection(result.Results,
            failed => Assert.False(failed.Succeeded),
            succeeded => Assert.True(succeeded.Succeeded, succeeded.ErrorMessage));
        Assert.All(result.Results, item => Assert.True(item.UsedBuiltInKernel));
        var path = Path.Combine(result.Results[1].OutputDirectory!, "hero_anim.bytes");
        Assert.Single(Assert.Single(KAnimBinaryFileCodec.ReadAnim(path).Banks).Frames);
    }

    [Fact]
    public async Task Cancellation_PreventsSingleAndBatchWrites()
    {
        var service = new BuiltInConversionService();
        var request = new ScmlToKanimRequest(CreateProject(), FilePath("out"), true, true);
        var token = new CancellationToken(true);
        var single = await service.ConvertAsync(request, cancellationToken: token);
        Assert.True(single.WasCanceled);
        var batch = await service.ConvertBatchAsync([request], cancellationToken: token);
        Assert.True(batch.WasCanceled);
        Assert.Empty(batch.Results);
        Assert.False(Directory.Exists(request.OutputDirectory));
    }

    [Fact]
    public async Task Batch_CancellationAfterFirstProgressKeepsCompletedOutput()
    {
        using var cancellation = new CancellationTokenSource();
        var request = new ScmlToKanimRequest(CreateProject(), FilePath("first"), false, true);
        var progress = new CancelAfterFirst(cancellation);
        var result = await new BuiltInConversionService().ConvertBatchAsync(
            [request, request with { OutputDirectory = FilePath("second") }], progress, cancellationToken: cancellation.Token);

        Assert.True(result.WasCanceled);
        Assert.True(Assert.Single(result.Results).Succeeded);
        Assert.Equal(1, progress.Item?.Completed);
        Assert.Equal(2, progress.Item?.Total);
        Assert.Equal("hero_anim.scml", progress.Item?.Name);
        Assert.True(File.Exists(Path.Combine(temp.FullName, "first", "hero", "hero_anim.bytes")));
        Assert.False(Directory.Exists(FilePath("second")));
    }

    private sealed class CancelAfterFirst(CancellationTokenSource cancellation) : IProgress<ConversionBatchProgress>
    {
        public ConversionBatchProgress? Item { get; private set; }
        public void Report(ConversionBatchProgress value)
        {
            Item = value;
            cancellation.Cancel();
        }
    }

    [Fact]
    public async Task InvalidPackageName_CannotResolveToParentDirectory()
    {
        var request = new ScmlToKanimRequest(FilePath(".._anim.scml"), FilePath("out"), true, true);
        var result = await new BuiltInConversionService().ConvertAsync(request);
        Assert.False(result.Succeeded);
        Assert.Contains("资源名称", result.ErrorMessage);
        Assert.False(Directory.Exists(request.OutputDirectory));
    }
}
