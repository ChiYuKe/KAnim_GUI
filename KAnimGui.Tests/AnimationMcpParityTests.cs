using KAnimGui.Mcp.Animation;
using KAnimStudio;
using ModelContextProtocol;
using static KAnimStudio.EditorScml;

namespace KAnimGui.Tests;

public sealed class AnimationMcpParityTests
{
    private const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    private static AnimationSession Session(Draft draft)
    {
        var session = new AnimationSession(new StudioStorage(Path.GetTempPath()));
        session.Start(draft, false, false);
        return session;
    }

    [Fact]
    public void InsertLayerRemapsDynamicOrderAndPreservesDelayedAppearance()
    {
        var clip = new Draft("demo", "idle", 24, 8,
            [new("a", Png, [], false), new("b", Png, [], false)],
            order: [new(2, [1, 0])]);
        var order = AnimationSession.InsertLayer(clip, 0, 4, 0);
        Assert.Equal((0, "1,2"), (order[0].frame, string.Join(',', order[0].ids)));
        Assert.Equal((2, "2,1"), (order[1].frame, string.Join(',', order[1].ids)));
        Assert.Equal((4, "0,2,1"), (order[2].frame, string.Join(',', order[2].ids)));
    }

    [Fact]
    public void RemovingLayerCompactsOrderAndUnbindsChildren()
    {
        var clip = new Draft("demo", "idle", 24, 4,
            [new("a", Png, [], false), new("b", Png, [], false, parent: "a")],
            order: [new(1, [1, 0])]);
        var order = AnimationSession.RemoveLayer(clip, 0);
        Assert.Equal("0", string.Join(',', order[0].ids));
        var session = Session(clip);
        var tool = new AnimationTools(session, new StubConversionService());
        tool.RemoveLayer("a");
        Assert.Null(session.Current.layers[0].parent);
        Assert.Equal("0", string.Join(',', session.Current.order![0].ids));
    }

    [Fact]
    public void FirstDelayedKeyframeStartsWithNeutralPoseAndCanBeDeleted()
    {
        var clip = new Draft("demo", "idle", 24, 8, [new("a", Png, [], false)]);
        var session = Session(clip);
        var tool = new AnimationTools(session, new StubConversionService());
        tool.Batch([new("a", 5, X: 10)]);
        Assert.Equal(new[] { 0, 5 }, session.Current.layers[0].keys.Select(k => k.frame));
        tool.DeleteKeyframe("a", 5);
        Assert.Equal(new[] { 0 }, session.Current.layers[0].keys.Select(k => k.frame));
    }

    private sealed class StubConversionService : KAnimGui.Application.Conversion.IConversionService
    {
        public Task<KAnimGui.Application.Conversion.ConversionExecutionResult> ConvertAsync(
            KAnimGui.Application.Conversion.ConversionRequest request,
            IProgress<KAnimGui.Application.Conversion.OperationEvent>? progress = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<KAnimGui.Application.Conversion.ConversionBatchResult> ConvertBatchAsync(
            IEnumerable<KAnimGui.Application.Conversion.ConversionRequest> requests,
            IProgress<KAnimGui.Application.Conversion.ConversionBatchProgress>? batchProgress = null,
            IProgress<KAnimGui.Application.Conversion.OperationEvent>? progress = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
