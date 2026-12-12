using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KAnimGui.Core.Kanim;
using KanimLib;

namespace KAnimGui.KAnimCore
{
    public static partial class KAnimToScmlExporter
    {
        public static string Export(string texturePath, string buildPath, string animPath, string outputDirectory)
        {
            var package = KAnimDecoder.LoadPackage(texturePath, buildPath, animPath);
            return ExportPackage(package, outputDirectory, Path.GetFileNameWithoutExtension(animPath));
        }

        public static string ExportPackage(KAnimPackage package, string outputDirectory, string baseName)
        {
            var texture = package.Texture;
            var data = new KAnimDataPackage(package.Build, package.Anim, texture?.PixelWidth, texture?.PixelHeight);
            return ExportData(data, outputDirectory, baseName, (rect, path) =>
            {
                if (texture != null && rect.HasValue) TryWriteFrameImage(texture, rect.Value, path);
                else WritePlaceholderPng(path);
            });
        }

        private static void TryWriteFrameImage(BitmapSource texture, System.Drawing.Rectangle rect, string outputPath)
        {
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                WritePlaceholderPng(outputPath);
                return;
            }

            var cropped = new CroppedBitmap(texture, new Int32Rect(rect.X, rect.Y, rect.Width, rect.Height));
            using var stream = File.Create(outputPath);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(cropped));
            encoder.Save(stream);
        }

        private static void WritePlaceholderPng(string outputPath)
        {
            if (File.Exists(outputPath))
            {
                return;
            }

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 1, 1));
            }

            var bitmap = new RenderTargetBitmap(1, 1, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            using var stream = File.Create(outputPath);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(stream);
        }
    }
}
