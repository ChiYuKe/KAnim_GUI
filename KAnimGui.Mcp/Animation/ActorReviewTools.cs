using System.Buffers.Binary;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using static KAnimStudio.EditorScml;

namespace KAnimGui.Mcp.Animation;

internal sealed record ActorPoseReport(string Animation, double Fps, string Space, ActorPoseFrame[] Frames);
internal sealed record ActorPoseFrame(int Frame, ActorPoseLayer[] Layers, ActorPoseRoot[] Actors);
internal sealed record ActorPoseRoot(string ActorId, string Template, string Motion, int ReferenceFrame,
    int MotionFrame, double X, double Y, double Scale, bool Mirrored, bool Hidden, ActorPoseMarker[]? Markers);
internal sealed record ActorPoseMarker(string Symbol, int SourceFrame, double[] Matrix,
    double X, double Y, double WorldX, double WorldY);
internal sealed record ActorPoseAnchor(string Name, string Source, double X, double Y, double WorldX, double WorldY);
internal sealed record ActorAlphaBounds(int X, int Y, int Width, int Height);
internal sealed record ActorPoseLayer(string Layer, string? ActorId, string[] ParentChain, string? ParentAnchor,
    string? MountAnchor, double PivotX, double PivotY, string? SourceSprite, string? AssetId, int Width, int Height,
    bool Hidden, bool Visible, bool FlipX, Key World, double[]? Matrix, int? DrawOrder,
    ActorAlphaBounds? AlphaBounds, ActorPoseAnchor[]? Anchors, ActorPoseReference? Reference);
internal sealed record ActorPoseReference(string Asset, string Symbol, string Build, int SourceFrame, int[] Crop,
    double[]? Pivot, bool FlippedY, double OffsetX, double OffsetY, int MotionFrame, int DrawOrder,
    double[]? OriginalMatrix, Key? Local, Key? World);

internal sealed record ActorConnectionPair(string ParentLayer, string ParentAnchor, string ChildLayer,
    string MountAnchor, double Tolerance = 1, int StartFrame = 0, int? EndFrame = null);
internal sealed record ActorConnectionSample(int Frame, double Distance, double WorldDistance,
    double ParentX, double ParentY, double ChildX, double ChildY);
internal sealed record ActorConnectionSummary(ActorConnectionPair Pair, string? ActorId, string? ChildActorId,
    double Scale, string? ParentSource, string? MountSource, int Checked, int Uncalibrated, int Invisible,
    int Failed, ActorConnectionSample? Worst);
internal sealed record ActorConnectionIssue(int PairIndex, string? ActorId, string? ChildActorId,
    string ParentLayer, string ChildLayer, int StartFrame, int EndFrame, double Tolerance, ActorConnectionSample Worst);
internal sealed record ActorConnectionReport(string Animation, int Checked, int Unchecked, int Uncalibrated,
    int Invisible, int Failed, int IssueCount, bool Truncated, ActorConnectionSummary[] Pairs, ActorConnectionIssue[] Issues);

[McpServerToolType]
internal sealed class ActorReviewTools(AnimationSession session)
{
    private Draft Clip(string? animation) => AnimationSession.Clips(session.Current)
        .FirstOrDefault(c => animation == null || c.animation == animation) is { } clip
        ? clip with { additional = null } : throw new McpException("未找到动作。");

    private static int Index(Draft clip, string name)
    {
        var index = Array.FindIndex(clip.layers, l => l.name == name);
        return index >= 0 ? index : throw new McpException($"未找到图层：{name}");
    }

    [McpServerTool(Name = "inspect_actor_pose", ReadOnly = true, Destructive = false, UseStructuredContent = true)]
    [Description("查询当前草稿的世界姿态，space 仅支持 world。frames 默认 [0]，最多 64 帧、1024 个图层帧。layers 按图层名选择，可指定 actorId。include 默认全部：sourceSprite、matrix、anchors、drawOrder、alphaBounds、reference、markers。图片中心为原点，右下为正，矩阵 [a,b,c,d,tx,ty] 将 (x,y) 映射为 (ax+cy+tx,bx+dy+ty)。alphaBounds 为 PNG 左上角起算的非透明像素框，空图为 null。drawOrder 为 0 顶层、-1 未出场。reference 保留模板同帧原始数据；markers 为定位信息而非绘制层。")]
    public ActorPoseReport Inspect(string? animation = null, int[]? frames = null, string[]? layers = null,
        string? actorId = null, string space = "world", string[]? include = null,
        CancellationToken cancellationToken = default) => session.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        var clip = Clip(animation);
        frames ??= [0];
        if (space != "world" || frames.Length is < 1 or > 64 || frames.Any(f => f < 0 || f >= clip.frames))
            throw new McpException($"请使用 world 坐标，指定 1–64 个帧号，范围为 0–{clip.frames - 1}。");
        if (include?.Any(s => s is not ("sourceSprite" or "matrix" or "anchors" or "drawOrder" or "alphaBounds" or "reference" or "markers")) == true)
            throw new McpException("include 包含不支持的字段。");
        bool Want(string field) => include == null || include.Contains(field);
        var actors = (clip.actors ?? []).ToDictionary(a => a.id);
        if (actorId != null && !actors.ContainsKey(actorId)) throw new McpException($"未找到角色：{actorId}");
        if (layers != null && (layers.Length == 0 || layers.Length > clip.layers.Length || layers.Distinct().Count() != layers.Length))
            throw new McpException("请提供非空且不重复的图层列表。");
        var ids = layers?.Select(name => Index(clip, name)).ToArray() ?? Enumerable.Range(0, clip.layers.Length)
            .Where(i => actorId == null || clip.layers[i].actorId == actorId).ToArray();
        if (actorId != null && ids.Any(i => clip.layers[i].actorId != actorId))
            throw new McpException("图层不属于指定角色。");
        if (ids.Length * frames.Length > 1024) throw new McpException("请减少帧或图层数，每次最多查询 1024 个图层帧。");

        var selected = ids.Select(i => clip.layers[i].actorId).ToHashSet();
        var roots = actors.Values.Where(a => selected.Contains(a.id) || a.id == actorId).ToArray();
        var sprites = new SpriteCache(cancellationToken);
        var images = ids.ToDictionary(i => i, i => sprites.Get(clip.layers[i]));
        var byName = clip.layers.ToDictionary(l => l.name);
        string[] Parents(Layer layer)
        {
            var chain = new List<string>();
            while (layer.parent is { } parent)
            {
                chain.Add(parent);
                layer = byName[parent];
            }
            return chain.ToArray();
        }
        var chains = ids.ToDictionary(i => i, i => Parents(clip.layers[i]));
        var result = new List<ActorPoseFrame>();
        foreach (var frame in frames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var baked = RigTools.BakeFrame(clip, frame);
            var order = AnimationSession.Visible(clip, frame);
            var poses = new List<ActorPoseLayer>();
            foreach (var i in ids)
            {
                var layer = clip.layers[i];
                var world = baked.layers[i];
                var pose = Sample(world, frame);
                int slot = Array.IndexOf(order, i);
                var image = images[i];
                var anchors = Want("anchors") ? (layer.anchors ?? []).Select(a =>
                {
                    var (x, y) = RigTools.WorldPoint(world, frame, a.x, a.y);
                    return new ActorPoseAnchor(a.name, a.source, a.x, a.y, x, y);
                }).ToArray() : null;
                poses.Add(new(layer.name, layer.actorId, chains[i], layer.parentAnchor, layer.mountAnchor,
                    layer.pivotX, layer.pivotY, Want("sourceSprite") ? layer.asset ?? layer.name : null,
                    Want("sourceSprite") ? image.AssetId : null, image.Width, image.Height,
                    world.hidden, Visible(world, pose, slot, image), world.flipX, pose,
                    Want("matrix") ? Matrix(world, pose) : null, Want("drawOrder") ? slot : null,
                    Want("alphaBounds") ? image.Bounds : null, anchors,
                    Want("reference") && layer.templateTrack is { } track && layer.actorId is { } id
                        ? Reference(track, actors[id], frame, clip.fps) : null));
            }
            result.Add(new(frame, poses.ToArray(), roots.Select(actor =>
                Root(actor, frame, clip.fps, Want("markers"))).ToArray()));
        }
        return new ActorPoseReport(clip.animation, clip.fps, space, result.ToArray());
    });

    private static double[] Matrix(Layer layer, Key pose)
    {
        var x = RigTools.WorldPoint(layer, pose.frame, 1, 0);
        var y = RigTools.WorldPoint(layer, pose.frame, 0, 1);
        return [x.X - pose.x, x.Y - pose.y, y.X - pose.x, y.Y - pose.y, pose.x, pose.y];
    }

    private static ActorPoseRoot Root(Actor actor, int frame, double fps, bool markers)
    {
        int source = ActorTools.SourceFrame(frame, fps, actor);
        var points = markers ? (actor.markers ?? []).Where(m => m.frame == source).Select(m =>
        {
            var world = RigTools.ApplyRoot(new Key(source, m.x, m.y, 0, 100, 100), actor);
            return new ActorPoseMarker(m.symbol, m.sourceFrame, m.matrix, m.x, m.y, world.x, world.y);
        }).ToArray() : null;
        return new(actor.id, actor.template, actor.motion, actor.referenceFrame, source, actor.x, actor.y,
            actor.scale, actor.mirrored, actor.hidden, points);
    }

    private static ActorPoseReference Reference(TemplateTrack track, Actor actor, int frame, double fps)
    {
        var source = ActorTools.SourceFrame(frame, fps, actor);
        // A template swap has no sample on frames belonging to another sprite.
        int index = Array.FindIndex(track.keys, k => k.frame == source);
        var local = index < 0 ? null : track.keys[index];
        return new(track.asset, track.symbol, track.build, track.sourceFrame, track.crop, track.pivot,
            track.flippedY, track.offsetX, track.offsetY, source, track.drawOrder[source],
            index < 0 ? null : track.matrices[index], local, local == null ? null : RigTools.ApplyRoot(local, actor));
    }

    [McpServerTool(Name = "validate_actor_connections", ReadOnly = true, Destructive = false, UseStructuredContent = true)]
    [Description("只检查指定挂点对的重合误差，不改变工程校验。pairs 为 1–64 项，每项指定 parentLayer、parentAnchor、childLayer、mountAnchor；可选 startFrame、endFrame（含首尾，默认整个动作）、tolerance（默认 1 原图像素）。跨角色接触也按父层角色缩放归一化，未分组按 100%。按挂点对和帧计数，缺失或估算的挂点归为 uncalibrated，其余不可见归为 invisible。连续超差区间按最差帧误差降序返回前 64 项；pairIndex 从 0 开始。")]
    public ActorConnectionReport ValidateConnections(ActorConnectionPair[] pairs, string? animation = null,
        CancellationToken cancellationToken = default) => session.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        var clip = Clip(animation);
        if (pairs is not { Length: >= 1 and <= 64 }) throw new McpException("请提供 1–64 个挂点对。");
        var actors = (clip.actors ?? []).ToDictionary(a => a.id);
        var sprites = new SpriteCache(cancellationToken);
        var summaries = new List<ActorConnectionSummary>();
        const int maxIssues = 64;
        int issueCount = 0;
        // A long clip can have thousands of isolated failures. Keep only the largest peaks.
        var issues = new PriorityQueue<ActorConnectionIssue, (double Distance, int Tie)>();
        Draft? baked = null;
        var orders = new int[clip.frames][];
        for (int index = 0; index < pairs.Length; index++)
        {
            var pair = pairs[index];
            if (pair == null || string.IsNullOrWhiteSpace(pair.ParentAnchor) || string.IsNullOrWhiteSpace(pair.MountAnchor)
                || !double.IsFinite(pair.Tolerance) || pair.Tolerance < 0)
                throw new McpException("请指定挂点名称和非负有限容差。");
            int end = pair.EndFrame ?? clip.frames - 1;
            if (pair.StartFrame < 0 || pair.StartFrame > end || end >= clip.frames)
                throw new McpException($"帧范围应满足 0 ≤ startFrame ≤ endFrame < {clip.frames}。");
            int p = Index(clip, pair.ParentLayer), c = Index(clip, pair.ChildLayer);
            var parent = clip.layers[p];
            var child = clip.layers[c];
            var socket = parent.anchors?.FirstOrDefault(a => a.name == pair.ParentAnchor);
            var mount = child.anchors?.FirstOrDefault(a => a.name == pair.MountAnchor);
            var scale = parent.actorId is { } id ? actors[id].scale : 100;
            int invisible = 0, failed = 0, uncalibrated = 0, length = end - pair.StartFrame + 1;
            ActorConnectionSample? worst = null;
            if (socket == null || mount == null || socket.source == "estimated" || mount.source == "estimated")
                uncalibrated = length;
            else
            {
                baked ??= RigTools.Bake(clip);
                var a = baked.layers[p];
                var b = baked.layers[c];
                var imageA = sprites.Get(parent);
                var imageB = sprites.Get(child);
                ActorConnectionSample? peak = null;
                int start = 0;
                void Finish(int last)
                {
                    if (peak == null) return;
                    var issue = new ActorConnectionIssue(index, parent.actorId, child.actorId, parent.name,
                        child.name, start, last, pair.Tolerance, peak);
                    issues.Enqueue(issue, (peak.Distance, -issueCount++));
                    if (issues.Count > maxIssues) issues.Dequeue();
                    peak = null;
                }
                for (int frame = pair.StartFrame; frame <= end; frame++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var order = orders[frame] ??= AnimationSession.Visible(clip, frame);
                    if (!Visible(a, Sample(a, frame), Array.IndexOf(order, p), imageA) ||
                        !Visible(b, Sample(b, frame), Array.IndexOf(order, c), imageB))
                    {
                        invisible++;
                        Finish(frame - 1);
                        continue;
                    }
                    var from = RigTools.WorldPoint(a, frame, socket.x, socket.y);
                    var to = RigTools.WorldPoint(b, frame, mount.x, mount.y);
                    double world = double.Hypot(from.X - to.X, from.Y - to.Y);
                    double distance = world / (scale / 100);
                    if (!double.IsFinite(distance)) throw new McpException("挂点距离超出可计算范围。");
                    var sample = new ActorConnectionSample(frame, distance, world, from.X, from.Y, to.X, to.Y);
                    if (worst == null || distance > worst.Distance) worst = sample;
                    if (distance <= pair.Tolerance + 1e-9)
                    {
                        Finish(frame - 1);
                        continue;
                    }
                    failed++;
                    if (peak == null) start = frame;
                    if (peak == null || distance > peak.Distance) peak = sample;
                }
                Finish(end);
            }
            summaries.Add(new(pair with { EndFrame = end }, parent.actorId, child.actorId, scale,
                socket?.source, mount?.source, length - invisible - uncalibrated, uncalibrated, invisible, failed, worst));
        }
        int missing = summaries.Sum(s => s.Uncalibrated), hidden = summaries.Sum(s => s.Invisible);
        return new ActorConnectionReport(clip.animation, summaries.Sum(s => s.Checked), missing + hidden,
            missing, hidden, summaries.Sum(s => s.Failed), issueCount, issueCount > maxIssues, summaries.ToArray(),
            issues.UnorderedItems.OrderByDescending(i => i.Priority).Select(i => i.Element).ToArray());
    });

    private static bool Visible(Layer layer, Key pose, int slot, Sprite image) =>
        slot >= 0 && !layer.hidden && pose.opacity > 0 && image.Bounds != null;

    private sealed record Sprite(string AssetId, int Width, int Height, ActorAlphaBounds? Bounds);

    // Decode each distinct bound PNG once per request, never a template's obsolete image.
    private sealed class SpriteCache(CancellationToken token)
    {
        private readonly Dictionary<string, Sprite> cache = new(StringComparer.Ordinal);
        private const string Prefix = "data:image/png;base64,";

        public Sprite Get(Layer layer)
        {
            token.ThrowIfCancellationRequested();
            if (cache.TryGetValue(layer.png, out var sprite)) return sprite;
            if (!layer.png.StartsWith(Prefix, StringComparison.Ordinal)) throw new McpException($"图层 {layer.name} 缺少 PNG。");
            var bytes = Convert.FromBase64String(layer.png[Prefix.Length..]);
            if (bytes.Length < 24 || BinaryPrimitives.ReadUInt64BigEndian(bytes) != 0x89504E470D0A1A0AUL ||
                !bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8)) throw new McpException($"图层 {layer.name} 的 PNG 无效。");
            int width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));
            int height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
            if (width <= 0 || height <= 0 || (long)width * height > 16_777_216)
                throw new McpException($"图层 {layer.name} 的 PNG 尺寸无效或超过 16777216 像素。");
            using var input = new MemoryStream(bytes);
            using var bitmap = new Bitmap(input);
            var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int left = width, top = height, right = -1, bottom = -1;
            try
            {
                var row = new int[width];
                for (int y = 0; y < height; y++)
                {
                    token.ThrowIfCancellationRequested();
                    Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, width);
                    for (int x = 0; x < width; x++)
                    {
                        if ((row[x] >> 24) == 0) continue;
                        left = Math.Min(left, x);
                        right = Math.Max(right, x);
                        top = Math.Min(top, y);
                        bottom = y;
                    }
                }
            }
            finally { bitmap.UnlockBits(data); }
            return cache[layer.png] = new(Convert.ToHexString(SHA256.HashData(bytes)), width, height,
                right < 0 ? null : new(left, top, right - left + 1, bottom - top + 1));
        }
    }
}
