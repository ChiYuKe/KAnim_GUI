using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using KAnimGui.Core.Kanim;
using KanimLib;
using DrawingColor = System.Drawing.Color;

namespace KAnimGui.KAnimCore
{
    public static partial class ScmlToKanimExporter
    {
        public static ScmlToKanimResult Export(string scmlPath, string outputDirectory)
            => Export(scmlPath, outputDirectory, false, false);

        public static ScmlToKanimResult Export(string scmlPath, string outputDirectory, bool interpolate, bool debone)
            => Read(scmlPath, interpolate, debone, (build, anim, bitmap) => WritePackage(outputDirectory, build, anim, bitmap));

        // Editors can consume the sampled frames and atlas without writing a KAnim package.
        // Keep timeline identity separate from symbols: several tracks can use the same PNG.
        internal static T Read<T>(string scmlPath, bool interpolate, bool debone, Func<KBuild, KAnim, Bitmap, T> consume,
            Dictionary<KAnimElement, string>? layers = null)
        {
            if (!File.Exists(scmlPath))
            {
                throw new FileNotFoundException("SCML 文件不存在。", scmlPath);
            }

            var root = XDocument.Load(scmlPath).Element("spriter_data") ?? throw new InvalidDataException("无效的 SCML 工程。");
            if (root.Elements("entity").Count() != 1) throw new InvalidDataException("SCML 必须包含一个 entity。");
            var entity = root.Element("entity")!;
            if (!entity.Elements("animation").Any()) throw new InvalidDataException("SCML 工程中没有动画。");

            var scmlDirectory = Path.GetDirectoryName(Path.GetFullPath(scmlPath)) ?? Environment.CurrentDirectory;
            var buildName = GetAttr(entity, "name", Path.GetFileNameWithoutExtension(scmlPath));
            if (string.IsNullOrWhiteSpace(buildName) || buildName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException("SCML 实体名称不能用作输出文件名。");
            var files = new Dictionary<int, ScmlFile>();
            try
            {
                ReadFiles(root, entity, scmlDirectory, files);
                var anim = BuildKanimAnim(entity, files, new(interpolate, debone), layers);
                var atlas = PackAtlas(files.Values.ToList());
                using var bitmap = atlas.Bitmap;
                var build = BuildKanimBuild(buildName, files, atlas);
                return consume(build, anim, bitmap);
            }
            finally
            {
                foreach (var file in files.Values) file.Image.Dispose();
            }
        }

        private static ScmlToKanimResult WritePackage(string outputDirectory, KBuild build, KAnim anim, Bitmap bitmap)
        {
            var buildName = build.Name;
            Directory.CreateDirectory(outputDirectory);
            var pngPath = Path.Combine(outputDirectory, $"{buildName}.png");
            var buildPath = Path.Combine(outputDirectory, $"{buildName}_build.bytes");
            var animPath = Path.Combine(outputDirectory, $"{buildName}_anim.bytes");

            bitmap.Save(pngPath, ImageFormat.Png);
            if (!KAnimBinaryFileCodec.WriteBuild(buildPath, build))
            {
                throw new IOException("写入 build.bytes 失败。");
            }

            if (!KAnimBinaryFileCodec.WriteAnim(animPath, anim))
            {
                throw new IOException("写入 anim.bytes 失败。");
            }

            return new ScmlToKanimResult(pngPath, buildPath, animPath);
        }

        private static void ReadFiles(XElement root, XElement entity, string directory, Dictionary<int, ScmlFile> files)
        {
            string Resolve(string name) => ScmlSpriteIndex.ResolvePath(directory, name)
                ?? throw new InvalidDataException($"工程图片缺失或路径不可用：{name}");
            bool IsPlaceholder(string name)
            {
                using var pixel = new Bitmap(Resolve(name));
                return pixel.Width == 1 && pixel.Height == 1 && pixel.GetPixel(0, 0).A == 0;
            }

            foreach (var sprite in ScmlSpriteIndex.Resolve(root, entity, IsPlaceholder))
            {
                var pivotX = GetFloat(sprite.File, "pivot_x", 0f);
                var pivotY = GetFloat(sprite.File, "pivot_y", 1f);
                var image = new Bitmap(Resolve(sprite.Name));
                files.Add(sprite.Id, new ScmlFile(sprite.Id, sprite.Symbol, sprite.Frame,
                    image.Width, image.Height, pivotX, pivotY, image));
            }
        }

        private static PackedAtlas PackAtlas(List<ScmlFile> files)
        {
            var maxWidth = Math.Max(64, NextPowerOfTwo((int)Math.Ceiling(Math.Sqrt(files.Sum(file => file.Width * file.Height)))));
            maxWidth = Math.Min(4096, Math.Max(maxWidth, files.Max(file => file.Width)));

            var positions = new Dictionary<int, Rectangle>();
            var x = 0;
            var y = 0;
            var rowHeight = 0;
            foreach (var file in files.OrderBy(file => file.SymbolName, StringComparer.Ordinal).ThenBy(file => file.FrameNumber))
            {
                if (x > 0 && x + file.Width > maxWidth)
                {
                    x = 0;
                    y += rowHeight;
                    rowHeight = 0;
                }

                positions[file.Id] = new Rectangle(x, y, file.Width, file.Height);
                x += file.Width;
                rowHeight = Math.Max(rowHeight, file.Height);
            }

            var atlasWidth = NextPowerOfTwo(Math.Max(1, positions.Values.Max(rect => rect.Right)));
            var atlasHeight = NextPowerOfTwo(Math.Max(1, positions.Values.Max(rect => rect.Bottom)));
            var atlas = new Bitmap(atlasWidth, atlasHeight, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(atlas))
            {
                graphics.Clear(DrawingColor.Transparent);
                foreach (var file in files)
                {
                    graphics.DrawImage(file.Image, positions[file.Id]);
                }
            }

            return new PackedAtlas(atlas, positions);
        }

        private static KBuild BuildKanimBuild(string buildName, IReadOnlyDictionary<int, ScmlFile> files, PackedAtlas atlas)
        {
            var build = new KBuild
            {
                Version = KBuild.CURRENT_BUILD_VERSION,
                Name = buildName
            };

            foreach (var group in files.Values
                         .GroupBy(file => file.SymbolName)
                         .OrderBy(group => group.Key, StringComparer.Ordinal))
            {
                var symbol = new KSymbol(build)
                {
                    Hash = group.Key.KHash(),
                    Path = group.Key.KHash(),
                    Color = DrawingColor.FromArgb(0),
                    Flags = 0
                };

                build.SymbolNames[symbol.Hash] = group.Key;

                foreach (var file in group.OrderBy(file => file.FrameNumber))
                {
                    var rect = atlas.Positions[file.Id];
                    var frame = new KFrame(symbol)
                    {
                        Index = file.FrameNumber,
                        Duration = 1,
                        ImageIndex = 0,
                        PivotWidth = file.Width * 2f,
                        PivotHeight = file.Height * 2f,
                        PivotX = -(file.PivotX - 0.5f) * file.Width * 2f,
                        PivotY = (file.PivotY - 0.5f) * file.Height * 2f,
                        UV_X1 = (float)rect.Left / atlas.Bitmap.Width,
                        UV_Y1 = (float)rect.Top / atlas.Bitmap.Height,
                        UV_X2 = (float)rect.Right / atlas.Bitmap.Width,
                        UV_Y2 = (float)rect.Bottom / atlas.Bitmap.Height
                    };
                    symbol.Frames.Add(frame);
                }

                symbol.FrameCount = symbol.Frames.Count;
                build.Symbols.Add(symbol);
            }

            build.SymbolCount = build.Symbols.Count;
            build.FrameCount = build.Symbols.Sum(symbol => symbol.Frames.Count);
            return build;
        }

        private static KAnim BuildKanimAnim(XElement entity, IReadOnlyDictionary<int, ScmlFile> files, SamplingOptions options,
            Dictionary<KAnimElement, string>? layers)
        {
            var anim = new KAnim
            {
                Version = 5
            };

            foreach (var animationNode in entity.Elements("animation"))
            {
                var bankName = GetRequiredAttr(animationNode, "name");
                var sampler = new ScmlAnimationSampler(animationNode, options, files);
                var bank = new KAnimBank(anim)
                {
                    Name = bankName,
                    Hash = bankName.KHash(),
                    Rate = sampler.Rate
                };

                anim.SymbolNames[bank.Hash] = bankName;
                foreach (var objects in sampler.Frames())
                {
                    var frame = new KAnimFrame(bank);
                    var bounds = new BoundsAccumulator();
                    foreach (var (fileId, pose, layer) in objects)
                    {
                        if (!files.TryGetValue(fileId, out var file))
                        {
                            throw new InvalidDataException($"动画 {bankName} 引用了不存在的图片 {fileId}。");
                        }

                        var symbolHash = file.SymbolName.KHash();
                        var element = new KAnimElement(frame)
                        {
                            SymbolHash = symbolHash,
                            FrameNumber = file.FrameNumber,
                            FolderHash = symbolHash,
                            Flags = 0,
                            Alpha = pose.Alpha,
                            Blue = 1f,
                            Green = 1f,
                            Red = 1f,
                            M02 = pose.X * 2f,
                            M12 = -pose.Y * 2f,
                            Unused = 0f
                        };

                        var angle = pose.Angle * MathF.PI / 180f;
                        var scaleX = pose.ScaleX;
                        var scaleY = pose.ScaleY;
                        element.M00 = scaleX * MathF.Cos(angle);
                        element.M10 = scaleX * -MathF.Sin(angle);
                        element.M01 = scaleY * MathF.Sin(angle);
                        element.M11 = scaleY * MathF.Cos(angle);

                        frame.Elements.Add(element);
                        layers?.Add(element, layer);
                        anim.SymbolNames[symbolHash] = file.SymbolName;
                        bounds.Include(pose.X, pose.Y, file.Width, file.Height, scaleX, scaleY);
                    }

                    frame.ElementCount = frame.Elements.Count;
                    frame.X = bounds.CenterX;
                    frame.Y = bounds.CenterY;
                    frame.Width = bounds.Width;
                    frame.Height = bounds.Height;
                    bank.Frames.Add(frame);
                }

                bank.FrameCount = bank.Frames.Count;
                anim.Banks.Add(bank);
            }

            anim.BankCount = anim.Banks.Count;
            anim.FrameCount = anim.Banks.Sum(bank => bank.Frames.Count);
            anim.ElementCount = anim.Banks.SelectMany(bank => bank.Frames).Sum(frame => frame.Elements.Count);
            anim.MaxVisSymbols = anim.Banks.SelectMany(bank => bank.Frames).Select(frame => frame.Elements.Count).DefaultIfEmpty(0).Max();
            return anim;
        }

        private static int NextPowerOfTwo(int value)
        {
            var result = 1;
            while (result < value)
            {
                result *= 2;
            }

            return result;
        }

        private static string GetRequiredAttr(XElement element, string name) =>
            element.Attribute(name)?.Value ?? throw new InvalidDataException($"节点 <{element.Name}> 缺少属性 {name}。");

        private static string GetAttr(XElement element, string name, string defaultValue) =>
            element.Attribute(name)?.Value ?? defaultValue;

        private static float GetFloat(XElement element, string name, float defaultValue = 0f)
        {
            if (element.Attribute(name) is not { } attribute) return defaultValue;
            if (float.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value))
                return value;
            throw new InvalidDataException($"节点 <{element.Name}> 的 {name} 数值无效：{attribute.Value}。");
        }

        private sealed record ScmlFile(
            int Id,
            string SymbolName,
            int FrameNumber,
            int Width,
            int Height,
            float PivotX,
            float PivotY,
            Bitmap Image);

        private sealed record PackedAtlas(Bitmap Bitmap, IReadOnlyDictionary<int, Rectangle> Positions);

        private sealed class BoundsAccumulator
        {
            private float minX = float.MaxValue;
            private float minY = float.MaxValue;
            private float maxX = float.MinValue;
            private float maxY = float.MinValue;

            public float CenterX => HasValue ? (minX + maxX) / 2f : 0f;
            public float CenterY => HasValue ? (minY + maxY) / 2f : 0f;
            public float Width => HasValue ? maxX - minX : 0f;
            public float Height => HasValue ? maxY - minY : 0f;

            private bool HasValue => minX != float.MaxValue;

            public void Include(float x, float y, int width, int height, float scaleX, float scaleY)
            {
                var scaledWidth = Math.Abs(width * scaleX);
                var scaledHeight = Math.Abs(height * scaleY);
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x + scaledWidth);
                maxY = Math.Max(maxY, y + scaledHeight);
            }
        }
    }

    public sealed record ScmlToKanimResult(string PngPath, string BuildPath, string AnimPath);
}
