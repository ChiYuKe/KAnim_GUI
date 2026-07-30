using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Media.Imaging;
using KAnimGui.KAnimCore;
using KAnimGui.Presentation.Preview;
using KanimLib;

namespace KAnimGui.Tests;

public sealed class KAnimPreviewImageServiceTests
{
    [Fact]
    public void SavePackage_WritesTextureBuildAndAnimBackToOriginalFiles()
    {
        using var temp = new TempFolder();
        string texturePath = Path.Combine(temp.Path, "hero.png");
        string buildPath = Path.Combine(temp.Path, "hero_build.bytes");
        string animPath = Path.Combine(temp.Path, "hero_anim.bytes");
        CreateTexture(texturePath);

        var build = new KBuild
        {
            Name = "hero",
            Version = KBuild.CURRENT_BUILD_VERSION,
            SymbolCount = 1,
            FrameCount = 1
        };
        var symbol = new KSymbol(build)
        {
            Hash = "body".KHash(),
            Path = "body".KHash(),
            FrameCount = 1
        };
        symbol.Frames.Add(new KFrame(symbol)
        {
            Index = 0,
            Duration = 1,
            PivotWidth = 2,
            PivotHeight = 2,
            UV_X2 = 1,
            UV_Y2 = 1
        });
        build.Symbols.Add(symbol);
        build.SymbolNames[symbol.Hash] = "body";

        var anim = new KAnim
        {
            Version = 5,
            ElementCount = 1,
            FrameCount = 1,
            BankCount = 1,
            MaxVisSymbols = 1
        };
        var bank = new KAnimBank(anim)
        {
            Name = "idle",
            Hash = "idle".KHash(),
            Rate = 30,
            FrameCount = 1
        };
        var frame = new KAnimFrame(bank) { ElementCount = 1 };
        frame.Elements.Add(new KAnimElement(frame)
        {
            SymbolHash = symbol.Hash,
            FrameNumber = 0,
            Alpha = 1,
            M00 = 1,
            M11 = 1
        });
        bank.Frames.Add(frame);
        anim.Banks.Add(bank);
        anim.SymbolNames[bank.Hash] = "idle";

        Assert.True(KAnimBinaryFileCodec.WriteBuild(buildPath, build));
        Assert.True(KAnimBinaryFileCodec.WriteAnim(animPath, anim));

        BitmapImage texture = LoadTexture(texturePath);
        new KAnimPreviewImageService().SavePackage(
            texture,
            build,
            anim,
            texturePath,
            buildPath,
            animPath);

        Assert.True(new FileInfo(texturePath).Length > 0);
        Assert.Single(KAnimBinaryFileCodec.ReadBuild(buildPath).Symbols);
        Assert.Single(KAnimBinaryFileCodec.ReadAnim(animPath).Banks);
    }

    private static void CreateTexture(string path)
    {
        using var bitmap = new Bitmap(2, 2);
        bitmap.SetPixel(0, 0, Color.Red);
        bitmap.Save(path, ImageFormat.Png);
    }

    private static BitmapImage LoadTexture(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path, UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private sealed class TempFolder : IDisposable
    {
        public TempFolder()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"KAnimGuiTests_{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, true);
            }
        }
    }
}
