using System.Windows;
using System.Windows.Media.Imaging;
using KanimLib;
using KAnimGui.Presentation.Preview;

namespace KAnimGui.Tests;

public sealed class KAnimPreviewHitTestingTests
{
    [Fact]
    public void TextureHitTest_ReturnsFrameInsideAtlasRegion()
    {
        (KAnimPreviewRenderService service, KFrame frame, _, _) = CreateRenderService();

        Assert.Same(frame, service.HitTestTextureFrame(new Point(0.5, 0.5)));
        Assert.Null(service.HitTestTextureFrame(new Point(1.5, 0.5)));
    }

    [Fact]
    public void AnimationHitTest_ReturnsTopmostOverlappingElement()
    {
        (KAnimPreviewRenderService service, _, KAnimBank bank, _) = CreateRenderService();

        int elementIndex = service.HitTestAnimationElement(bank, 0, new Point(384, 384));

        Assert.Equal(0, elementIndex);
        Assert.Equal(-1, service.HitTestAnimationElement(bank, 0, new Point(767, 767)));
    }

    [Fact]
    public void AnimationMarqueeHitTest_ReturnsAllIntersectingElements()
    {
        (KAnimPreviewRenderService service, _, KAnimBank bank, _) = CreateRenderService();

        IReadOnlyList<int> indices = service.GetAnimationElementsInRect(
            bank,
            0,
            new Rect(380, 380, 10, 10));

        Assert.Equal(new[] { 0, 1 }, indices);
    }

    [Fact]
    public void ExportService_ResolvesAnimationElementToBuildFrame()
    {
        (_, KFrame frame, KAnimBank bank, KAnimPackage package) = CreateRenderService();
        var exportService = new KAnimPreviewExportService(new KAnimPreviewImageService());

        bool resolved = exportService.TryResolveRegion(
            package,
            bank.Frames[0].Elements[0],
            out KAnimPreviewRegion? region,
            out string error);

        Assert.True(resolved, error);
        Assert.NotNull(region);
        Assert.Equal(frame.GetTextureRectangle(1, 1), region!.Rectangle);
    }

    private static (KAnimPreviewRenderService Service, KFrame Frame, KAnimBank Bank, KAnimPackage Package) CreateRenderService()
    {
        var texture = CreateTexture();
        var build = new KBuild { SymbolCount = 1, FrameCount = 1 };
        var symbol = new KSymbol(build)
        {
            Hash = "body".KHash(),
            Path = "body".KHash(),
            FrameCount = 1
        };
        var buildFrame = new KFrame(symbol)
        {
            Index = 0,
            Duration = 1,
            PivotWidth = 10,
            PivotHeight = 10,
            UV_X1 = 0,
            UV_Y1 = 0,
            UV_X2 = 1,
            UV_Y2 = 1
        };
        symbol.Frames.Add(buildFrame);
        build.Symbols.Add(symbol);
        build.SymbolNames[symbol.Hash] = "body";

        var animation = new KAnim { BankCount = 1, FrameCount = 1, ElementCount = 2 };
        var bank = new KAnimBank(animation) { Name = "idle", FrameCount = 1 };
        var animationFrame = new KAnimFrame(bank) { ElementCount = 2 };
        animationFrame.Elements.Add(new KAnimElement(animationFrame)
        {
            SymbolHash = symbol.Hash,
            FrameNumber = 0
        });
        animationFrame.Elements.Add(new KAnimElement(animationFrame)
        {
            SymbolHash = symbol.Hash,
            FrameNumber = 0
        });
        bank.Frames.Add(animationFrame);
        animation.Banks.Add(bank);

        var service = new KAnimPreviewRenderService();
        var package = new KAnimPackage
        {
            Texture = texture,
            Build = build,
            Anim = animation
        };
        service.SetData(package);
        return (service, buildFrame, bank, package);
    }

    private static BitmapImage CreateTexture()
    {
        byte[] png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        using var stream = new MemoryStream(png);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
