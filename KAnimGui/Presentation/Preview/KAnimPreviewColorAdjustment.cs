using System.Windows.Media;
using System.Windows.Media.Imaging;
using KanimLib;
using KAnimGui.Core.Kanim;

namespace KAnimGui.Presentation.Preview;

public enum PreviewBlendMode
{
    Normal,
    Multiply,
    Screen,
    Overlay,
    HardLight,
    SoftLight,
    Darken,
    Lighten,
    Difference,
    Add,
    Subtract
}

public enum PreviewColorAdjustmentTarget
{
    AllElements,
    SelectedElements
}

public enum PreviewColorAdjustmentScope
{
    Global,
    BuildFrame,
    AnimationFrame,
    AnimationSequence,
    /// <summary>
    /// Chooses the least surprising target from the current selection:
    /// Build resources, an animation sequence, or the whole preview.
    /// </summary>
    Smart
}

public readonly record struct PreviewColorAdjustment(
    bool Enabled,
    Color Color,
    double Opacity,
    PreviewBlendMode BlendMode,
    PreviewColorAdjustmentTarget Target = PreviewColorAdjustmentTarget.AllElements,
    PreviewColorAdjustmentScope Scope = PreviewColorAdjustmentScope.Global)
{
    public static PreviewColorAdjustment Disabled { get; } = new(
        false,
        Colors.White,
        1,
        PreviewBlendMode.Normal);

    public PreviewColorAdjustment Normalize() => this with
    {
        Opacity = double.IsFinite(Opacity) ? Math.Clamp(Opacity, 0, 1) : 1
    };

    public string CacheKey =>
        $"{Enabled}:{Color.A}:{Color.R}:{Color.G}:{Color.B}:{Opacity:F4}:{BlendMode}:{Target}:{Scope}";
}

public readonly record struct PreviewAnimationSequenceElementKey(KAnimBank Bank, int ElementIndex);

/// <summary>
/// A portable sequence override used by the copy/paste workflow. The element
/// identity lets another animation map the color even when its element order
/// differs slightly.
/// </summary>
public readonly record struct PreviewAnimationSequenceColorEntry(
    int ElementIndex,
    int SymbolHash,
    int FrameNumber,
    int FolderHash,
    PreviewColorAdjustment Adjustment);

/// <summary>
/// Keeps Build-resource and animation-instance color adjustments separate.
/// </summary>
public sealed class PreviewColorAdjustmentStore
{
    private readonly Dictionary<KFrame, PreviewColorAdjustment> buildAdjustments = new();
    private readonly Dictionary<KAnimElement, PreviewColorAdjustment> animationFrameAdjustments = new();
    private readonly Dictionary<PreviewAnimationSequenceElementKey, PreviewColorAdjustment> animationSequenceAdjustments = new();

    public IReadOnlyDictionary<KFrame, PreviewColorAdjustment> BuildAdjustments => buildAdjustments;

    public IReadOnlyList<PreviewAnimationSequenceColorEntry> GetAnimationSequenceAdjustments(KAnimBank bank)
    {
        ArgumentNullException.ThrowIfNull(bank);
        var result = new List<PreviewAnimationSequenceColorEntry>();
        foreach (var pair in animationSequenceAdjustments)
        {
            if (!ReferenceEquals(pair.Key.Bank, bank))
            {
                continue;
            }

            KAnimElement? element = bank.Frames
                .SelectMany(frame => frame.Elements.Select((item, index) => (item, index)))
                .Where(item => item.index == pair.Key.ElementIndex)
                .Select(item => item.item)
                .FirstOrDefault();
            if (element is null)
            {
                continue;
            }

            result.Add(new PreviewAnimationSequenceColorEntry(
                pair.Key.ElementIndex,
                element.SymbolHash,
                element.FrameNumber,
                element.FolderHash,
                pair.Value));
        }

        return result;
    }

    public void ReplaceAnimationSequenceAdjustments(
        KAnimBank bank,
        IEnumerable<(int ElementIndex, PreviewColorAdjustment Adjustment)> adjustments)
    {
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(adjustments);
        foreach (PreviewAnimationSequenceElementKey key in animationSequenceAdjustments.Keys
                     .Where(key => ReferenceEquals(key.Bank, bank))
                     .ToArray())
        {
            animationSequenceAdjustments.Remove(key);
        }

        foreach (var (elementIndex, adjustment) in adjustments)
        {
            PreviewColorAdjustment normalized = adjustment with
            {
                Scope = PreviewColorAdjustmentScope.AnimationSequence,
                Target = PreviewColorAdjustmentTarget.SelectedElements
            };
            if (IsActive(normalized))
            {
                animationSequenceAdjustments[
                    new PreviewAnimationSequenceElementKey(bank, elementIndex)] = normalized;
            }
        }
    }

    public void Clear()
    {
        buildAdjustments.Clear();
        animationFrameAdjustments.Clear();
        animationSequenceAdjustments.Clear();
    }

    public bool TryGetBuildAdjustment(KFrame frame, out PreviewColorAdjustment adjustment) =>
        buildAdjustments.TryGetValue(frame, out adjustment);

    public bool TryGetAnimationAdjustment(
        KAnimBank bank,
        int elementIndex,
        KAnimElement element,
        out PreviewColorAdjustment adjustment)
    {
        if (animationFrameAdjustments.TryGetValue(element, out adjustment))
        {
            return true;
        }

        return animationSequenceAdjustments.TryGetValue(
            new PreviewAnimationSequenceElementKey(bank, elementIndex),
            out adjustment);
    }

    /// <summary>
    /// Returns only an explicit animation override. Build inheritance is not
    /// included so the UI can distinguish inherited colors from overrides.
    /// </summary>
    public bool TryGetAnimationOverride(
        KAnimBank bank,
        int elementIndex,
        KAnimElement element,
        out PreviewColorAdjustment adjustment)
    {
        if (animationFrameAdjustments.TryGetValue(element, out adjustment))
        {
            return true;
        }

        return animationSequenceAdjustments.TryGetValue(
            new PreviewAnimationSequenceElementKey(bank, elementIndex),
            out adjustment);
    }

    public void Apply(
        PreviewColorAdjustment adjustment,
        KFrame? buildFrame,
        KAnimBank? bank,
        IEnumerable<(int Index, KAnimElement Element)> selectedElements)
    {
        ArgumentNullException.ThrowIfNull(selectedElements);
        adjustment = adjustment.Normalize();
        bool active = IsActive(adjustment);

        switch (adjustment.Scope)
        {
            case PreviewColorAdjustmentScope.BuildFrame when buildFrame is not null:
                SetValue(buildAdjustments, buildFrame, adjustment, active);
                break;
            case PreviewColorAdjustmentScope.AnimationFrame:
                foreach (var (index, element) in selectedElements)
                {
                    SetValue(animationFrameAdjustments, element, adjustment, active);
                }

                break;
            case PreviewColorAdjustmentScope.AnimationSequence when bank is not null:
                foreach (var (index, element) in selectedElements)
                {
                    // Choosing sequence scope replaces a prior current-frame override
                    // for the same element slot so the sequence value is visible now.
                    animationFrameAdjustments.Remove(element);
                    SetValue(
                        animationSequenceAdjustments,
                        new PreviewAnimationSequenceElementKey(bank, index),
                        adjustment,
                        active);
                }

                break;
        }
    }

    public IReadOnlyDictionary<KAnimElement, PreviewColorAdjustment> GetAnimationAdjustments(
        KAnimBank bank,
        int frameIndex,
        KBuild? build)
    {
        var result = new Dictionary<KAnimElement, PreviewColorAdjustment>();
        if (frameIndex < 0 || frameIndex >= bank.Frames.Count)
        {
            return result;
        }

        foreach (var (element, index) in bank.Frames[frameIndex].Elements.Select((element, index) => (element, index)))
        {
            if (animationFrameAdjustments.TryGetValue(element, out var frameAdjustment))
            {
                result[element] = frameAdjustment;
            }
            else if (animationSequenceAdjustments.TryGetValue(
                         new PreviewAnimationSequenceElementKey(bank, index),
                         out var sequenceAdjustment))
            {
                result[element] = sequenceAdjustment;
            }
            else if (build is not null &&
                     KAnimBuildResolver.ResolveFrame(build, element) is { } buildFrame &&
                     buildAdjustments.TryGetValue(buildFrame, out var buildAdjustment))
            {
                result[element] = buildAdjustment;
            }
        }

        return result;
    }

    public IReadOnlyDictionary<KAnimElement, PreviewColorAdjustment> GetAllAnimationAdjustments(
        KAnim? animation,
        KBuild? build)
    {
        var result = new Dictionary<KAnimElement, PreviewColorAdjustment>();
        if (animation is null)
        {
            return result;
        }

        foreach (var bank in animation.Banks)
        {
            foreach (var frameIndex in Enumerable.Range(0, bank.Frames.Count))
            {
                foreach (var pair in GetAnimationAdjustments(bank, frameIndex, build))
                {
                    result[pair.Key] = pair.Value;
                }
            }
        }

        return result;
    }

    private static bool IsActive(PreviewColorAdjustment adjustment) =>
        adjustment.Enabled && adjustment.Opacity > 0 && adjustment.Color.A > 0;

    private static void SetValue<TKey>(
        IDictionary<TKey, PreviewColorAdjustment> target,
        TKey key,
        PreviewColorAdjustment adjustment,
        bool active)
        where TKey : notnull
    {
        if (active)
        {
            target[key] = adjustment;
        }
        else
        {
            target.Remove(key);
        }
    }
}

public static class KAnimPreviewColorAdjustmentService
{
    public static BitmapSource Apply(BitmapSource source, PreviewColorAdjustment adjustment)
    {
        ArgumentNullException.ThrowIfNull(source);
        adjustment = adjustment.Normalize();
        if (!adjustment.Enabled || adjustment.Opacity <= 0)
        {
            return source;
        }

        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        converted.Freeze();
        int stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);

        double opacity = adjustment.Opacity * adjustment.Color.A / 255.0;
        double tintR = adjustment.Color.R / 255.0;
        double tintG = adjustment.Color.G / 255.0;
        double tintB = adjustment.Color.B / 255.0;
        for (int index = 0; index < pixels.Length; index += 4)
        {
            double blue = pixels[index] / 255.0;
            double green = pixels[index + 1] / 255.0;
            double red = pixels[index + 2] / 255.0;

            pixels[index] = ToByte(Blend(blue, tintB, adjustment.BlendMode, opacity));
            pixels[index + 1] = ToByte(Blend(green, tintG, adjustment.BlendMode, opacity));
            pixels[index + 2] = ToByte(Blend(red, tintR, adjustment.BlendMode, opacity));
        }

        var result = BitmapSource.Create(
            converted.PixelWidth,
            converted.PixelHeight,
            converted.DpiX,
            converted.DpiY,
            PixelFormats.Bgra32,
            null,
            pixels,
            stride);
        result.Freeze();
        return result;
    }

    private static double Blend(
        double source,
        double tint,
        PreviewBlendMode mode,
        double opacity)
    {
        double blended = mode switch
        {
            PreviewBlendMode.Multiply => source * tint,
            PreviewBlendMode.Screen => 1 - ((1 - source) * (1 - tint)),
            PreviewBlendMode.Overlay => source < 0.5
                ? 2 * source * tint
                : 1 - (2 * (1 - source) * (1 - tint)),
            PreviewBlendMode.HardLight => tint < 0.5
                ? 2 * source * tint
                : 1 - (2 * (1 - source) * (1 - tint)),
            PreviewBlendMode.SoftLight => SoftLight(source, tint),
            PreviewBlendMode.Darken => Math.Min(source, tint),
            PreviewBlendMode.Lighten => Math.Max(source, tint),
            PreviewBlendMode.Difference => Math.Abs(source - tint),
            PreviewBlendMode.Add => Math.Min(1, source + tint),
            PreviewBlendMode.Subtract => Math.Max(0, source - tint),
            _ => tint
        };
        return source + ((blended - source) * opacity);
    }

    private static double SoftLight(double source, double tint)
    {
        if (tint <= 0.5)
        {
            return source - ((1 - (2 * tint)) * source * (1 - source));
        }

        double d = source <= 0.25
            ? ((16 * source - 12) * source + 4) * source
            : Math.Sqrt(source);
        return source + ((2 * tint - 1) * (d - source));
    }

    private static byte ToByte(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
}
