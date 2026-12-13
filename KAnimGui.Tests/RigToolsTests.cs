using KAnimGui.Mcp.Animation;
using KAnimStudio;
using ModelContextProtocol;
using static KAnimStudio.EditorScml;

namespace KAnimGui.Tests;

public sealed class RigToolsTests
{
    private static Draft Clip() => new("demo", "idle", 24, 3,
    [
        new Layer("tip", "a", [new Key(0, 2, 0, 0, 50, 50)], false),
        new Layer("arm", "b", [new Key(0, 3, 0, 90, 50, 40)], false),
        new Layer("body", "c", [new Key(0, 10, 10, 0, 200, 50), new Key(2, 10, 10, 180, 200, 50)], false)
    ]);

    private static AnimationSession Start(Draft clip)
    {
        var session = new AnimationSession(new StudioStorage(Path.GetTempPath()));
        session.Start(clip, false, false);
        return session;
    }

    [Fact]
    public void BakingPreservesPaintOrderAndCombinesLocalPosesAtSampleTime()
    {
        var session = Start(Clip());
        new RigTools(session).Create([new("tip", "arm"), new("arm", "body", 1, 0)]);
        var clip = session.Current;
        var baked = RigTools.Bake(clip);
        // At frame 1 the arm's local centre is (4, -0.5); the body rotates it 90° and doubles it.
        var arm = baked.layers[1].keys[1];
        Assert.Equal(11, arm.x, 8);
        Assert.Equal(18, arm.y, 8);
        var tip = baked.layers[0].keys[1];
        Assert.Equal(9, tip.x, 8);
        Assert.Equal(18, tip.y, 8);
        Assert.Equal(180, tip.angle);
        Assert.Equal(50, tip.scale);
        Assert.Equal(10, tip.opacity, 8);
        Assert.Same(clip.layers[2], baked.layers[2]);
        Assert.Same(baked, RigTools.Bake(baked));
        Assert.Null(baked.layers[0].parent);
        Assert.Equal(0, baked.layers[1].pivotX);
        Assert.Single(clip.layers[0].keys);
        for (int i = 0; i < clip.frames; i++)
            Assert.Equal(baked.layers[0].keys[i], Assert.Single(RigTools.BakeFrame(clip, i).layers[0].keys));
    }

    [Fact]
    public void InvalidBindingsDoNotCommitOrAddHistory()
    {
        var clip = Clip();
        var session = Start(clip);
        var tools = new RigTools(session);
        Assert.Throws<McpException>(() => tools.Create([]));
        Assert.Throws<McpException>(() => tools.Create([new("tip"), new("tip", "body")]));
        Assert.Throws<McpException>(() => tools.Create([new("arm", "tip"), new("tip", "arm")]));
        Assert.Throws<McpException>(() => tools.SetParent("arm", "arm"));
        Assert.Throws<McpException>(() => tools.SetParent("arm", "missing"));
        Assert.Throws<McpException>(() => tools.SetPivot("missing", 2, 3));
        Assert.Throws<McpException>(() => tools.SetPivot("tip", double.NaN, 0));
        Assert.Same(clip, session.Current);
        Assert.Throws<McpException>(() => session.Undo());
    }

    [Fact]
    public void ChangesAreScopedToRequestedAnimationAndUndoAsOneTransaction()
    {
        var clip = Clip() with { additional = [Clip() with { animation = "wave" }] };
        var session = Start(clip);
        var tools = new RigTools(session);
        tools.Create([new("tip", "arm"), new("arm", "body")], "wave");
        Assert.Same(clip.layers, session.Current.layers);
        var bound = session.Current;
        tools.SetPivot("arm", 0, -2, "wave");
        tools.SetParent("arm", animation: "wave");
        var wave = session.Current.additional![0];
        var arm = wave.layers[1];
        Assert.Null(arm.parent);
        Assert.Equal(-2, arm.pivotY);
        var pose = RigTools.Bake(wave).layers[1].keys[0];
        Assert.Equal(2, pose.x, 8);
        Assert.Equal(-2, pose.y, 8);
        session.Undo();
        session.Undo();
        Assert.Same(bound, session.Current);
        session.Undo();
        Assert.Same(clip, session.Current);
    }
}
