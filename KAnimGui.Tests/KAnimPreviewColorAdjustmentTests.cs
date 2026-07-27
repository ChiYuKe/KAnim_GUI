using System.Windows.Media;
using System.Windows.Media.Imaging;
using KanimLib;
using KAnimGui.Core.Kanim;
using KAnimGui.Presentation.Preview;

namespace KAnimGui.Tests;

public sealed class KAnimPreviewColorAdjustmentTests
{
    [Fact]
    public void NormalBlend_RecolorsRgbAndPreservesAlpha()
    {
        BitmapSource source = CreatePixel(20, 40, 60, 137);

        BitmapSource result = KAnimPreviewColorAdjustmentService.Apply(
            source,
            new PreviewColorAdjustment(true, Color.FromRgb(220, 30, 80), 1, PreviewBlendMode.Normal));

        byte[] pixel = ReadPixel(result);
        Assert.Equal(80, pixel[0]);
        Assert.Equal(30, pixel[1]);
        Assert.Equal(220, pixel[2]);
        Assert.Equal(137, pixel[3]);
    }

    [Fact]
    public void BlendModes_ProduceExpectedChannelValues()
    {
        BitmapSource source = CreatePixel(128, 128, 128, 255);

        Assert.Equal(64, ReadPixel(Apply(source, PreviewBlendMode.Multiply))[2]);
        Assert.Equal(192, ReadPixel(Apply(source, PreviewBlendMode.Screen))[2]);
        Assert.Equal(128, ReadPixel(Apply(source, PreviewBlendMode.Overlay))[2]);
        Assert.Equal(255, ReadPixel(Apply(source, PreviewBlendMode.Add))[2]);
        Assert.Equal(0, ReadPixel(Apply(source, PreviewBlendMode.Subtract))[2]);
    }

    [Fact]
    public void DisabledOrZeroOpacity_ReturnsOriginalSource()
    {
        BitmapSource source = CreatePixel(10, 20, 30, 255);

        Assert.Same(source, KAnimPreviewColorAdjustmentService.Apply(
            source,
            PreviewColorAdjustment.Disabled));
        Assert.Same(source, KAnimPreviewColorAdjustmentService.Apply(
            source,
            new PreviewColorAdjustment(true, Colors.Red, 0, PreviewBlendMode.Normal)));
    }

    [Fact]
    public void RenderOptions_UsesSelectedElementsForTargetedAdjustmentAndHighlight()
    {
        var selected = new HashSet<int> { 1, 3 };
        var options = new PreviewRenderOptions(
            false,
            false,
            true,
            -1,
            new PreviewColorAdjustment(
                true,
                Colors.Red,
                1,
                PreviewBlendMode.Normal,
                PreviewColorAdjustmentTarget.SelectedElements),
            selected);

        Assert.True(options.HasInspectionOverlay);
        Assert.True(options.IsElementSelected(1));
        Assert.False(options.IsElementSelected(2));
        Assert.True(options.ShouldAdjustElement(3));
        Assert.False(options.ShouldAdjustElement(2));
    }

    [Fact]
    public void RenderOptions_PreservesAdjustmentPerElement()
    {
        var bank = new KAnimBank(new KAnim());
        var frame = new KAnimFrame(bank);
        var element = new KAnimElement(frame);
        var adjustment = new PreviewColorAdjustment(
            true,
            Colors.Orange,
            0.75,
            PreviewBlendMode.Multiply,
            PreviewColorAdjustmentTarget.SelectedElements);
        var options = new PreviewRenderOptions(
            false,
            false,
            false,
            -1,
            PreviewColorAdjustment.Disabled,
            null,
            new Dictionary<KAnimElement, PreviewColorAdjustment>
            {
                [element] = adjustment
            });

        Assert.Equal(adjustment, options.GetElementColorAdjustment(element, 0));
        Assert.Equal(PreviewColorAdjustment.Disabled, options.GetElementColorAdjustment(new KAnimElement(frame), 1));
    }

    [Fact]
    public void ColorAdjustmentStore_SeparatesBuildAndAnimationScopes()
    {
        var build = new KBuild();
        var symbol = new KSymbol(build);
        symbol.Hash = 100;
        build.Symbols.Add(symbol);
        var buildFrame = new KFrame(symbol) { Index = 0 };
        symbol.Frames.Add(buildFrame);

        var animation = new KAnim();
        var bank = new KAnimBank(animation);
        var frame0 = new KAnimFrame(bank);
        var frame1 = new KAnimFrame(bank);
        var element0 = new KAnimElement(frame0) { SymbolHash = symbol.Hash, FrameNumber = 0 };
        var element1 = new KAnimElement(frame1) { SymbolHash = symbol.Hash, FrameNumber = 0 };
        frame0.Elements.Add(element0);
        frame1.Elements.Add(element1);
        bank.Frames.Add(frame0);
        bank.Frames.Add(frame1);

        var store = new PreviewColorAdjustmentStore();
        var buildAdjustment = new PreviewColorAdjustment(
            true,
            Colors.Red,
            1,
            PreviewBlendMode.Normal,
            PreviewColorAdjustmentTarget.SelectedElements,
            PreviewColorAdjustmentScope.BuildFrame);
        store.Apply(buildAdjustment, buildFrame, bank, [(0, element0)]);

        Assert.Equal(buildAdjustment, store.GetAnimationAdjustments(bank, 0, build)[element0]);
        Assert.Equal(buildAdjustment, store.GetAnimationAdjustments(bank, 1, build)[element1]);

        var animationAdjustment = buildAdjustment with
        {
            Color = Colors.Blue,
            Scope = PreviewColorAdjustmentScope.AnimationSequence
        };
        store.Apply(animationAdjustment, null, bank, [(0, element0)]);

        Assert.Equal(animationAdjustment, store.GetAnimationAdjustments(bank, 0, build)[element0]);
        Assert.Equal(animationAdjustment, store.GetAnimationAdjustments(bank, 1, build)[element1]);
    }

    [Fact]
    public void SequenceClipboardEntriesCanBeAppliedToAnotherBank()
    {
        var animation = new KAnim();
        var source = new KAnimBank(animation) { Name = "source", FrameCount = 1 };
        var target = new KAnimBank(animation) { Name = "target", FrameCount = 1 };
        var sourceFrame = new KAnimFrame(source);
        var targetFrame = new KAnimFrame(target);
        var sourceElement = new KAnimElement(sourceFrame)
        {
            SymbolHash = 123,
            FrameNumber = 2,
            FolderHash = 123
        };
        var targetElement = new KAnimElement(targetFrame)
        {
            SymbolHash = 123,
            FrameNumber = 2,
            FolderHash = 123
        };
        sourceFrame.Elements.Add(sourceElement);
        targetFrame.Elements.Add(targetElement);
        source.Frames.Add(sourceFrame);
        target.Frames.Add(targetFrame);
        animation.Banks.Add(source);
        animation.Banks.Add(target);

        var adjustment = new PreviewColorAdjustment(
            true,
            Colors.DeepPink,
            0.8,
            PreviewBlendMode.Screen,
            PreviewColorAdjustmentTarget.SelectedElements,
            PreviewColorAdjustmentScope.AnimationSequence);
        var store = new PreviewColorAdjustmentStore();
        store.Apply(adjustment, null, source, [(0, sourceElement)]);

        var entries = store.GetAnimationSequenceAdjustments(source);
        Assert.Single(entries);
        Assert.Equal(sourceElement.SymbolHash, entries[0].SymbolHash);

        store.ReplaceAnimationSequenceAdjustments(target, [(0, entries[0].Adjustment)]);

        Assert.Equal(
            adjustment,
            store.GetAnimationAdjustments(target, 0, null)[targetElement]);
    }

    private static BitmapSource Apply(BitmapSource source, PreviewBlendMode mode) =>
        KAnimPreviewColorAdjustmentService.Apply(
            source,
            new PreviewColorAdjustment(true, Color.FromRgb(128, 128, 128), 1, mode));

    private static BitmapSource CreatePixel(byte red, byte green, byte blue, byte alpha)
    {
        byte[] pixels = { blue, green, red, alpha };
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static byte[] ReadPixel(BitmapSource bitmap)
    {
        byte[] pixels = new byte[4];
        bitmap.CopyPixels(pixels, 4, 0);
        return pixels;
    }
}
