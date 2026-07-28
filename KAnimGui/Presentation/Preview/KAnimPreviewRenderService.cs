using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.CompilerServices;
using KAnimGui.Core.Collections;
using KAnimGui.Core.Kanim;
using KAnimGui.Core.Preview;
using KanimLib;
using Brushes = System.Windows.Media.Brushes;
using Rectangle = System.Drawing.Rectangle;

namespace KAnimGui.Presentation.Preview;

public readonly record struct PreviewRenderOptions(
    bool ShowOrigin,
    bool ShowBounds,
    bool HighlightElement,
    int SelectedElementIndex,
    PreviewColorAdjustment ColorAdjustment = default,
    IReadOnlySet<int>? SelectedElementIndices = null,
    IReadOnlyDictionary<KAnimElement, PreviewColorAdjustment>? ElementColorAdjustments = null)
{
    public bool HasSelectedElements => SelectedElementIndices is { Count: > 0 };
    public bool HasElementColorAdjustments => ElementColorAdjustments is { Count: > 0 };

    public bool HasInspectionOverlay => ShowOrigin || ShowBounds ||
        (HighlightElement && (HasSelectedElements || SelectedElementIndex >= 0)) ||
        (ColorAdjustment.Enabled &&
            ColorAdjustment.Opacity > 0 &&
            ColorAdjustment.Color.A > 0 &&
            (ColorAdjustment.Target == PreviewColorAdjustmentTarget.AllElements ||
                HasSelectedElements ||
                SelectedElementIndex >= 0)) ||
        HasElementColorAdjustments;

    public bool IsElementSelected(int index) => HasSelectedElements
        ? SelectedElementIndices!.Contains(index)
        : index == SelectedElementIndex;

    public bool ShouldAdjustElement(int index) =>
        ColorAdjustment.Enabled &&
        (ColorAdjustment.Target == PreviewColorAdjustmentTarget.AllElements || IsElementSelected(index));

    public PreviewColorAdjustment GetElementColorAdjustment(KAnimElement element, int index)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (ColorAdjustment.Target == PreviewColorAdjustmentTarget.AllElements &&
            ColorAdjustment.Enabled &&
            ColorAdjustment.Opacity > 0 &&
            ColorAdjustment.Color.A > 0)
        {
            return ColorAdjustment.Normalize();
        }

        return ElementColorAdjustments is not null &&
            ElementColorAdjustments.TryGetValue(element, out PreviewColorAdjustment adjustment)
            ? adjustment.Normalize()
            : ShouldAdjustElement(index)
                ? ColorAdjustment.Normalize()
                : PreviewColorAdjustment.Disabled;
    }

    public string CacheKey =>
        $"{ShowOrigin}:{ShowBounds}:{HighlightElement}:{SelectedElementIndex}:{ColorAdjustment.CacheKey}:" +
        (HasSelectedElements ? string.Join(',', SelectedElementIndices!.OrderBy(index => index)) : "all") + ":" +
        (HasElementColorAdjustments
            ? string.Join(',', ElementColorAdjustments!
                .OrderBy(pair => RuntimeHelpers.GetHashCode(pair.Key))
                .Select(pair => $"{RuntimeHelpers.GetHashCode(pair.Key)}={pair.Value.CacheKey}"))
            : "none");
}

public readonly record struct PreviewCanvasTransform(double OriginX, double OriginY);

/// <summary>
/// WPF renderer and bounded image caches for animation frames.
/// </summary>
public sealed class KAnimPreviewRenderService
{
    private const int AnimationCanvasSize = 768;
    private const int MaxCachedAnimationFrames = 8;
    private const int MaxCachedElementImages = 256;
    private readonly BoundedLruCache<(KAnimBank Bank, int FrameIndex), BitmapSource> animationFrameCache = new(MaxCachedAnimationFrames);
    private readonly BoundedLruCache<(KAnimBank Bank, int FrameIndex, string OptionsKey), BitmapSource> adjustedAnimationFrameCache = new(MaxCachedAnimationFrames);
    private readonly BoundedLruCache<KAnimBank, Rect> animationBoundsCache = new(MaxCachedAnimationFrames);
    private readonly BoundedLruCache<string, BitmapSource> elementImageCache = new(MaxCachedElementImages);
    private KAnimPackage? data;

    public void SetData(KAnimPackage? package)
    {
        data = package;
        ClearCaches();
    }

    public BitmapSource RenderAnimationFrame(
        KAnimBank bank,
        int frameIndex,
        PreviewRenderOptions options)
    {
        if (frameIndex < 0 || frameIndex >= bank.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(frameIndex));
        }

        var cacheKey = (bank, frameIndex);
        if (!options.HasInspectionOverlay && animationFrameCache.TryGet(cacheKey, out var cached))
        {
            return cached;
        }

        var adjustedCacheKey = (bank, frameIndex, options.CacheKey);
        if (options.HasInspectionOverlay && adjustedAnimationFrameCache.TryGet(adjustedCacheKey, out var adjustedCached))
        {
            return adjustedCached;
        }

        BitmapSource rendered = RenderAnimationFrame(bank.Frames[frameIndex], options);
        if (!options.HasInspectionOverlay)
        {
            animationFrameCache.Set(cacheKey, rendered);
        }
        else
        {
            adjustedAnimationFrameCache.Set(adjustedCacheKey, rendered);
        }

        return rendered;
    }

    /// <summary>
    /// Renders one animation element with its transform, opacity, and color
    /// adjustment applied. The result is tightly cropped to the transformed
    /// element and has a transparent background.
    /// </summary>
    public BitmapSource RenderAnimationElement(
        KAnimElement element,
        PreviewColorAdjustment colorAdjustment = default)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (data?.Texture is null || data.Build is null)
        {
            throw new InvalidOperationException("当前没有可用的动画或贴图。");
        }

        KFrame? buildFrame = KAnimBuildResolver.ResolveFrame(data.Build, element);
        if (buildFrame is null)
        {
            throw new InvalidOperationException("未找到动画元素引用的 Build 帧。");
        }

        Rectangle sourceRect = buildFrame.GetTextureRectangle(
            data.Texture.PixelWidth,
            data.Texture.PixelHeight);
        if (sourceRect.Width <= 0 || sourceRect.Height <= 0)
        {
            throw new InvalidOperationException("动画元素没有可导出的贴图区域。");
        }

        Rect localRect = GetBuildFrameLocalRect(buildFrame);
        Matrix matrix = CreateExplorerElementMatrix(element, buildFrame);
        if (!matrix.HasInverse)
        {
            throw new InvalidOperationException("动画元素的变换矩阵不可逆。");
        }

        var affine = new PreviewAffineTransform(
            matrix.M11,
            matrix.M12,
            matrix.M21,
            matrix.M22,
            matrix.OffsetX,
            matrix.OffsetY);
        PreviewRect transformedBounds = PreviewGeometry.TransformBounds(
            new PreviewRect(localRect.Left, localRect.Top, localRect.Width, localRect.Height),
            affine);

        double sourceScaleX = sourceRect.Width / Math.Abs(localRect.Width);
        double sourceScaleY = sourceRect.Height / Math.Abs(localRect.Height);
        double pixelScale = Math.Min(sourceScaleX, sourceScaleY);
        if (double.IsNaN(pixelScale) || double.IsInfinity(pixelScale) || pixelScale <= 0)
        {
            pixelScale = 1;
        }

        const int padding = 2;
        int width = Math.Max(1, (int)Math.Ceiling(transformedBounds.Width * pixelScale) + padding * 2);
        int height = Math.Max(1, (int)Math.Ceiling(transformedBounds.Height * pixelScale) + padding * 2);
        if (width > 8192 || height > 8192)
        {
            double limitScale = Math.Min(
                8192.0 / Math.Max(1, width),
                8192.0 / Math.Max(1, height));
            pixelScale *= limitScale;
            width = Math.Max(1, (int)Math.Ceiling(transformedBounds.Width * pixelScale) + padding * 2);
            height = Math.Max(1, (int)Math.Ceiling(transformedBounds.Height * pixelScale) + padding * 2);
        }

        BitmapSource image = GetCachedElementImage(buildFrame, sourceRect, colorAdjustment.Normalize());
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(
                padding - transformedBounds.Left * pixelScale,
                padding - transformedBounds.Top * pixelScale));
            dc.PushTransform(new ScaleTransform(pixelScale, pixelScale));
            dc.PushTransform(new MatrixTransform(matrix));
            dc.PushOpacity(Math.Clamp(element.Alpha, 0, 1));
            dc.DrawImage(image, localRect);
            dc.Pop();
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }

        var rendered = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(visual);
        rendered.Freeze();
        return rendered;
    }

    public void ClearCaches()
    {
        animationFrameCache.Clear();
        adjustedAnimationFrameCache.Clear();
        animationBoundsCache.Clear();
        elementImageCache.Clear();
    }

    public PreviewCanvasTransform GetCanvasTransform(KAnimBank bank)
    {
        ArgumentNullException.ThrowIfNull(bank);
        const double center = AnimationCanvasSize / 2.0;
        Rect contentBounds = GetAnimationContentBounds(bank);
        double scale = PreviewGeometry.CalculateAnimationScale(
            new PreviewRect(contentBounds.Left, contentBounds.Top, contentBounds.Width, contentBounds.Height),
            AnimationCanvasSize);
        return new PreviewCanvasTransform(
            center - (contentBounds.Left + contentBounds.Width / 2.0) * scale,
            center - (contentBounds.Top + contentBounds.Height / 2.0) * scale);
    }

    /// <summary>
    /// Returns the transformed axis-aligned bounds of an animation element in
    /// the rendered 768x768 canvas coordinate system.
    /// </summary>
    public Rect? GetAnimationElementBounds(KAnimBank bank, int frameIndex, int elementIndex)
    {
        ArgumentNullException.ThrowIfNull(bank);
        if (data?.Build is null ||
            frameIndex < 0 ||
            frameIndex >= bank.Frames.Count ||
            elementIndex < 0 ||
            elementIndex >= bank.Frames[frameIndex].Elements.Count)
        {
            return null;
        }

        Rect worldBounds = CalculateElementBounds(bank.Frames[frameIndex].Elements[elementIndex]);
        if (worldBounds == Rect.Empty)
        {
            return null;
        }

        Rect contentBounds = GetAnimationContentBounds(bank);
        double scale = PreviewGeometry.CalculateAnimationScale(
            new PreviewRect(contentBounds.Left, contentBounds.Top, contentBounds.Width, contentBounds.Height),
            AnimationCanvasSize);
        PreviewCanvasTransform canvasTransform = GetCanvasTransform(bank);
        return new Rect(
            canvasTransform.OriginX + worldBounds.Left * scale,
            canvasTransform.OriginY + worldBounds.Top * scale,
            worldBounds.Width * scale,
            worldBounds.Height * scale);
    }

    /// <summary>
    /// Finds all elements whose transformed bounds intersect a marquee in the
    /// rendered 768x768 canvas coordinate system.
    /// </summary>
    public IReadOnlyList<int> GetAnimationElementsInRect(
        KAnimBank bank,
        int frameIndex,
        Rect canvasRect)
    {
        ArgumentNullException.ThrowIfNull(bank);
        Rect normalized = new(
            Math.Min(canvasRect.Left, canvasRect.Right),
            Math.Min(canvasRect.Top, canvasRect.Bottom),
            Math.Abs(canvasRect.Width),
            Math.Abs(canvasRect.Height));
        var result = new List<int>();
        if (normalized.Width <= 0 || normalized.Height <= 0)
        {
            return result;
        }

        if (frameIndex < 0 || frameIndex >= bank.Frames.Count)
        {
            return result;
        }

        for (int elementIndex = 0; elementIndex < bank.Frames[frameIndex].Elements.Count; elementIndex++)
        {
            Rect? bounds = GetAnimationElementBounds(bank, frameIndex, elementIndex);
            if (bounds is { } elementBounds && elementBounds.IntersectsWith(normalized))
            {
                result.Add(elementIndex);
            }
        }

        return result;
    }

    /// <summary>
    /// Finds the build frame whose atlas region contains the supplied texture pixel.
    /// </summary>
    public KFrame? HitTestTextureFrame(Point texturePoint)
    {
        if (data?.Texture is null || data.Build is null)
        {
            return null;
        }

        int textureWidth = data.Texture.PixelWidth;
        int textureHeight = data.Texture.PixelHeight;
        foreach (KSymbol symbol in data.Build.Symbols)
        {
            foreach (KFrame frame in symbol.Frames)
            {
                Rectangle region = frame.GetTextureRectangle(textureWidth, textureHeight);
                if (texturePoint.X >= region.Left &&
                    texturePoint.X < region.Right &&
                    texturePoint.Y >= region.Top &&
                    texturePoint.Y < region.Bottom)
                {
                    return frame;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Finds the topmost visible animation element under a point on the rendered
    /// 768x768 animation canvas.
    /// </summary>
    public int HitTestAnimationElement(KAnimBank bank, int frameIndex, Point canvasPoint)
    {
        ArgumentNullException.ThrowIfNull(bank);
        if (data?.Texture is null ||
            data.Build is null ||
            frameIndex < 0 ||
            frameIndex >= bank.Frames.Count)
        {
            return -1;
        }

        KAnimFrame animationFrame = bank.Frames[frameIndex];
        PreviewCanvasTransform canvasTransform = GetCanvasTransform(bank);
        Rect contentBounds = GetAnimationContentBounds(bank);
        double scale = PreviewGeometry.CalculateAnimationScale(
            new PreviewRect(contentBounds.Left, contentBounds.Top, contentBounds.Width, contentBounds.Height),
            AnimationCanvasSize);
        var animationPoint = new Point(
            (canvasPoint.X - canvasTransform.OriginX) / scale,
            (canvasPoint.Y - canvasTransform.OriginY) / scale);

        // The renderer draws from the last element down to index zero, so index
        // zero is the topmost item and must win when elements overlap.
        for (int elementIndex = 0; elementIndex < animationFrame.Elements.Count; elementIndex++)
        {
            KAnimElement element = animationFrame.Elements[elementIndex];
            if (element.Alpha <= 0)
            {
                continue;
            }

            KFrame? buildFrame = KAnimBuildResolver.ResolveFrame(data.Build, element);
            if (buildFrame is null)
            {
                continue;
            }

            Rectangle sourceRect = buildFrame.GetTextureRectangle(
                data.Texture.PixelWidth,
                data.Texture.PixelHeight);
            if (sourceRect.Width <= 0 || sourceRect.Height <= 0)
            {
                continue;
            }

            Matrix matrix = CreateExplorerElementMatrix(element, buildFrame);
            if (!matrix.HasInverse)
            {
                continue;
            }

            matrix.Invert();
            Point localPoint = matrix.Transform(animationPoint);
            if (GetBuildFrameLocalRect(buildFrame).Contains(localPoint))
            {
                return elementIndex;
            }
        }

        return -1;
    }

    private BitmapSource RenderAnimationFrame(KAnimFrame animFrame, PreviewRenderOptions options)
    {
        const int canvasSize = AnimationCanvasSize;
        // Spriter keeps one stable coordinate system for the whole animation.
        // Fitting each frame independently makes the artwork jump whenever its
        // bounds change, which is especially visible on working/building loops.
        PreviewCanvasTransform canvasTransform = GetCanvasTransform(animFrame.Parent);
        Rect contentBounds = GetAnimationContentBounds(animFrame.Parent);
        double scale = PreviewGeometry.CalculateAnimationScale(
            new PreviewRect(contentBounds.Left, contentBounds.Top, contentBounds.Width, contentBounds.Height),
            canvasSize);
        var offsetX = canvasTransform.OriginX;
        var offsetY = canvasTransform.OriginY;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, canvasSize, canvasSize));

            for (int i = animFrame.Elements.Count - 1; i >= 0; i--)
            {
                DrawAnimationElement(
                    dc,
                    animFrame.Elements[i],
                    offsetX,
                    offsetY,
                    scale,
                    options.GetElementColorAdjustment(animFrame.Elements[i], i));
            }

            if (options.HasInspectionOverlay)
            {
                DrawInspectionOverlay(dc, animFrame, options, offsetX, offsetY, scale);
            }
        }

        var rtb = new RenderTargetBitmap(canvasSize, canvasSize, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    private Rect GetAnimationContentBounds(KAnimBank bank)
    {
        if (animationBoundsCache.TryGet(bank, out var cached))
        {
            return cached;
        }

        Rect? bounds = null;
        foreach (var frame in bank.Frames)
        {
            if (frame.Elements.Count == 0)
            {
                continue;
            }

            Rect frameBounds = CalculateFrameContentBounds(frame);
            bounds = bounds.HasValue ? Rect.Union(bounds.Value, frameBounds) : frameBounds;
        }

        Rect result = bounds ?? new Rect(-50, -50, 100, 100);
        animationBoundsCache.Set(bank, result);
        return result;
    }

    private Rect CalculateFrameContentBounds(KAnimFrame animFrame)
    {
        Rect? bounds = null;
        foreach (var element in animFrame.Elements)
        {
            var elementBounds = CalculateElementBounds(element);
            if (elementBounds == Rect.Empty)
            {
                continue;
            }

            bounds = bounds.HasValue ? Rect.Union(bounds.Value, elementBounds) : elementBounds;
        }

        return bounds ?? new Rect(-50, -50, 100, 100);
    }

    private Rect CalculateElementBounds(KAnimElement element)
    {
        if (data?.Texture == null || data.Build == null)
        {
            return Rect.Empty;
        }

        var buildFrame = KAnimBuildResolver.ResolveFrame(data.Build, element);
        if (buildFrame == null)
        {
            return Rect.Empty;
        }

        var localRect = GetBuildFrameLocalRect(buildFrame);
        var matrix = CreateExplorerElementMatrix(element, buildFrame);
        var topLeft = matrix.Transform(localRect.TopLeft);
        var topRight = matrix.Transform(localRect.TopRight);
        var bottomLeft = matrix.Transform(localRect.BottomLeft);
        var bottomRight = matrix.Transform(localRect.BottomRight);
        var left = Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomLeft.X, bottomRight.X));
        var top = Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomLeft.Y, bottomRight.Y));
        var right = Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomLeft.X, bottomRight.X));
        var bottom = Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomLeft.Y, bottomRight.Y));
        return new Rect(new Point(left, top), new Point(right, bottom));
    }

    private void DrawAnimationElement(
        DrawingContext dc,
        KAnimElement element,
        double offsetX,
        double offsetY,
        double scale,
        PreviewColorAdjustment colorAdjustment)
    {
        if (data?.Texture == null || data.Build == null)
        {
            return;
        }

        var buildFrame = KAnimBuildResolver.ResolveFrame(data.Build, element);
        if (buildFrame == null)
        {
            return;
        }

        var sourceRect = buildFrame.GetTextureRectangle(data.Texture.PixelWidth, data.Texture.PixelHeight);
        if (sourceRect.Width <= 0 || sourceRect.Height <= 0)
        {
            return;
        }

        var cropped = GetCachedElementImage(buildFrame, sourceRect, colorAdjustment);
        var destination = GetBuildFrameLocalRect(buildFrame);
        dc.PushTransform(new TranslateTransform(offsetX, offsetY));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.PushTransform(new MatrixTransform(CreateExplorerElementMatrix(element, buildFrame)));
        dc.PushOpacity(Math.Clamp(element.Alpha, 0, 1));
        dc.DrawImage(cropped, destination);
        dc.Pop();
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private void DrawInspectionOverlay(
        DrawingContext dc,
        KAnimFrame animFrame,
        PreviewRenderOptions options,
        double offsetX,
        double offsetY,
        double scale)
    {
        dc.PushTransform(new TranslateTransform(offsetX, offsetY));
        dc.PushTransform(new ScaleTransform(scale, scale));

        if (options.ShowBounds)
        {
            var bounds = CalculateFrameContentBounds(animFrame);
            var boundsPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(72, 210, 255)), 2 / scale)
            {
                DashStyle = DashStyles.Dash
            };
            dc.DrawRectangle(null, boundsPen, bounds);
        }

        if (options.ShowOrigin)
        {
            var axisPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 238, 100)), 1.5 / scale);
            dc.DrawLine(axisPen, new Point(-28, 0), new Point(28, 0));
            dc.DrawLine(axisPen, new Point(0, -28), new Point(0, 28));
            dc.DrawEllipse(Brushes.Transparent, axisPen, new Point(0, 0), 5 / scale, 5 / scale);
        }

        if (options.HighlightElement && options.HasSelectedElements)
        {
            foreach (int index in options.SelectedElementIndices!)
            {
                if (index >= 0 && index < animFrame.Elements.Count)
                {
                    DrawElementHighlight(dc, animFrame.Elements[index], scale);
                }
            }
        }
        else if (options.HighlightElement &&
            options.SelectedElementIndex >= 0 &&
            options.SelectedElementIndex < animFrame.Elements.Count)
        {
            DrawElementHighlight(dc, animFrame.Elements[options.SelectedElementIndex], scale);
        }

        dc.Pop();
        dc.Pop();
    }

    private void DrawElementHighlight(DrawingContext dc, KAnimElement element, double scale)
    {
        if (data?.Build == null)
        {
            return;
        }

        var buildFrame = KAnimBuildResolver.ResolveFrame(data.Build, element);
        if (buildFrame == null)
        {
            return;
        }

        var localRect = GetBuildFrameLocalRect(buildFrame);
        var highlightPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 216, 0)), 3 / scale);
        var fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 255, 216, 0));
        dc.PushTransform(new MatrixTransform(CreateExplorerElementMatrix(element, buildFrame)));
        dc.DrawRectangle(fill, highlightPen, localRect);
        dc.Pop();
    }

    private static Rect GetBuildFrameLocalRect(KFrame buildFrame)
    {
        PreviewRect rect = PreviewGeometry.GetBuildFrameLocalRect(buildFrame.PivotWidth, buildFrame.PivotHeight);
        return new Rect(rect.Left, rect.Top, rect.Width, rect.Height);
    }

    private static Matrix CreateExplorerElementMatrix(KAnimElement element, KFrame buildFrame)
    {
        PreviewAffineTransform transform = PreviewGeometry.CreateExplorerElementTransform(
            buildFrame.PivotX,
            buildFrame.PivotY,
            element.M00,
            element.M10,
            element.M01,
            element.M11,
            element.M02,
            element.M12);
        return new Matrix(
            transform.M11,
            transform.M12,
            transform.M21,
            transform.M22,
            transform.OffsetX,
            transform.OffsetY);
    }

    private BitmapSource GetCachedElementImage(
        KFrame frame,
        Rectangle sourceRect,
        PreviewColorAdjustment colorAdjustment)
    {
        if (data?.Texture == null)
        {
            throw new InvalidOperationException("Texture is not loaded.");
        }

        var cacheKey = $"{frame.Parent.Hash}:{frame.Index}:{sourceRect.X}:{sourceRect.Y}:{sourceRect.Width}:{sourceRect.Height}:{colorAdjustment.CacheKey}";
        if (elementImageCache.TryGet(cacheKey, out var cached))
        {
            return cached;
        }

        var cropped = new CroppedBitmap(data.Texture, new Int32Rect(sourceRect.X, sourceRect.Y, sourceRect.Width, sourceRect.Height));
        cropped.Freeze();
        BitmapSource adjusted = KAnimPreviewColorAdjustmentService.Apply(cropped, colorAdjustment);
        elementImageCache.Set(cacheKey, adjusted);
        return adjusted;
    }
}
