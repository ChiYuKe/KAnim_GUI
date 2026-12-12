using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using KAnimGui.Core.Kanim;

namespace KAnimGui.KAnimCore;

public static partial class KAnimToScmlExporter
{
    public static string Export(string texturePath, string buildPath, string animPath, string outputDirectory)
        => Export(texturePath, buildPath, animPath, outputDirectory, false, false);

    public static string Export(string texturePath, string buildPath, string animPath, string outputDirectory,
        bool strictMode, bool strictOrder)
    {
        var build = KAnimBinaryFileCodec.ReadBuild(buildPath);
        var anim = KAnimBinaryFileCodec.ReadAnim(animPath);
        var baseName = Path.GetFileNameWithoutExtension(animPath);
        var directory = Path.GetDirectoryName(Path.GetFullPath(texturePath))!;
        var pages = new Dictionary<int, Bitmap>();
        try
        {
            var indices = build.Symbols.SelectMany(s => s.Frames).Select(f => f.ImageIndex).Distinct().ToArray();
            if (indices.Length <= 1) pages.Add(indices.FirstOrDefault(), new Bitmap(texturePath));
            else foreach (var index in indices)
            {
                var stem = TrimAnimSuffix(baseName);
                var name = $"{stem}_{index}.png";
                if (index == 0 && Path.GetFileNameWithoutExtension(texturePath).Equals(stem, StringComparison.OrdinalIgnoreCase))
                    name = Path.GetFileName(texturePath);
                var path = ScmlSpriteIndex.ResolvePath(directory, name)
                    ?? throw new InvalidDataException($"缺少图集第 {index} 页或路径不可用：{name}");
                pages.Add(index, new Bitmap(path));
            }
            var first = pages.Values.First();
            var package = new KAnimDataPackage(build, anim, first.Width, first.Height);
            if (strictMode)
            {
                var issue = KAnimDiagnosticsEngine.Analyze(package, index => pages[index].Size)
                    .FirstOrDefault(d => d.Severity != global::KAnimGui.Core.Kanim.KAnimDiagnosticSeverity.Info);
                if (issue != null) throw new InvalidDataException($"严格模式：{issue.Location} [{issue.Code}] {issue.Message}");
            }
            return ExportData(package, outputDirectory, baseName, (frame, path) =>
            {
                if (frame == null)
                {
                    using var pixel = new Bitmap(1, 1);
                    if (!File.Exists(path)) pixel.Save(path, ImageFormat.Png);
                    return pixel.Size;
                }
                var page = pages[frame.ImageIndex];
                var rect = GetFrameExportRectangle(frame, page.Width, page.Height);
                using var sprite = page.Clone(rect, PixelFormat.Format32bppArgb);
                sprite.Save(path, ImageFormat.Png);
                return rect.Size;
            }, strictOrder);
        }
        finally
        {
            foreach (var page in pages.Values) page.Dispose();
        }
    }
}
