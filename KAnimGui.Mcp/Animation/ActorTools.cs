using System.ComponentModel;
using System.Security.Cryptography;
using KAnimStudio;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using static KAnimGui.Mcp.Animation.AnimationSession;
using static KAnimStudio.EditorScml;

namespace KAnimGui.Mcp.Animation;

internal sealed record ActorAppearance(string Layer, string Sprite, string? Mount = null);
internal sealed record ActorPart(string Source, string Layer, string Symbol, string Sprite, int SourceFrame,
    int DrawOrder, Key? ReferencePose, Anchor[] Anchors);
internal sealed record ActorResult(AnimationStatus Status, string ActorId, int ReferenceFrame, ActorPart[] Layers,
    string[] Missing, string[] Unbound, TemplateMarker[] Markers);
internal sealed record AnchorEdit(string Layer, Anchor[] Anchors, string? AssetId = null);
internal sealed record SpriteCalibration(string Layer, string AssetId, int Width, int Height, int? SourceFrame,
    int[]? Crop, Anchor[] Anchors);
internal sealed record CalibrationSet(int Version, string Coordinates, SpriteCalibration[] Items);

[McpServerToolType]
internal sealed class ActorTools(AnimationSession session)
{
    internal static int SourceFrame(int frame, double fps, Actor actor)
    {
        long source = (long)Math.Floor(frame * actor.sourceFps / fps + 1e-9);
        return (int)(actor.loop ? source % actor.sourceFrames : Math.Min(source, actor.sourceFrames - 1));
    }

    private Draft Clip(string? animation) => Clips(session.Current).FirstOrDefault(c => animation == null || c.animation == animation)
        ?? throw new McpException("未找到动作。");

    private static Actor FindActor(Draft clip, string id) => clip.actors?.FirstOrDefault(a => a.id == id)
        ?? throw new McpException("未找到角色 " + id);

    [McpServerTool(Name = "insert_template_actor", Destructive = false, UseStructuredContent = true)]
    [Description("将模板动作插入当前动作前景。motion 传模板动作 ID 或工程动作名。保留当前时间轴，按时间取样，referenceFrame 只选择参考姿态。mirrored 绕 (x,y) 镜像。mode 为 playback 或 editable，后者允许按原轨迹编辑增量。appearance 指定源图层、工程素材及可选同名安装点。")]
    public ActorResult Insert(string template, string motion, string actorId, string? animation = null, int referenceFrame = 0,
        double x = 0, double y = 0, bool mirrored = false, double scale = 100, string mode = "playback",
        ActorAppearance[]? appearance = null) => session.Run(() =>
    {
        var clip = Clip(animation);
        if (string.IsNullOrWhiteSpace(actorId) || actorId.Length > 64 || actorId.Trim() != actorId ||
            clip.actors?.Any(a => a.id.Equals(actorId, StringComparison.OrdinalIgnoreCase)) == true)
            throw new McpException("角色 ID 为空、过长或已存在。");
        var (source, missing, markers) = AnimationTemplates.ActorSource(template, motion);
        if (referenceFrame < 0 || referenceFrame >= source.frames) throw new McpException("参考帧超出模板动作范围。");
        if ((clip.layers.Length + source.layers.Length) * clip.frames > 500000 || clip.layers.Length + source.layers.Length > 512)
            throw new McpException("插入角色后超过动作图层或关键帧预算。");
        var actor = new Actor(actorId, template, motion, source.frames, source.fps, referenceFrame, x, y,
            scale, mirrored, mode: mode, loop: source.looping, markers: markers, missing: missing);
        var frames = Enumerable.Range(0, clip.frames).Select(f => SourceFrame(f, clip.fps, actor)).ToArray();
        var order = new List<LayerOrder>();
        for (int f = 0; f < frames.Length; f++)
        {
            var ids = Visible(source, frames[f]).Select(i => i + clip.layers.Length).Concat(Visible(clip, f)).ToArray();
            if (order.Count == 0 || !ids.SequenceEqual(order[^1].ids)) order.Add(new(f, ids));
        }
        var sprites = Sprites(session.Current).ToArray();
        var originals = new Dictionary<string, Layer>();
        var layers = source.layers.Select(layer =>
        {
            var track = layer.templateTrack!;
            var asset = track.asset;
            for (int i = 1; sprites.Any(l => (l.asset ?? l.name) == asset && l.png != layer.png); i++)
                asset = $"{track.asset}_{i}";
            track = track with { asset = asset };
            var keys = frames.Select((sf, f) => (sf, f)).Where(p => track.drawOrder[p.sf] >= 0)
                .Select(p => Sample(layer, p.sf) with { frame = p.f }).ToArray();
            var anchors = TemplateAnchors(track, markers, referenceFrame);
            originals.TryAdd(asset, new Layer(asset, layer.png, [], false, anchors: anchors));
            return layer with { name = actorId + "." + layer.name, asset = asset, actorId = actorId,
                keys = keys, templateTrack = track, anchors = anchors };
        }).ToArray();
        if (appearance is { Length: > 0 }) Replace(layers, actorId, appearance);
        var next = clip with { layers = [.. clip.layers, .. layers], actors = [.. clip.actors ?? [], actor], order = order.ToArray() };
        var status = Commit(next, originals.Values);
        var parts = layers.Select((layer, i) =>
        {
            var t = layer.templateTrack!;
            int slot = t.drawOrder[referenceFrame];
            return new ActorPart(source.layers[i].name, layer.name, t.symbol, layer.asset!, t.sourceFrame,
                slot, slot < 0 ? null : Sample(source.layers[i], referenceFrame), layer.anchors ?? []);
        }).ToArray();
        // Original matrices are absolute. A marker alone does not imply a reliable parent relationship.
        return new ActorResult(status, actorId, referenceFrame, parts, missing, layers.Select(l => l.name).ToArray(),
            markers.Where(m => m.frame == referenceFrame).ToArray());
    });

    private static Anchor[] TemplateAnchors(TemplateTrack track, TemplateMarker[] markers, int referenceFrame)
    {
        var key = track.keys.FirstOrDefault(k => k.frame == referenceFrame) ?? track.keys[0];
        var points = markers.Where(m => m.frame == key.frame && m.symbol == track.symbol && m.sourceFrame == track.sourceFrame).Take(2).ToArray();
        if (points.Length != 1) return [];
        var (x, y) = RigTools.InverseVector(key, points[0].x - key.x, points[0].y - key.y);
        return [new(track.symbol, x, y, "template")];
    }

    // Keep source images available for overlays even if the last instance is dressed differently.
    private AnimationStatus Commit(Draft clip, IEnumerable<Layer> originals)
    {
        var root = session.Current;
        var next = root.animation == clip.animation ? clip : root with
        {
            additional = root.additional!.Select(c => c.animation == clip.animation ? clip : c).ToArray()
        };
        var used = Sprites(next).Select(l => (l.asset ?? l.name, l.png)).ToHashSet();
        var extra = originals.Where(l => used.Add((l.name, l.png))).ToArray();
        return session.Edit(extra.Length == 0 ? next : next with { palette = [.. next.palette ?? [], .. extra] });
    }

    [McpServerTool(Name = "set_actor_transform", UseStructuredContent = true)]
    [Description("设置角色根位置、百分比缩放、镜像和整段隐藏。省略的值不变，不重写角色的局部键。")]
    public AnimationStatus Transform(string actorId, string? animation = null, double? x = null, double? y = null,
        double? scale = null, bool? mirrored = null, bool? hidden = null) => session.Run(() => session.Change(animation, clip =>
    {
        var a = FindActor(clip, actorId);
        var next = a with { x = x ?? a.x, y = y ?? a.y, scale = scale ?? a.scale,
            mirrored = mirrored ?? a.mirrored, hidden = hidden ?? a.hidden };
        return clip with { actors = clip.actors!.Select(actor => actor.id == actorId ? next : actor).ToArray() };
    }));

    [McpServerTool(Name = "set_actor_appearance", UseStructuredContent = true)]
    [Description("批量替换单个角色的图片。layer 为插入结果的源图层名或完整图层名，sprite 为工程素材名。指定 mount 时按两张图的同名安装点对齐，缺失则拒绝整批操作。")]
    public AnimationStatus Dress(string actorId, ActorAppearance[] appearance, string? animation = null) => session.Run(() =>
    {
        var clip = Clip(animation);
        FindActor(clip, actorId);
        var layers = clip.layers.ToArray();
        Replace(layers, actorId, appearance);
        var originals = clip.layers.Where(l => l.actorId == actorId).Select(l =>
            new Layer(l.asset ?? l.name, l.png, [], false, anchors: l.anchors));
        return Commit(clip with { layers = layers }, originals);
    });

    private void Replace(Layer[] layers, string actorId, ActorAppearance[] changes)
    {
        if (changes == null || changes.Length == 0 || changes.Length > layers.Length) throw new McpException("请指定要更换的部件。");
        var seen = new HashSet<int>();
        foreach (var change in changes)
        {
            if (change == null) throw new McpException("换装项为空。");
            var index = Array.FindIndex(layers, l => l.actorId == actorId && (l.name == change.Layer || l.name == actorId + "." + change.Layer));
            if (index < 0 || !seen.Add(index)) throw new McpException("角色图层不存在或重复：" + change.Layer);
            var current = layers[index];
            var track = current.templateTrack ?? throw new McpException("该图层没有模板来源。");
            var sprite = FindSprite(session.Current, change.Sprite);
            var mount = change.Mount ?? current.mountAnchor;
            if (mount != null)
            {
                var before = current.anchors?.FirstOrDefault(a => a.name == mount && a.source != "estimated");
                var after = sprite.anchors?.FirstOrDefault(a => a.name == mount && a.source != "estimated");
                if (before == null || after == null) throw new McpException("换装前后均需校准安装点：" + mount);
                track = track with { offsetX = track.offsetX + before.x - after.x, offsetY = track.offsetY + before.y - after.y };
            }
            layers[index] = current with { png = sprite.png, asset = sprite.asset ?? sprite.name,
                anchors = sprite.anchors ?? [], templateTrack = track };
        }
    }

    [McpServerTool(Name = "set_actor_delta", UseStructuredContent = true)]
    [Description("在 editable 角色的未改绑图层上，按原始模板轨迹重设闭区间的动作增量。dx、dy 为角色像素，angle 为顺时针增量，scale 为百分比乘数。重复调用不累加，默认值恢复原轨迹。")]
    public AnimationStatus Delta(string layer, int startFrame, int endFrame, double dx = 0, double dy = 0, double angle = 0,
        double scale = 100, string? animation = null) => session.Run(() => session.Change(animation, clip =>
    {
        int index = Array.FindIndex(clip.layers, l => l.name == layer);
        if (index < 0 || startFrame < 0 || endFrame >= clip.frames || endFrame < startFrame) throw new McpException("图层或帧范围无效。");
        var current = clip.layers[index];
        if (current.actorId == null || current.parent != null || current.templateTrack is not { } t ||
            FindActor(clip, current.actorId) is not { mode: "editable" } actor) throw new McpException("请选择未改绑的 editable 模板角色图层。");
        var original = current with { keys = t.keys };
        var keys = current.keys.Where(k => k.frame < startFrame || k.frame > endFrame).ToList();
        // Keep existing keys intact. Only fill the adjacent gap if the new boundary would alter interpolation.
        var left = Array.FindLastIndex(current.keys, k => k.frame < startFrame);
        if (left < 0 || current.keys[left].interpolation != "instant")
            for (int f = left < 0 ? 0 : current.keys[left].frame + 1; f < startFrame; f++) keys.Add(Sample(current, f));
        var right = Array.FindIndex(current.keys, k => k.frame > endFrame);
        if (endFrame + 1 < clip.frames && (right < 0 || current.keys[right].frame != endFrame + 1))
        {
            int stop = right < 0 ? endFrame + 2 : current.keys[right].frame;
            for (int f = endFrame + 1; f < stop; f++) keys.Add(Sample(current, f));
        }
        for (var f = startFrame; f <= endFrame; f++)
        {
            var key = Sample(original, SourceFrame(f, clip.fps, actor));
            keys.Add(key with { frame = f, x = key.x + dx, y = key.y + dy, angle = key.angle + angle, scale = key.scale * scale / 100 });
        }
        var layers = clip.layers.ToArray();
        layers[index] = current with { keys = keys.OrderBy(k => k.frame).ToArray() };
        return clip with { layers = layers };
    }));

    private static string AssetId(Layer layer) => Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(layer.png[(layer.png.IndexOf(',') + 1)..])));

    [McpServerTool(Name = "get_sprite_anchors", ReadOnly = true, Destructive = false, UseStructuredContent = true)]
    [Description("查询图层或素材库 PNG 的校准表。按 PNG 内容哈希跨工程复用，坐标为未缩放图片中心向右、向下的像素。")]
    public CalibrationSet Anchors(string[] layers, string? animation = null) => session.Run(() =>
    {
        var clip = Clip(animation);
        if (layers is not { Length: > 0 and <= 512 }) throw new McpException("请提供 1–512 个图层或素材名称。");
        return new CalibrationSet(1, "center,+x right,+y down,px", layers.Select(name =>
        {
            var layer = clip.layers.FirstOrDefault(l => l.name == name) ?? FindSprite(session.Current, name);
            using var stream = new MemoryStream(Convert.FromBase64String(layer.png[(layer.png.IndexOf(',') + 1)..]));
            using var image = Image.FromStream(stream);
            var t = layer.asset == layer.templateTrack?.asset ? layer.templateTrack : null;
            return new SpriteCalibration(name, AssetId(layer), image.Width, image.Height, t?.sourceFrame, t?.crop, layer.anchors ?? []);
        }).ToArray());
    });

    [McpServerTool(Name = "set_sprite_anchors", UseStructuredContent = true)]
    [Description("一次替换所列图层或未使用素材的挂点，传空 anchors 删除标注。每个挂点含 name,x,y,source（默认 manual）。跨工程复用可传 assetId 校验内容。不会修改其他实例。")]
    public AnimationStatus Calibrate(AnchorEdit[] edits, string? animation = null) => session.Run(() =>
    {
        if (edits is not { Length: > 0 and <= 512 }) throw new McpException("请提供 1–512 项挂点设置。");
        var clip = Clip(animation);
        var layers = clip.layers.ToArray();
        var palette = session.Current.palette?.ToArray() ?? [];
        var seen = new HashSet<string>();
        foreach (var edit in edits)
        {
            if (edit == null || edit.Anchors == null || !seen.Add(edit.Layer)) throw new McpException("缺少挂点或重复设置。");
            var targets = layers.Any(l => l.name == edit.Layer) ? layers : palette;
            int i = Array.FindIndex(targets, l => l.name == edit.Layer);
            if (i < 0) throw new McpException("未找到图层或素材：" + edit.Layer);
            if (edit.AssetId != null && edit.AssetId != AssetId(targets[i])) throw new McpException("挂点校准表与目标 PNG 不匹配。");
            targets[i] = targets[i] with { anchors = edit.Anchors };
        }
        var root = session.Current;
        var next = clip with { layers = layers };
        if (clip != root) next = root with { additional = root.additional!.Select(c => c == clip ? next : c).ToArray() };
        return session.Edit(next with { palette = palette });
    });
}
