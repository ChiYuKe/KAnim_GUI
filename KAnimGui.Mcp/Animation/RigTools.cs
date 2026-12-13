using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using static KAnimStudio.EditorScml;

namespace KAnimGui.Mcp.Animation;

internal sealed record RigBinding(string Layer, string? Parent = null, double PivotX = 0, double PivotY = 0);

[McpServerToolType]
internal sealed class RigTools(AnimationSession session)
{
    [McpServerTool(Name = "create_character_rig", UseStructuredContent = true)]
    [Description("批量绑定当前动作的已有图层。每项指定 layer、parent、pivotX、pivotY；省略 parent 表示根，轴心默认居中。未列出的图层不变。子层关键帧相对父层中心，不自动补偿位置。")]
    public AnimationStatus Create(RigBinding[] bindings, string? animation = null) => session.Run(() =>
        session.Change(animation, clip =>
        {
            if (bindings == null || bindings.Length == 0 || bindings.Length > clip.layers.Length)
                throw new McpException("请提供至少一个绑定，且数量不超过动作中的图层数。");
            var layers = clip.layers.ToArray();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var binding in bindings)
            {
                if (binding == null || !seen.Add(binding.Layer)) throw new McpException("绑定为空或图层重复。");
                var index = Find(layers, binding.Layer);
                layers[index] = layers[index] with
                {
                    parent = binding.Parent, pivotX = binding.PivotX, pivotY = binding.PivotY,
                    parentAnchor = null, mountAnchor = null
                };
            }
            return clip with { layers = layers };
        }));

    [McpServerTool(Name = "set_layer_parent", UseStructuredContent = true)]
    [Description("设置或解除同一角色内的父级。可同时指定 parentAnchor、mountAnchor，以父挂点为原点、子安装点为轴。keepWorldTransform=true 逐帧反解并保持世界姿态，否则保留局部键。")]
    public AnimationStatus SetParent(string layer, string? parent = null, string? animation = null,
        bool keepWorldTransform = false, string? parentAnchor = null, string? mountAnchor = null) => session.Run(() =>
        session.Change(animation, clip =>
        {
            int index = Find(clip.layers, layer);
            var next = clip.layers[index] with { parent = parent, parentAnchor = parentAnchor, mountAnchor = mountAnchor };
            Layer? target = parent == null ? null : clip.layers[Find(clip.layers, parent)];
            if (parentAnchor != null || mountAnchor != null)
            {
                if (target == null || Point(target, parentAnchor) == null || Point(next, mountAnchor) == null)
                    throw new McpException("请先校准父连接点和子安装点。 ");
            }
            if (keepWorldTransform)
            {
                // Solve in actor space: the common root, including any reflection, cancels out.
                var before = BakeRange(clip, 0, clip.frames, applyRoot: false);
                var parentTrack = parent == null ? null : before.layers[Find(clip.layers, parent)];
                next = next with { keys = Enumerable.Range(0, clip.frames).Select(frame =>
                {
                    var world = Sample(before.layers[index], frame);
                    var p = parentTrack == null ? new Key(frame, 0, 0, 0, 100, 100) : Sample(parentTrack, frame);
                    if (world.opacity > p.opacity + 1e-8) throw new McpException($"第 {frame} 帧父级透明度不足，无法保持原姿态。");
                    var (x, y) = InverseVector(p, world.x - p.x, world.y - p.y);
                    var local = new Key(frame, x, y, world.angle - p.angle, world.scale * 100 / p.scale,
                        p.opacity == 0 ? 100 : Math.Min(100, world.opacity * 100 / p.opacity), "instant");
                    var (dx, dy) = Offset(next, target, local);
                    return local with { x = x - dx, y = y - dy };
                }).ToArray() };
            }
            var layers = clip.layers.ToArray();
            layers[index] = next;
            return clip with { layers = layers };
        }));

    [McpServerTool(Name = "set_layer_pivot", UseStructuredContent = true)]
    [Description("设置旋转和缩放的轴心。pivotX、pivotY 为未缩放图片中心向右、向下的像素偏移，(0,0) 恢复居中。")]
    public AnimationStatus SetPivot(string layer, double pivotX, double pivotY, string? animation = null) =>
        Update(layer, animation, current => current with { pivotX = pivotX, pivotY = pivotY });

    private AnimationStatus Update(string name, string? animation, Func<Layer, Layer> edit) => session.Run(() =>
        session.Change(animation, clip =>
        {
            var layers = clip.layers.ToArray();
            int index = Find(layers, name);
            layers[index] = edit(layers[index]);
            return clip with { layers = layers };
        }));

    private static int Find(Layer[] layers, string name)
    {
        int index = Array.FindIndex(layers, l => l.name == name);
        return index >= 0 ? index : throw new McpException($"未找到图层：{name}");
    }

    private static bool Bound(Layer layer) => layer.parent != null || layer.pivotX != 0 || layer.pivotY != 0 ||
        layer.actorId != null || layer.templateTrack != null;

    internal static void ValidateRig(Draft clip)
    {
        if (clip.layers.Any(Bound)) Order(clip.layers);
    }

    // Compute parents before children without changing paint order. Studio caps clips at 256 layers.
    private static List<(int Index, int Parent)> Order(Layer[] layers)
    {
        var indices = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < layers.Length; i++)
            if (string.IsNullOrWhiteSpace(layers[i].name) || !indices.TryAdd(layers[i].name, i))
                throw new InvalidDataException("图层名为空或重复。");
        var state = new byte[layers.Length];
        var result = new List<(int, int)>();
        void Visit(int i)
        {
            if (state[i] == 2) return;
            var layer = layers[i];
            if (state[i] == 1) throw new InvalidDataException($"图层 {layer.name} 的父级绑定形成循环。");
            if (!double.IsFinite(layer.pivotX) || !double.IsFinite(layer.pivotY))
                throw new InvalidDataException($"图层 {layer.name} 的轴心坐标无效。");
            state[i] = 1;
            int parent = -1;
            if (layer.parent != null)
            {
                if (!indices.TryGetValue(layer.parent, out parent))
                    throw new InvalidDataException($"图层 {layer.name} 缺少父层 {layer.parent}。");
                if (layers[parent].actorId != layer.actorId) throw new InvalidDataException("不能跨角色设置父级。");
                Visit(parent);
            }
            state[i] = 2;
            result.Add((i, parent));
        }
        for (int i = 0; i < layers.Length; i++) Visit(i);
        return result;
    }

    internal static Draft Bake(Draft clip) => BakeRange(clip, 0, clip.frames);

    internal static Draft BakeFrame(Draft clip, int frame)
    {
        if (frame < 0 || frame >= clip.frames) throw new ArgumentOutOfRangeException(nameof(frame));
        return BakeRange(clip, frame, 1);
    }

    private static Draft BakeRange(Draft clip, int start, int count, bool applyRoot = true)
    {
        if (!clip.layers.Any(Bound)) return clip;
        var layers = clip.layers.ToArray();
        foreach (var (index, parent) in Order(layers))
        {
            var layer = layers[index];
            if (!Bound(layer)) continue;
            var keys = new Key[count];
            for (int i = 0; i < count; i++)
            {
                int frame = start + i;
                var local = Sample(layer, frame);
                var (ox, oy) = Offset(layer, parent < 0 ? null : clip.layers[parent], local);
                var x = local.x + ox;
                var y = local.y + oy;
                if (parent < 0)
                    keys[i] = new Key(frame, x, y, local.angle, local.scale, local.opacity);
                else
                {
                    var world = Bound(clip.layers[parent]) ? layers[parent].keys[i] : Sample(layers[parent], frame);
                    var (dx, dy) = TransformVector(world, x, y);
                    keys[i] = new Key(frame, world.x + dx, world.y + dy, world.angle + local.angle,
                        world.scale / 100 * local.scale, world.opacity / 100 * local.opacity);
                }
            }
            layers[index] = layer with { keys = keys, parent = null, pivotX = 0, pivotY = 0,
                parentAnchor = null, mountAnchor = null, templateTrack = null, actorId = null };
        }
        // Apply the root only after all descendants have consumed their parent's actor-local pose.
        if (applyRoot && clip.actors is { Length: > 0 })
        {
            var actors = clip.actors.ToDictionary(a => a.id);
            for (var i = 0; i < layers.Length; i++)
            {
                if (clip.layers[i].actorId is not { } id) continue;
                var actor = actors[id];
                var layer = layers[i];
                layers[i] = layer with { keys = layer.keys.Select(k => ApplyRoot(k, actor)).ToArray(),
                    hidden = actor.hidden || layer.hidden, flipX = layer.flipX ^ actor.mirrored };
            }
        }
        var result = clip with { layers = layers, actors = null };
        Validate(result);
        return result;
    }

    private static Anchor? Point(Layer layer, string? name) => layer.anchors?.FirstOrDefault(a => a.name == name);

    private static (double X, double Y) Offset(Layer layer, Layer? parent, Key key)
    {
        if (parent != null && Point(parent, layer.parentAnchor) is { } socket && Point(layer, layer.mountAnchor) is { } mount)
        {
            var (x, y) = TransformVector(key, mount.x, mount.y);
            return (socket.x - x, socket.y - y);
        }
        var (px, py) = TransformVector(key, layer.pivotX - (layer.templateTrack?.offsetX ?? 0),
            layer.pivotY - (layer.templateTrack?.offsetY ?? 0));
        return (layer.pivotX - px, layer.pivotY - py);
    }

    internal static Key ApplyRoot(Key local, Actor actor)
    {
        var sign = actor.mirrored ? -1 : 1;
        var scale = actor.scale / 100;
        return local with { x = actor.x + sign * local.x * scale, y = actor.y + local.y * scale,
            angle = sign * local.angle, scale = local.scale * scale };
    }

    internal static (double X, double Y) WorldPoint(Layer baked, int frame, double x, double y)
    {
        var pose = Sample(baked, frame);
        var (dx, dy) = TransformVector(pose, baked.flipX ? -x : x, y);
        return (pose.x + dx, pose.y + dy);
    }

    internal static (double X, double Y) InverseVector(Key pose, double x, double y) =>
        TransformVector(pose with { angle = -pose.angle, scale = 10000 / pose.scale }, x, y);

    private static (double X, double Y) TransformVector(Key pose, double x, double y)
    {
        var (sin, cos) = Math.SinCos((pose.angle % 360) * (Math.PI / 180));
        var scale = pose.scale / 100;
        return ((x * cos - y * sin) * scale, (x * sin + y * cos) * scale);
    }
}
