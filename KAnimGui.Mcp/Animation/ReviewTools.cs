using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using KAnimStudio;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using static KAnimStudio.EditorScml;

namespace KAnimGui.Mcp.Animation;

internal sealed record ReviewCrop(int Frame, double X, double Y, double Width, double Height);
internal sealed record ReviewStrip(string Animation, int[] FrameIndices, int Size, int Width, int Height, string PngBase64,
    ReviewCrop[] Crops);
internal sealed record ReviewIssue(string Severity, string Code, string? Layer, int? Frame, string Message);
internal sealed record ReviewReport(string Animation, int Frames, bool Looping, bool Valid,
    int ErrorCount, int WarningCount, bool Truncated, ReviewIssue[] Issues);

[McpServerToolType]
internal sealed class ReviewTools(AnimationSession session)
{
    private Draft Clip(string? animation) => AnimationSession.Clips(session.Current)
        .FirstOrDefault(c => animation == null || c.animation == animation) ?? throw new McpException("未找到动作。");

    [McpServerTool(Name = "preview_animation_strip", ReadOnly = true, Destructive = false, UseStructuredContent = true)]
    [Description("从当前草稿的指定动作（默认首个）取帧，返回横排 PNG Base64、帧号和每格世界裁切范围 crops（x/y 为左上角，向右下为正）。帧号从 0 起。默认 startFrame 到 endFrame 等距取 count 帧（含首尾，单帧取首帧）；frames 可指定 1–16 帧覆盖等距采样，保留顺序和重复。size 为每格像素边长 32–256。actorId、layers 取交集，hideLayers 临时排除特效等图层，不写入工程。相机固定在世界中心 cameraX/Y，cameraSize 为世界边长（默认沿用素材适配），zoom 为倍率。默认透明；checkerboard 显示棋盘，showAnchors 标黄可见挂点，overlayTemplate 叠加半透明偏蓝的模板同帧原图。")]
    public ReviewStrip Preview(string? animation = null, int startFrame = 0, int? endFrame = null,
        int count = 8, int size = 160, CancellationToken cancellationToken = default, int[]? frames = null,
        string? actorId = null, string[]? layers = null, string[]? hideLayers = null,
        double cameraX = 0, double cameraY = 0, double? cameraSize = null, double zoom = 1,
        bool checkerboard = false, bool showAnchors = false, bool overlayTemplate = false) => session.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        var clip = Clip(animation);
        if (size is < 32 or > 256) throw new McpException("单帧边长应为 32–256 像素。");
        var indices = SelectFrames(clip, frames, startFrame, endFrame, count);
        var selected = SelectLayers(clip, actorId, layers, hideLayers);
        double side = (cameraSize ?? AnimationFrameRenderer.DefaultSide(clip)) / zoom;
        if (!double.IsFinite(cameraX) || !double.IsFinite(cameraY) || Math.Abs(cameraX) > 1e7 || Math.Abs(cameraY) > 1e7 ||
            !double.IsFinite(zoom) || zoom <= 0 || !double.IsFinite(side) || side is < .01 or > 1e7)
            throw new McpException("相机中心须在 ±10000000 内，zoom 须为正数，缩放后世界边长须为 0.01–10000000。");
        var view = new AnimationFrameRenderer.View(cameraX, cameraY, side, selected, checkerboard, showAnchors,
            overlayTemplate ? TemplateSprites(clip, selected) : null);
        var crops = indices.Select(f => new ReviewCrop(f, cameraX - side / 2, cameraY - side / 2, side, side)).ToArray();
        using var strip = new Bitmap(size * indices.Length, size, PixelFormat.Format32bppArgb);
        using var cell = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(strip))
        {
            for (int i = 0; i < indices.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AnimationFrameRenderer.DrawFrame(cell, clip, indices[i], view);
                graphics.DrawImageUnscaled(cell, i * size, 0);
            }
        }
        using var output = new MemoryStream();
        strip.Save(output, ImageFormat.Png);
        return new ReviewStrip(clip.animation, indices, size, strip.Width, strip.Height,
            Convert.ToBase64String(output.GetBuffer(), 0, (int)output.Length), crops);
    });

    private static int[] SelectFrames(Draft clip, int[]? frames, int start, int? endFrame, int count)
    {
        if (frames != null)
        {
            if (frames.Length is < 1 or > 16 || frames.Any(f => f < 0 || f >= clip.frames))
                throw new McpException($"frames 应包含 1–16 个帧号，范围为 0–{clip.frames - 1}。");
            return frames.ToArray();
        }
        int end = endFrame ?? clip.frames - 1;
        if (start < 0 || start > end || end >= clip.frames)
            throw new McpException($"帧范围应满足 0 ≤ startFrame ≤ endFrame < {clip.frames}。");
        if (count is < 1 or > 16) throw new McpException("请使用 1–16 帧。");
        int length = Math.Min(count, end - start + 1);
        return Enumerable.Range(0, length).Select(i => start + (int)Math.Round((end - start) * (double)i /
            Math.Max(1, length - 1), MidpointRounding.AwayFromZero)).ToArray();
    }

    private static HashSet<string>? SelectLayers(Draft clip, string? actorId, string[]? layers, string[]? hideLayers)
    {
        if (actorId == null && layers == null && hideLayers == null) return null;
        if (actorId != null && clip.actors?.Any(a => a.id == actorId) != true)
            throw new McpException($"未找到角色：{actorId}");
        var selected = clip.layers.Select(l => l.name).ToHashSet(StringComparer.Ordinal);
        foreach (var name in (layers ?? []).Concat(hideLayers ?? []))
            if (!selected.Contains(name)) throw new McpException($"未找到图层：{name}");
        if (actorId != null) selected.IntersectWith(clip.layers.Where(l => l.actorId == actorId).Select(l => l.name));
        if (layers != null) selected.IntersectWith(layers);
        if (hideLayers != null) selected.ExceptWith(hideLayers);
        return selected;
    }

    private Dictionary<string, string> TemplateSprites(Draft clip, HashSet<string>? selected)
    {
        var assets = clip.layers.Where(l => l.templateTrack != null && (selected == null || selected.Contains(l.name)))
            .Select(l => l.templateTrack!.asset).ToHashSet(StringComparer.Ordinal);
        if (assets.Count == 0) throw new McpException("所选范围没有可叠加的模板原始轨迹。");
        var sprites = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var layer in AnimationSession.Sprites(session.Current))
        {
            var asset = layer.asset ?? layer.name;
            if (assets.Contains(asset) && !sprites.TryAdd(asset, layer.png))
                throw new McpException($"模板原图名称不唯一：{asset}");
        }
        foreach (var asset in assets)
            if (!sprites.ContainsKey(asset)) throw new McpException($"缺少模板原图：{asset}");
        return sprites;
    }

    [McpServerTool(Name = "validate_animation", ReadOnly = true, Destructive = false, UseStructuredContent = true)]
    [Description("检查指定动作（默认首个）的空图层列表、PNG、图层可见性和循环首尾跳变。最多返回 64 项，错误优先。valid 表示无错误，警告需结合预览确认。")]
    public ReviewReport ValidateAnimation(string? animation = null, CancellationToken cancellationToken = default) => session.Run(() =>
    {
        const int maxIssues = 64;
        cancellationToken.ThrowIfCancellationRequested();
        var clip = Clip(animation);
        var issues = new List<ReviewIssue>();
        if (clip.layers.Length == 0)
            issues.Add(new("error", "empty_clip", null, null, "动作没有图层。请先导入 PNG 并用 add_animation_layer 添加图层。"));

        var baked = RigTools.Bake(clip with { additional = null });
        bool visible = false;
        for (var layerIndex = 0; layerIndex < baked.layers.Length; layerIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var layer = baked.layers[layerIndex];
            if (!IsPng(layer.png))
                issues.Add(new("error", "invalid_png", layer.name, null, "图层图片缺失或无法解码，请替换为有效 PNG。"));
            if (layer.hidden) continue;
            if (layer.keys.Length > 0 && layer.keys.All(k => k.opacity == 0))
            {
                issues.Add(new("warning", "transparent_layer", layer.name, null, "图层全程透明。请检查关键帧的 opacity（0–100）。"));
                continue;
            }
            var appears = Enumerable.Range(0, clip.frames).Any(frame =>
                AnimationSession.Visible(clip, frame).Contains(layerIndex) && Sample(layer, frame).opacity > 0);
            if (!appears)
            {
                issues.Add(new("warning", "never_visible", layer.name, null,
                    "图层没有在任何帧出场，或被逐帧图层顺序排除。请检查 order 和 fromFrame。"));
                continue;
            }
            visible = true;
            if (clip.looping && clip.frames > 2 && layer.keys.Length > 1 && LoopJump(layer, clip.frames - 1) is { } jump)
                issues.Add(new("warning", "loop_jump", layer.name, clip.frames - 1,
                    $"从第 {clip.frames - 1} 帧回到第 0 帧时{jump}。请核对首尾姿态，调整末段关键帧或关闭循环。"));
        }
        if (!visible && clip.layers.Length != 0)
            issues.Insert(0, new("warning", "no_visible_layers", null, null, "全部图层均隐藏或透明，请显示至少一个图层并设置非零透明度。"));
        int errors = issues.Count(issue => issue.Severity == "error");
        return new ReviewReport(clip.animation, clip.frames, clip.looping, errors == 0, errors,
            issues.Count - errors, issues.Count > maxIssues,
            issues.OrderByDescending(i => i.Severity == "error").Take(maxIssues).ToArray());
    });

    private static bool IsPng(string data)
    {
        const string prefix = "data:image/png;base64,";
        if (!data.StartsWith(prefix, StringComparison.Ordinal)) return false;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(data[prefix.Length..]));
            using var image = Image.FromStream(stream, false, true);
            return image.RawFormat.Guid == ImageFormat.Png.Guid;
        }
        catch (Exception error) when (error is FormatException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            return false;
        }
    }

    // A continuous loop normally advances by one frame at restart, not zero.
    private static string? LoopJump(Layer layer, int lastFrame)
    {
        var first = Sample(layer, 0);
        var last = Sample(layer, lastFrame);
        if (first.opacity == 0 && last.opacity == 0) return null;
        var second = Sample(layer, 1);
        var previous = Sample(layer, lastFrame - 1);
        var changes = new List<string>();
        void Check(string label, double tolerance, Func<Key, Key, double> distance)
        {
            double delta = distance(last, first);
            double step = Math.Max(distance(first, second), distance(previous, last));
            if (delta > Math.Max(tolerance, step * 2.5)) changes.Add($"{label}跳变 {delta:0.##}");
        }
        Check("位置", 1, (a, b) => double.Hypot(a.x - b.x, a.y - b.y));
        Check("角度", 3, (a, b) => Math.Abs(Math.IEEERemainder(a.angle - b.angle, 360)));
        Check("缩放百分比", 2, (a, b) => Math.Abs(a.scale - b.scale));
        Check("透明度百分比", 2, (a, b) => Math.Abs(a.opacity - b.opacity));
        return changes.Count == 0 ? null : string.Join("、", changes);
    }
}
