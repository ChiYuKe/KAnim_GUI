using System.ComponentModel;
using System.Drawing.Imaging;
using KAnimGui.Application.Conversion;
using KAnimGui.Mcp.Conversion;
using KAnimGui.Mcp.Security;
using KAnimStudio;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using static KAnimStudio.EditorScml;
using static KAnimGui.Mcp.Animation.AnimationSession;

namespace KAnimGui.Mcp.Animation;

internal sealed record SavedProject(string ScmlPath);
internal sealed record KeyEdit(string Layer, int Frame, double? X = null, double? Y = null,
    double? Angle = null, double? Scale = null, double? Opacity = null, string? Interpolation = null);
internal sealed record FramePreview(string Animation, int Frame, int Size, string PngBase64);

[McpServerToolType]
internal sealed class AnimationTools(AnimationSession session, IConversionService converter)
{
    [McpServerTool(Name = "create_animation_project", UseStructuredContent = true)]
    [Description("创建 Studio 草稿。默认后台制作，live=true 在允许 MCP 的空白高级编辑器中新建。replace=true 放弃会话中未保存的草稿。")]
    public AnimationStatus Create(string name, string animation = "idle", double fps = 24, int frames = 48,
        bool looping = true, bool live = false, bool replace = false) => session.Run(() =>
        session.Start(new Draft(name, animation, fps, frames, [], looping: looping), live, replace));

    [McpServerTool(Name = "open_animation_project", UseStructuredContent = true)]
    [Description("载入 Studio 原生 SCML 副本，或省略 scmlPath 并设 live=true 连接已获授权的当前编辑器。replace=true 放弃会话未保存草稿。")]
    public AnimationStatus Open(string? scmlPath = null, bool live = false, bool replace = false) => session.Run(() =>
    {
        if (live && scmlPath == null) return session.Attach(replace);
        var path = Input(scmlPath ?? throw new McpException("请指定 scmlPath。"), ".scml");
        long bytes = 0;
        var draft = EditorScml.Read(path, image =>
        {
            bytes += new FileInfo(Input(image, ".png")).Length;
            if (bytes > 64L * 1024 * 1024) throw new InvalidDataException("PNG 总量超过 64 MB。");
        }) ?? throw new McpException("只支持 KAnim Studio 制作的可编辑 SCML 工程。");
        return session.Start(draft, live, replace, loaded: true);
    });

    [McpServerTool(Name = "get_animation_project", ReadOnly = true, Destructive = false, UseStructuredContent = true)]
    [Description("查看本次会话中的工程快照、动作、图层和素材。includeKeys=true 包含关键帧。编辑器手动修改后请重新连接。")]
    public AnimationProject Get(bool includeKeys = false) => session.Run(() => session.Inspect(includeKeys));

    [McpServerTool(Name = "import_sprite", Destructive = false, UseStructuredContent = true)]
    [Description("从允许的目录导入 PNG 到素材库，默认使用文件名，可指定 name。")]
    public AnimationStatus Import(string pngPath, string? name = null) => session.Run(() =>
    {
        var root = session.Current;
        string path = Input(pngPath, ".png");
        name ??= Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrWhiteSpace(name) || name.Length > 100 || Sprites(root).Any(l => l.name == name || l.asset == name))
            throw new McpException("素材名称为空、过长或已存在。");
        var bytes = File.ReadAllBytes(path);
        using var stream = new MemoryStream(bytes);
        using var image = Image.FromStream(stream);
        if (image.RawFormat.Guid != ImageFormat.Png.Guid) throw new McpException("请选择 PNG 图片。");
        var sprite = new Layer(name, "data:image/png;base64," + Convert.ToBase64String(bytes), [], false);
        return session.Edit(root with { palette = [.. root.palette ?? [], sprite] });
    });

    [McpServerTool(Name = "create_animation", Destructive = false, UseStructuredContent = true)]
    [Description("新增空动作。后续工具用 animation 指定该动作，省略时操作首个动作。")]
    public AnimationStatus AddClip(string name, double fps = 24, int frames = 48, bool looping = true) => session.Run(() =>
    {
        var root = session.Current;
        return session.Edit(root with { additional = [.. root.additional ?? [], new Draft(root.name, name, fps, frames, [], looping: looping)] });
    });

    [McpServerTool(Name = "add_animation_layer", Destructive = false, UseStructuredContent = true)]
    [Description("将素材添加为图层，index=0 为顶层。fromFrame 指定图层开始出场的帧，重复素材会保留共享 asset 和锚点。")]
    public AnimationStatus AddLayer(string sprite, string? name = null, string? animation = null, int index = 0,
        int fromFrame = 0) => session.Run(() =>
        session.Change(animation, clip =>
        {
            if (fromFrame < 0 || fromFrame >= clip.frames) throw new McpException("fromFrame 超出动作范围。");
            var image = FindSprite(session.Current, sprite);
            var layers = clip.layers.ToList();
            if (index < 0 || index > layers.Count) throw new McpException("index 超出图层范围。");
            var layerName = name ?? image.name;
            if (layers.Any(l => l.name == layerName))
            {
                if (name != null) throw new McpException("图层名称已存在。");
                for (var suffix = 1; ; suffix++)
                {
                    var candidate = $"{layerName}_{suffix}";
                    if (layers.All(l => l.name != candidate)) { layerName = candidate; break; }
                }
            }
            var assetName = image.asset ?? image.name;
            var instance = new Layer(layerName, image.png,
                fromFrame == 0 ? [new Key(0, 0, 0, 0, 100, 100)] : [], false,
                pivotX: image.pivotX, pivotY: image.pivotY,
                asset: layerName == assetName ? null : assetName, anchors: image.anchors);
            layers.Insert(index, instance);
            var order = InsertLayer(clip, index, fromFrame, index);
            return clip with { layers = layers.ToArray(), order = order.Length == 0 ? null : order };
        }));

    [McpServerTool(Name = "remove_animation_layer", Destructive = false, UseStructuredContent = true)]
    [Description("删除指定动作中的图层，并同步清理逐帧出场顺序。子图层解除父级绑定。")]
    public AnimationStatus RemoveLayer(string layer, string? animation = null) => session.Run(() =>
        session.Change(animation, clip =>
        {
            var index = Array.FindIndex(clip.layers, l => l.name == layer);
            if (index < 0) throw new McpException("未找到图层 " + layer);
            var layers = clip.layers.Where((_, i) => i != index)
                .Select(l => l.parent == layer ? l with { parent = null, pivotX = 0, pivotY = 0, parentAnchor = null, mountAnchor = null } : l).ToArray();
            var order = AnimationSession.RemoveLayer(clip, index);
            return clip with { layers = layers, order = order.Length == 0 ? null : order };
        }));

    [McpServerTool(Name = "set_layer_visibility", UseStructuredContent = true)]
    [Description("设置图层是否隐藏，隐藏会作用于整个动作。")]
    public AnimationStatus Visibility(string layer, bool hidden, string? animation = null) => session.Run(() =>
        session.Change(animation, clip =>
        {
            var index = Array.FindIndex(clip.layers, l => l.name == layer);
            if (index < 0) throw new McpException("未找到图层 " + layer);
            var layers = clip.layers.ToArray();
            layers[index] = layers[index] with { hidden = hidden };
            return clip with { layers = layers };
        }));

    [McpServerTool(Name = "move_animation_layer", Destructive = false, UseStructuredContent = true)]
    [Description("在指定帧调整图层顺序，slot=0 为当前顺序的最前端。")]
    public AnimationStatus MoveLayer(string layer, int slot, string? animation = null, int frame = 0) => session.Run(() =>
        session.Change(animation, clip =>
        {
            if (frame < 0 || frame >= clip.frames) throw new McpException("帧号超出动作范围。");
            var index = Array.FindIndex(clip.layers, l => l.name == layer);
            if (index < 0) throw new McpException("未找到图层 " + layer);
            var order = AnimationSession.MoveLayer(clip, frame, index, slot);
            return clip with { order = order.Length == 0 ? null : order };
        }));

    [McpServerTool(Name = "set_animation_timing", UseStructuredContent = true)]
    [Description("设置总帧数、帧率及是否循环。缩短时如会丢失关键帧则拒绝。")]
    public AnimationStatus Timing(string? animation = null, int? frames = null, double? fps = null, bool? looping = null) =>
        session.Run(() => session.Change(animation, clip => clip with
        { frames = frames ?? clip.frames, fps = fps ?? clip.fps, looping = looping ?? clip.looping }));

    [McpServerTool(Name = "set_keyframe", UseStructuredContent = true)]
    [Description("插入或更新关键帧，帧号从零开始。x 向右、y 向下，angle 顺时针度数，scale/opacity 为百分比。未指定值沿用该帧姿态。")]
    public AnimationStatus Keyframe(string layer, int frame, string? animation = null, double? x = null, double? y = null,
        double? angle = null, double? scale = null, double? opacity = null, string? interpolation = null) =>
        Batch([new(layer, frame, x, y, angle, scale, opacity, interpolation)], animation);

    [McpServerTool(Name = "batch_set_keyframes", UseStructuredContent = true)]
    [Description("按顺序写入同一动作的多个图层关键帧，每项包含 layer、frame 及可选 x/y/angle/scale/opacity/interpolation。最多 1000 项，全部成功后一次提交，可整批撤销。")]
    public AnimationStatus Batch(KeyEdit[] edits, string? animation = null) => session.Run(() =>
        session.Change(animation, clip =>
        {
            if (edits is not { Length: >= 1 and <= 1000 }) throw new McpException("请提供 1–1000 项关键帧修改。");
            var layers = clip.layers.ToArray();
            foreach (var edit in edits)
            {
                if (edit == null || edit.Frame < 0 || edit.Frame >= clip.frames) throw new McpException("帧号超出动作范围。");
                int index = Array.FindIndex(layers, l => l.name == edit.Layer);
                if (index < 0) throw new McpException("未找到图层 " + edit.Layer);
                var track = layers[index];
                var pose = Sample(track, edit.Frame);
                var keys = track.keys.Length == 0 && edit.Frame > 0
                    ? [new Key(0, 0, 0, 0, 100, 100)]
                    : track.keys.ToList();
                var key = pose with { x = edit.X ?? pose.x, y = edit.Y ?? pose.y, angle = edit.Angle ?? pose.angle,
                    scale = edit.Scale ?? pose.scale, opacity = edit.Opacity ?? pose.opacity,
                    interpolation = edit.Interpolation ?? pose.interpolation };
                int at = keys.FindIndex(k => k.frame >= edit.Frame);
                if (at < 0) keys.Add(key);
                else if (keys[at].frame == edit.Frame) keys[at] = key;
                else keys.Insert(at, key);
                layers[index] = track with { keys = keys.ToArray() };
            }
             return clip with { layers = layers };
         }));

    [McpServerTool(Name = "delete_keyframe", Destructive = false, UseStructuredContent = true)]
    [Description("删除指定图层指定帧的关键帧。")]
    public AnimationStatus DeleteKeyframe(string layer, int frame, string? animation = null) => session.Run(() =>
        session.Change(animation, clip =>
        {
            if (frame < 0 || frame >= clip.frames) throw new McpException("帧号超出动作范围。");
            var index = Array.FindIndex(clip.layers, l => l.name == layer);
            if (index < 0) throw new McpException("未找到图层 " + layer);
            var layers = clip.layers.ToArray();
            layers[index] = layers[index] with { keys = layers[index].keys.Where(k => k.frame != frame).ToArray() };
            return clip with { layers = layers };
        }));

    [McpServerTool(Name = "set_transform", UseStructuredContent = true)]
    [Description("设置指定帧图层的位置、顺时针角度、缩放和透明度百分比，自动创建关键帧。")]
    public AnimationStatus Transform(string layer, int frame, string? animation = null, double? x = null, double? y = null,
        double? angle = null, double? scale = null, double? opacity = null) => Keyframe(layer, frame, animation, x, y, angle, scale, opacity);

    [McpServerTool(Name = "set_interpolation", UseStructuredContent = true)]
    [Description("设置从该帧到下一关键帧的插值，linear 线性、instant 保持或 smooth 缓入缓出。")]
    public AnimationStatus Interpolation(string layer, int frame, string interpolation, string? animation = null) =>
        Keyframe(layer, frame, animation, interpolation: interpolation);

    [McpServerTool(Name = "undo_animation", UseStructuredContent = true)]
    [Description("撤销最近一次成功的 MCP 动画编辑，最多 32 步。已保存的文件保留。")]
    public AnimationStatus Undo() => session.Run(session.Undo);

    [McpServerTool(Name = "preview_animation", ReadOnly = true, Destructive = false, UseStructuredContent = true)]
    [Description("渲染指定帧，返回透明正方形 PNG Base64，size 为像素边长。")]
    public FramePreview Preview(int frame = 0, string? animation = null, int size = 512) => session.Run(() =>
    {
        var clip = Clips(session.Current).FirstOrDefault(c => animation == null || c.animation == animation)
            ?? throw new McpException("未找到动作。");
        if (frame < 0 || frame >= clip.frames || size is < 1 or > 4096) throw new McpException("帧号越界或尺寸不在 1–4096 内。");
        return new FramePreview(clip.animation, frame, size, AnimationFrameRenderer.Render(clip, frame, size));
    });

    [McpServerTool(Name = "save_animation_project", Destructive = false, UseStructuredContent = true)]
    [Description("在 Workspace/Output/SCML 保存新副本，返回 scmlPath。同名自动编号，不覆盖原工程。")]
    public SavedProject SaveProject() => session.Run(() => new SavedProject(session.Save()));

    [McpServerTool(Name = "export_animation", Destructive = false, UseStructuredContent = true)]
    [Description("先保存独立 SCML 快照，再按帧插值编译为 KAnim 三件套，输出至 Workspace/Output/KAnim 下的新目录。")]
    public Task<McpConversionResponse> Export(CancellationToken cancellationToken = default)
    {
        var request = session.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Clips(session.Current).Any(c => c.layers.Length == 0)) throw new McpException("每个动作至少需要一个图层。");
            string target = Path.Combine(session.Storage.Kanim, $"{session.Current.name}-{Guid.NewGuid():N}");
            RejectLinks(target);
            McpPathPolicy.FromEnvironment().ValidateOutputDirectory(target);
            return new ScmlToKanimToolRequest(session.Save(), target, Interpolate: true);
        });
        return new ConversionTools(converter).ConvertScmlToKanimAsync(request, cancellationToken);
    }
}
