using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KanimLib;
using KAnimGui.KAnimCore;

namespace KAnimGui.Presentation.Preview;

/// <summary>
/// Encapsulates PNG encoding and texture-region replacement for the previewer.
/// </summary>
public sealed class KAnimPreviewImageService
{
    public void SavePng(BitmapSource image, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        using var fileStream = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(fileStream);
    }

    public void SavePackage(
        BitmapImage texture,
        KBuild build,
        KAnim anim,
        string texturePath,
        string buildPath,
        string animPath)
    {
        ArgumentNullException.ThrowIfNull(texture);
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(anim);
        ArgumentException.ThrowIfNullOrWhiteSpace(texturePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(buildPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(animPath);

        string[] targets = { texturePath, buildPath, animPath };
        if (targets.Any(path => !File.Exists(path)))
        {
            throw new FileNotFoundException("当前 KAnim 包的源文件不完整，无法保存。");
        }

        string token = Guid.NewGuid().ToString("N");
        string[] temporaryPaths =
        {
            texturePath + $".kanimgui-{token}.tmp",
            buildPath + $".kanimgui-{token}.tmp",
            animPath + $".kanimgui-{token}.tmp"
        };
        var backups = new List<(string Target, string Backup)>();

        try
        {
            SavePng(texture, temporaryPaths[0]);
            if (!KAnimBinaryFileCodec.WriteBuild(temporaryPaths[1], build))
            {
                throw new IOException("写入 _build.bytes 失败。");
            }

            if (!KAnimBinaryFileCodec.WriteAnim(temporaryPaths[2], anim))
            {
                throw new IOException("写入 _anim.bytes 失败。");
            }

            foreach (string target in targets)
            {
                string backup = target + $".kanimgui-{token}.bak";
                File.Copy(target, backup, overwrite: true);
                backups.Add((target, backup));
            }

            for (int index = 0; index < targets.Length; index++)
            {
                File.Move(temporaryPaths[index], targets[index], overwrite: true);
            }

            foreach (var backup in backups)
            {
                TryDelete(backup.Backup);
            }
        }
        catch
        {
            foreach (var backup in backups)
            {
                try
                {
                    if (File.Exists(backup.Backup))
                    {
                        File.Move(backup.Backup, backup.Target, overwrite: true);
                    }
                }
                catch
                {
                    // Preserve the original exception; the backup is best effort.
                }
            }

            throw;
        }
        finally
        {
            foreach (string temporaryPath in temporaryPaths)
            {
                TryDelete(temporaryPath);
            }

            foreach (var backup in backups)
            {
                TryDelete(backup.Backup);
            }
        }
    }

    public BitmapImage ReplaceRegion(BitmapImage texture, Int32Rect targetRect, string replacementPath)
    {
        ArgumentNullException.ThrowIfNull(texture);
        ArgumentException.ThrowIfNullOrWhiteSpace(replacementPath);
        if (targetRect.Width <= 0 || targetRect.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetRect), "替换区域必须包含像素。");
        }

        var originalImage = new BitmapImage();
        originalImage.BeginInit();
        originalImage.CacheOption = BitmapCacheOption.OnLoad;
        originalImage.UriSource = new Uri(replacementPath, UriKind.Absolute);
        originalImage.EndInit();
        originalImage.Freeze();

        var scaled = new TransformedBitmap(originalImage, new ScaleTransform(
            (double)targetRect.Width / originalImage.PixelWidth,
            (double)targetRect.Height / originalImage.PixelHeight));
        scaled.Freeze();

        var writeable = new WriteableBitmap(texture);
        int stride = targetRect.Width * 4;
        byte[] pixels = new byte[stride * targetRect.Height];
        scaled.CopyPixels(pixels, stride, 0);
        writeable.WritePixels(targetRect, pixels, stride, 0);
        return ToBitmapImage(writeable);
    }

    private static BitmapImage ToBitmapImage(WriteableBitmap writeable)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(writeable));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
