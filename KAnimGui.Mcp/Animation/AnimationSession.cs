using KAnimGui.Application.ResourceBridge;
using KAnimGui.Mcp.Security;
using KAnimStudio;
using ModelContextProtocol;
using static KAnimStudio.EditorScml;

namespace KAnimGui.Mcp.Animation;

// One stdio host belongs to one client. The SDK can instantiate tools per call.
internal sealed class AnimationSession
{
    private Draft? current;
    private readonly List<Draft> history = [];
    private bool live;
    private bool dirty;
    private int revision;
    internal StudioStorage Storage { get; }

    public AnimationSession(IApplicationPathProvider paths)
    {
        Storage = paths as StudioStorage ?? new StudioStorage(
            Environment.GetEnvironmentVariable("KANIM_MCP_HOME") ?? AppContext.BaseDirectory);
    }

    internal Draft Current => current ?? throw new McpException("请先新建、打开工程或连接实时编辑器。");
    internal static IEnumerable<Draft> Clips(Draft draft) => [draft, .. draft.additional ?? []];
    internal static IEnumerable<Layer> Sprites(Draft draft) =>
        Clips(draft).SelectMany(c => c.layers).Concat(draft.palette ?? [])
            .DistinctBy(l => (l.asset ?? l.name, l.png));

    internal static Layer FindSprite(Draft draft, string name)
    {
        var instances = Clips(draft).SelectMany(c => c.layers).Where(l => l.name == name).Take(2).ToArray();
        if (instances.Length == 1) return instances[0];
        var matches = Sprites(draft).Where(l => l.name == name || l.asset == name).ToArray();
        return matches.Length == 1
            ? matches[0]
            : throw new McpException(matches.Length == 0 ? "素材不存在。" : "素材名称不唯一，请指定唯一素材名。");
    }

    internal static int[] Visible(Draft clip, int frame)
    {
        if (frame < 0 || frame >= clip.frames) throw new ArgumentOutOfRangeException(nameof(frame));
        return clip.order?.LastOrDefault(o => o.frame <= frame)?.ids
            ?? Enumerable.Range(0, clip.layers.Length).ToArray();
    }

    internal static LayerOrder[] InsertLayer(Draft clip, int index, int fromFrame, int insertedId)
    {
        var oldCount = clip.layers.Length;
        var entries = new List<LayerOrder>();
        foreach (var order in clip.order ?? [])
        {
            var ids = order.ids.Select(id => id >= insertedId ? id + 1 : id).ToList();
            if (order.frame >= fromFrame) ids.Insert(Math.Clamp(index, 0, ids.Count), insertedId);
            entries.Add(new(order.frame, ids.ToArray()));
        }
        if (fromFrame > 0 && !entries.Any(o => o.frame == 0))
        {
            var ids = Enumerable.Range(0, oldCount)
                .Select(id => id >= insertedId ? id + 1 : id).ToArray();
            entries.Add(new(0, ids));
        }
        if (fromFrame > 0 && !entries.Any(o => o.frame == fromFrame))
        {
            var ids = Visible(clip, fromFrame).Select(id => id >= insertedId ? id + 1 : id).ToList();
            ids.Insert(Math.Clamp(index, 0, ids.Count), insertedId);
            entries.Add(new(fromFrame, ids.ToArray()));
        }
        else if (fromFrame == 0 && !entries.Any(o => o.frame == 0))
        {
            var ids = Enumerable.Range(0, oldCount).Select(id => id >= insertedId ? id + 1 : id).ToList();
            ids.Insert(Math.Clamp(index, 0, ids.Count), insertedId);
            if (!ids.SequenceEqual(Enumerable.Range(0, oldCount + 1))) entries.Add(new(0, ids.ToArray()));
        }
        return entries.OrderBy(o => o.frame).ToArray();
    }

    internal static LayerOrder[] RemoveLayer(Draft clip, int removedId) =>
        (clip.order ?? []).Select(o => new LayerOrder(o.frame,
            o.ids.Where(id => id != removedId).Select(id => id > removedId ? id - 1 : id).ToArray())).ToArray();

    internal static LayerOrder[] MoveLayer(Draft clip, int frame, int layerId, int slot)
    {
        var ids = Visible(clip, frame).ToList();
        var from = ids.IndexOf(layerId);
        if (from < 0) throw new McpException("指定帧中图层未出场。");
        if (slot < 0 || slot >= ids.Count) throw new McpException("目标层级超出当前帧范围。");
        ids.RemoveAt(from);
        ids.Insert(slot, layerId);
        var entries = (clip.order ?? []).Where(o => o.frame != frame).ToList();
        if (!ids.SequenceEqual(Enumerable.Range(0, clip.layers.Length))) entries.Add(new(frame, ids.ToArray()));
        return entries.OrderBy(o => o.frame).ToArray();
    }

    internal T Run<T>(Func<T> action)
    {
        lock (history)
        {
            try { return action(); }
            catch (Exception e) when (e is IOException or InvalidDataException or FormatException or ArgumentException
                or InvalidOperationException or UnauthorizedAccessException or System.Xml.XmlException or TimeoutException
                or System.Runtime.InteropServices.ExternalException or OverflowException or System.Text.Json.JsonException)
            {
                throw new McpException(e.Message);
            }
        }
    }

    private static void Check(Draft draft)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var clip in Clips(draft))
        {
            Validate(clip);
            if (!names.Add(clip.animation)) throw new InvalidDataException("动作名称重复。");
        }
        if (Sprites(draft).Take(257).Count() > 256 || Sprites(draft).Sum(l => (long)l.png.Length) > 90_000_000)
            throw new InvalidDataException("工程最多允许 256 张 PNG，编码后共 90 MB。");
    }

    internal AnimationStatus Start(Draft draft, bool useLive, bool replace, bool attach = false, bool loaded = false)
    {
        if (dirty && !replace) throw new McpException("当前工程有未保存的改动。请先保存，或明确指定 replace=true 放弃当前会话草稿。");
        Check(draft);
        if (useLive && !attach) draft = Apply(null, draft);
        current = draft;
        live = useLive;
        dirty = !attach && !loaded;
        history.Clear();
        return Status();
    }

    internal AnimationStatus Attach(bool replace)
    {
#if STUDIO_HOST
        return Start(LiveAnimation.Read(Storage), true, replace, true);
#else
        throw new McpException("实时编辑请使用 KAnimStudio --mcp-server，并在高级模式中允许 MCP 实时编辑。");
#endif
    }

    private Draft Apply(Draft? expected, Draft next)
    {
#if STUDIO_HOST
        return LiveAnimation.Apply(Storage, expected, next);
#else
        throw new McpException("实时编辑仅在 Studio 内置 MCP 服务可用。");
#endif
    }

    internal AnimationStatus Edit(Draft next)
    {
        var before = Current;
        Check(next);
        current = live ? Apply(before, next) : next;
        history.Add(before);
        if (history.Count > 32) history.RemoveAt(0);
        dirty = true;
        return Status();
    }

    internal AnimationStatus Undo()
    {
        if (history.Count == 0) throw new McpException("没有可撤销的 MCP 编辑。");
        current = live ? Apply(Current, history[^1]) : history[^1];
        history.RemoveAt(history.Count - 1);
        dirty = true;
        return Status();
    }

    internal AnimationStatus Change(string? animation, Func<Draft, Draft> edit)
    {
        var root = Current;
        if (animation == null || animation == root.animation) return Edit(edit(root));
        var rest = (root.additional ?? []).ToArray();
        var index = Array.FindIndex(rest, c => c.animation == animation);
        if (index < 0) throw new McpException("未找到动作 " + animation);
        rest[index] = edit(rest[index]);
        return Edit(root with { additional = rest });
    }

    internal AnimationStatus Status() => new(Current.name, live, ++revision, history.Count);
    internal AnimationProject Inspect(bool includeKeys) => new(Current.name, live, dirty, revision, history.Count,
        Storage.Scml, Sprites(Current).Select(l => l.asset ?? l.name).Distinct().ToArray(),
        Clips(Current).Select(c => new ClipInfo(c.animation, c.frames, c.fps, c.looping,
            c.layers.Select(l => new LayerInfo(l.name, l.hidden, l.keys.Length, includeKeys ? l.keys : null,
                l.parent, l.pivotX, l.pivotY, l.asset, l.actorId, l.anchors, l.parentAnchor, l.mountAnchor)).ToArray(), c.order,
            c.actors?.Select(a => a with { markers = null }).ToArray())).ToArray());

    internal string Save()
    {
        var draft = Current;
        RejectLinks(Storage.Scml);
        McpPathPolicy.FromEnvironment().ValidateOutputDirectory(Storage.Scml);
        var path = EditorScml.Save(Storage, draft);
        dirty = false;
        return path;
    }

    internal static void RejectLinks(string path)
    {
        for (string? part = Path.GetFullPath(path); part != null; part = Path.GetDirectoryName(part))
            if (Path.Exists(part) && File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("工程路径不能经过链接 " + part);
    }

    internal static string Input(string path, string extension)
    {
        var file = McpPathPolicy.FromEnvironment().ValidateInputFile(path, nameof(path));
        if (!Path.GetExtension(file).Equals(extension, StringComparison.OrdinalIgnoreCase) || new FileInfo(file).Length > 64L * 1024 * 1024)
            throw new InvalidDataException($"请选择不超过 64 MB 的 {extension} 文件。");
        RejectLinks(file);
        return file;
    }
}

internal sealed record AnimationStatus(string Name, bool Live, int Revision, int UndoCount);
internal sealed record AnimationProject(string Name, bool Live, bool Dirty, int Revision, int UndoCount,
    string SaveDirectory, string[] Sprites, ClipInfo[] Animations);
internal sealed record ClipInfo(string Animation, int Frames, double Fps, bool Looping, LayerInfo[] Layers,
    LayerOrder[]? Order = null, Actor[]? Actors = null);
internal sealed record LayerInfo(string Name, bool Hidden, int KeyCount, Key[]? Keys,
    string? Parent, double PivotX, double PivotY, string? Asset = null, string? ActorId = null,
    Anchor[]? Anchors = null, string? ParentAnchor = null, string? MountAnchor = null);
