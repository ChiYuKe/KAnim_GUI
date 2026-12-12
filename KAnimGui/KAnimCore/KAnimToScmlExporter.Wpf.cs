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
        public static string ExportPackage(KAnimPackage package, string outputDirectory, string baseName)
        {
            var texture = package.Texture;
            var data = new KAnimDataPackage(package.Build, package.Anim, texture?.PixelWidth, texture?.PixelHeight);
            return ExportData(data, outputDirectory, baseName, (frame, path) =>
            {
                if (texture != null && frame != null)
                {
                    var rect = GetFrameExportRectangle(frame, texture.PixelWidth, texture.PixelHeight);
                    TryWriteFrameImage(texture, rect, path);
                    return rect.Size;
                }
                WritePlaceholderPng(path);
                return frame == null ? new System.Drawing.Size(1, 1) : GetFrameExportSize(frame, null, null);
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
