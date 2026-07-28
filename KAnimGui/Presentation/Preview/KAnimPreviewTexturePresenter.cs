using Rectangle = System.Drawing.Rectangle;
using PointF = System.Drawing.PointF;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KanimLib;

namespace KAnimGui.Presentation.Preview;

/// <summary>
/// Composes a texture bitmap with frame/pivot overlays for the preview viewport.
/// </summary>
public sealed class KAnimPreviewTexturePresenter
{
    private static Typeface Typeface
    {
        get
        {
            var family = System.Windows.Application.Current?.TryFindResource("AppFontFamily") as FontFamily ??
                new FontFamily("HarmonyOS Sans SC, Microsoft YaHei UI, Segoe UI");
            return new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        }
    }

    public void Show(
        AnimationViewport viewport,
        BitmapImage? image,
        KBuild? build,
        Rectangle[]? frames = null,
        PointF[]? pivots = null,
        PreviewColorAdjustment colorAdjustment = default,
        IReadOnlyDictionary<KFrame, PreviewColorAdjustment>? buildColorAdjustments = null)
    {
        ArgumentNullException.ThrowIfNull(viewport);
        if (image is null)
        {
            viewport.ImageSource = null;
            return;
        }

        viewport.SetAnimationOrigin(new System.Windows.Point(384, 384));

        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            bool useGlobalAdjustment = colorAdjustment.Scope == PreviewColorAdjustmentScope.Global &&
                colorAdjustment.Target == PreviewColorAdjustmentTarget.AllElements &&
                colorAdjustment.Enabled &&
                colorAdjustment.Opacity > 0 &&
                colorAdjustment.Color.A > 0;
            dc.DrawImage(
                useGlobalAdjustment
                    ? KAnimPreviewColorAdjustmentService.Apply(image, colorAdjustment)
                    : image,
                new Rect(0, 0, image.PixelWidth, image.PixelHeight));

            if (!useGlobalAdjustment && buildColorAdjustments is not null)
            {
                foreach (var pair in buildColorAdjustments)
                {
                    Rectangle region = pair.Key.GetTextureRectangle(image.PixelWidth, image.PixelHeight);
                    if (region.Width <= 0 || region.Height <= 0 ||
                        region.X < 0 || region.Y < 0 ||
                        region.Right > image.PixelWidth || region.Bottom > image.PixelHeight)
                    {
                        continue;
                    }

                    BitmapSource cropped = new CroppedBitmap(
                        image,
                        new Int32Rect(region.X, region.Y, region.Width, region.Height));
                    BitmapSource adjusted = KAnimPreviewColorAdjustmentService.Apply(cropped, pair.Value);
                    dc.DrawImage(adjusted, new Rect(region.X, region.Y, region.Width, region.Height));
                }
            }

            if (frames is not null)
            {
                var selectionPen = new System.Windows.Media.Pen(System.Windows.Media.Brushes.Red, 4);
                selectionPen.LineJoin = PenLineJoin.Round;
                foreach (var frame in frames)
                {
                    if (frame != Rectangle.Empty)
                    {
                        var bounds = new Rect(frame.Left, frame.Top, frame.Width, frame.Height);
                        dc.DrawRoundedRectangle(null, selectionPen, bounds, 3, 3);
                    }
                }
            }

            if (pivots is not null)
            {
                var pivotBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(107, 224, 102));
                var pivotPen = new System.Windows.Media.Pen(
                    new SolidColorBrush(System.Windows.Media.Color.FromArgb(220, 25, 35, 30)),
                    1.5);
                pivotBrush.Freeze();
                pivotPen.Brush.Freeze();
                foreach (var pivot in pivots)
                {
                    if (pivot != PointF.Empty)
                    {
                        dc.DrawEllipse(
                            pivotBrush,
                            pivotPen,
                            new System.Windows.Point(pivot.X, pivot.Y),
                            3.5,
                            3.5);
                    }
                }
            }

            if (build?.NeedsRepack == true)
            {
                var text = new FormattedText(
                    "Requires Rebuild",
                    CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    Typeface,
                    14,
                    System.Windows.Media.Brushes.Orange,
                    1.0);
                dc.DrawText(text, new System.Windows.Point(5, 5));
            }
        }

        var bitmap = new RenderTargetBitmap(
            image.PixelWidth,
            image.PixelHeight,
            image.DpiX,
            image.DpiY,
            PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        viewport.ImageSource = bitmap;
    }
}
