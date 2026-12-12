using System.Xml.Linq;
using KAnimGui.Core;
using KAnimGui.Core.Kanim;

namespace KAnimGui.Tests;

public sealed class ScmlSpriteIndexTests
{
    [Fact]
    public void NumericResourceNameBeatsAtlasFallback()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string Touch(string name)
            {
                var path = Path.Combine(dir.FullName, name);
                File.WriteAllBytes(path, []);
                return path;
            }
            var png = Touch("hero_01.png");
            var anim = Touch("hero_01_anim.bytes");
            var build = Touch("hero_01_build.bytes");
            Touch("hero_anim.bytes");
            Touch("hero_build.bytes");
            Assert.True(KanimFileMatcher.ValidateFileSet(png, anim, build, false).IsValid);
            Assert.Equal("hero_01", Assert.Single(KanimFileMatcher.FindFileSets(dir.FullName, false)).Name);
            Touch("hero_0.png");
            Assert.Equal(2, KanimFileMatcher.FindFileSets(dir.FullName, false).Count());
            Assert.Equal(png, ScmlSpriteIndex.ResolvePath(dir.FullName, "./hero_01.png"));
            Assert.Null(ScmlSpriteIndex.ResolvePath(dir.FullName, "../hero_01.png"));
            Assert.Null(ScmlSpriteIndex.ResolvePath(dir.FullName, png));
            Assert.Null(ScmlSpriteIndex.ResolvePath(dir.FullName, "missing.png"));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void SpriteIndexResolvesByFolderAndTimelineWithoutReusingSlots()
    {
        var root = XElement.Parse("""
            <spriter_data>
             <folder id="0"><file id="1" name="a.png"/><file id="2" name="a_0.png"/></folder>
             <folder id="1"><file id="1" name="b_7.png"/><file id="1" name="c_0.png"/></folder>
             <entity><animation><timeline name="b_0"><key><object folder="1" file="1"/></key></timeline></animation></entity>
            </spriter_data>
            """);
        var entity = root.Element("entity")!;
        Assert.Throws<InvalidDataException>(() => ScmlSpriteIndex.Resolve(root, entity, _ => false));
        var sprites = ScmlSpriteIndex.Resolve(root, entity, _ => true);
        Assert.Equal(new[] {1, 0, 7, 0}, sprites.Select(s => s.Frame));
        Assert.Equal(2, (int)entity.Descendants("object").Single().Attribute("file")!);
    }
}
