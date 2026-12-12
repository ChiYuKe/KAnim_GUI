using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using KanimLib;
using KAnimGui.Core.Kanim;

namespace KAnimGui.KAnimCore
{
    public static partial class KAnimToScmlExporter
    {
        private static string ExportData(KAnimDataPackage package, string outputDirectory, string baseName,
            Func<KFrame?, string, System.Drawing.Size> writeImage, bool strictOrder = false)
        {
            Directory.CreateDirectory(outputDirectory);
            if (package.Build != null && package.Anim != null)
            {
                package.Anim.RepairStringsFromBuild(package.Build);
            }

            var fileMap = BuildFileMap(package, outputDirectory, writeImage, strictOrder);
            var root = new XElement(
                "spriter_data",
                new XAttribute("scml_version", "1.0"),
                new XAttribute("generator", "KAnimGui"),
                new XAttribute("generator_version", "1"));

            root.Add(fileMap.Folder);
            root.Add(BuildEntityElement(package, fileMap, TrimAnimSuffix(baseName)));

            var scmlPath = Path.Combine(outputDirectory, $"{NormalizeFileName(TrimAnimSuffix(baseName))}.scml");
            new XDocument(root).Save(scmlPath);
            return scmlPath;
        }

        private static ScmlFileMap BuildFileMap(KAnimDataPackage package, string outputDirectory,
            Func<KFrame?, string, System.Drawing.Size> writeImage, bool strictOrder)
        {
            var folder = new XElement("folder", new XAttribute("id", 0));
            var files = new Dictionary<(int SymbolHash, int FrameNumber), ScmlFileRef>();
            var nextFileId = 0;

            if (package.Build != null)
            {
                IEnumerable<KSymbol> symbols = package.Build.Symbols;
                if (strictOrder) symbols = symbols.OrderBy(s => s.Name, StringComparer.Ordinal);
                foreach (var symbol in symbols)
                {
                    IEnumerable<KFrame> frames = symbol.Frames;
                    if (strictOrder) frames = frames.OrderBy(f => f.Index);
                    foreach (var frame in frames)
                    {
                        var fileName = $"{NormalizeFileName(symbol.Name)}_{frame.Index}.png";
                        var size = writeImage(frame, Path.Combine(outputDirectory, fileName));
                        var width = size.Width;
                        var height = size.Height;

                        var fileId = nextFileId++;
                        folder.Add(new XElement(
                            "file",
                            new XAttribute("id", fileId),
                            new XAttribute("name", fileName),
                            new XAttribute("width", width),
                            new XAttribute("height", height),
                            new XAttribute("pivot_x", Format(frame.PivotWidth == 0 ? 0 : frame.SpriterPivotX)),
                            new XAttribute("pivot_y", Format(GetSpriterPivotY(frame)))));

                        files[(symbol.Hash, frame.Index)] = new ScmlFileRef(0, fileId);
                    }

                    foreach (var pair in KAnimBuildResolver.BuildFrameLookup(symbol))
                    {
                        if (files.TryGetValue((symbol.Hash, pair.Value.Index), out var fileRef))
                        {
                            files[(symbol.Hash, pair.Key)] = fileRef;
                        }
                    }
                }
            }

            if (package.Anim != null)
            {
                foreach (var element in package.Anim.Banks.SelectMany(bank => bank.Frames).SelectMany(frame => frame.Elements))
                {
                    var key = (element.SymbolHash, element.FrameNumber);
                    if (files.ContainsKey(key))
                    {
                        continue;
                    }

                    var precedingFile = FindPrecedingFile(files, element.SymbolHash, element.FrameNumber);
                    if (precedingFile != null)
                    {
                        files[key] = precedingFile;
                        continue;
                    }

                    var symbolName = package.Anim.SymbolNames.TryGetValue(element.SymbolHash, out var resolvedName)
                        ? resolvedName
                        : $"hash_{element.SymbolHash}";
                    var fileName = $"{NormalizeFileName(symbolName)}_{element.FrameNumber}.png";
                    writeImage(null, Path.Combine(outputDirectory, fileName));

                    var placeholderFileId = nextFileId++;
                    folder.Add(new XElement(
                        "file",
                        new XAttribute("id", placeholderFileId),
                        new XAttribute("name", fileName),
                        new XAttribute("width", 1),
                        new XAttribute("height", 1),
                        new XAttribute("pivot_x", 0),
                        new XAttribute("pivot_y", 0)));

                    files[key] = new ScmlFileRef(0, placeholderFileId);
                }
            }

            return new ScmlFileMap(folder, files);
        }

        private static ScmlFileRef? FindPrecedingFile(
            IReadOnlyDictionary<(int SymbolHash, int FrameNumber), ScmlFileRef> files,
            int symbolHash,
            int frameNumber)
        {
            for (var index = frameNumber - 1; index >= 0; index--)
            {
                if (files.TryGetValue((symbolHash, index), out var fileRef))
                {
                    return fileRef;
                }
            }

            return null;
        }

        private static XElement BuildEntityElement(KAnimDataPackage package, ScmlFileMap fileMap, string baseName)
        {
            var name = package.Build?.Name;
            if (string.IsNullOrWhiteSpace(name) || name == "Uninitialized_Name")
            {
                name = string.IsNullOrWhiteSpace(baseName) ? "KAnim" : baseName;
            }

            var entity = new XElement(
                "entity",
                new XAttribute("id", 0),
                new XAttribute("name", name));

            if (package.Anim == null || package.Anim.Banks.Count == 0)
            {
                entity.Add(BuildStaticAnimation(package, fileMap));
                return entity;
            }

            for (var animationId = 0; animationId < package.Anim.Banks.Count; animationId++)
            {
                entity.Add(BuildAnimationElement(package.Anim.Banks[animationId], package.Anim, fileMap, animationId));
            }

            return entity;
        }

        private static XElement BuildStaticAnimation(KAnimDataPackage package, ScmlFileMap fileMap)
        {
            var animation = new XElement(
                "animation",
                new XAttribute("id", 0),
                new XAttribute("name", "static"),
                new XAttribute("length", 1000),
                new XAttribute("looping", "false"));
            var mainlineKey = new XElement("key", new XAttribute("id", 0), new XAttribute("time", 0));
            var mainline = new XElement("mainline", mainlineKey);
            animation.Add(mainline);

            if (package.Build == null)
            {
                return animation;
            }

            var timelineId = 0;
            foreach (var symbol in package.Build.Symbols)
            {
                var frame = symbol.Frames.FirstOrDefault();
                if (frame == null || !fileMap.Files.TryGetValue((symbol.Hash, frame.Index), out var fileRef))
                {
                    continue;
                }

                mainlineKey.Add(new XElement(
                    "object_ref",
                    new XAttribute("id", timelineId),
                    new XAttribute("timeline", timelineId),
                    new XAttribute("key", 0),
                    new XAttribute("z_index", timelineId)));

                animation.Add(new XElement(
                    "timeline",
                    new XAttribute("id", timelineId),
                    new XAttribute("name", symbol.Name),
                    new XElement(
                        "key",
                        new XAttribute("id", 0),
                        new XAttribute("time", 0),
                        new XElement(
                            "object",
                            new XAttribute("folder", fileRef.FolderId),
                            new XAttribute("file", fileRef.FileId),
                            new XAttribute("x", 0),
                            new XAttribute("y", 0)))));

                timelineId++;
            }

            return animation;
        }

        private static XElement BuildAnimationElement(KAnimBank bank, KAnim anim, ScmlFileMap fileMap, int animationId)
        {
            var frameDurationMs = bank.Rate > 0 ? 1000.0 / bank.Rate : 1000.0 / 30.0;
            var interval = Math.Max(1, (int)Math.Round(frameDurationMs));
            var animationLength = Math.Max(1, interval * Math.Max(1, bank.Frames.Count));
            var animation = new XElement(
                "animation",
                new XAttribute("id", animationId),
                new XAttribute("name", bank.Name),
                new XAttribute("length", animationLength),
                new XAttribute("interval", interval));

            var mainline = new XElement("mainline");
            animation.Add(mainline);

            var timelineIds = BuildTimelineIdMap(bank, anim);
            var timelines = timelineIds
                .OrderBy(pair => pair.Value)
                .ToDictionary(
                    pair => pair.Key,
                    pair => new XElement("timeline", new XAttribute("id", pair.Value), new XAttribute("name", pair.Key)));

            for (var frameIndex = 0; frameIndex < bank.Frames.Count; frameIndex++)
            {
                var frame = bank.Frames[frameIndex];
                var time = frameIndex * interval;
                var mainlineKey = new XElement(
                    "key",
                    new XAttribute("id", frameIndex),
                    new XAttribute("time", time));

                var occurrences = new Dictionary<string, int>();
                for (var elementIndex = 0; elementIndex < frame.Elements.Count; elementIndex++)
                {
                    var element = frame.Elements[elementIndex];
                    if (!fileMap.Files.TryGetValue((element.SymbolHash, element.FrameNumber), out var fileRef))
                    {
                        continue;
                    }

                    var timelineName = GetTimelineOccurrenceName(anim, element, occurrences);
                    var timelineId = timelineIds[timelineName];

                    mainlineKey.Add(new XElement(
                        "object_ref",
                        new XAttribute("id", timelineId),
                        new XAttribute("timeline", timelineId),
                        new XAttribute("key", frameIndex),
                        new XAttribute("z_index", frame.Elements.Count - elementIndex)));

                    var transform = GetTransform(element);
                    timelines[timelineName].Add(new XElement(
                        "key",
                        new XAttribute("id", frameIndex),
                        new XAttribute("time", time),
                        new XElement(
                            "object",
                            new XAttribute("folder", fileRef.FolderId),
                            new XAttribute("file", fileRef.FileId),
                            new XAttribute("x", Format(element.M02 / 2.0)),
                            new XAttribute("y", Format(-element.M12 / 2.0)),
                            new XAttribute("angle", Format(transform.Angle)),
                            new XAttribute("scale_x", Format(transform.ScaleX)),
                            new XAttribute("scale_y", Format(transform.ScaleY)),
                            new XAttribute("a", Format(Math.Clamp(element.Alpha, 0, 1))))));
                }

                mainline.Add(mainlineKey);
            }

            foreach (var timeline in timelines.Values.OrderBy(timeline => int.Parse(timeline.Attribute("id")!.Value, CultureInfo.InvariantCulture)))
            {
                animation.Add(timeline);
            }

            return animation;
        }

        private static Dictionary<string, int> BuildTimelineIdMap(KAnimBank bank, KAnim anim)
        {
            var maxOccurrences = new Dictionary<string, int>();
            var symbolOrder = new List<string>();

            foreach (var frame in bank.Frames)
            {
                var perFrame = new Dictionary<string, int>();
                foreach (var element in frame.Elements)
                {
                    var symbolName = ResolveSymbolName(anim, element.SymbolHash);
                    if (!perFrame.ContainsKey(symbolName))
                    {
                        perFrame[symbolName] = 0;
                    }

                    perFrame[symbolName]++;
                    if (!maxOccurrences.ContainsKey(symbolName))
                    {
                        maxOccurrences[symbolName] = 0;
                        symbolOrder.Add(symbolName);
                    }

                    maxOccurrences[symbolName] = Math.Max(maxOccurrences[symbolName], perFrame[symbolName]);
                }
            }

            var ids = new Dictionary<string, int>();
            var id = 0;
            foreach (var symbolName in symbolOrder)
            {
                for (var occurrence = 0; occurrence < maxOccurrences[symbolName]; occurrence++)
                {
                    ids[$"{symbolName}_{occurrence}"] = id++;
                }
            }

            return ids;
        }

        private static string GetTimelineOccurrenceName(KAnim anim, KAnimElement element, Dictionary<string, int> occurrences)
        {
            var symbolName = ResolveSymbolName(anim, element.SymbolHash);
            if (!occurrences.ContainsKey(symbolName))
            {
                occurrences[symbolName] = 0;
            }
            else
            {
                occurrences[symbolName]++;
            }

            return $"{symbolName}_{occurrences[symbolName]}";
        }

        private static string ResolveSymbolName(KAnim anim, int symbolHash)
        {
            if (anim.SymbolNames.TryGetValue(symbolHash, out var name))
            {
                return name;
            }

            return $"hash_{symbolHash}";
        }

        private static KanimTransform GetTransform(KAnimElement element)
        {
            var scaleX = Math.Sqrt(element.M00 * element.M00 + element.M10 * element.M10);
            var scaleY = Math.Sqrt(element.M01 * element.M01 + element.M11 * element.M11);
            var det = element.M00 * element.M11 - element.M01 * element.M10;
            if (det < 0)
            {
                scaleY *= -1;
            }

            // A hidden sprite can collapse one axis. Recover rotation from the surviving axis.
            var angle = scaleX == 0 ? (scaleY == 0 ? 0 : Math.Atan2(element.M01, element.M11))
                : scaleY == 0 ? Math.Atan2(-element.M10, element.M00)
                : Math.Atan2(element.M01 / scaleY - element.M10 / scaleX,
                    element.M00 / scaleX + element.M11 / scaleY);
            if (angle < 0)
            {
                angle += 2 * Math.PI;
            }

            return new KanimTransform(
                angle * 180.0 / Math.PI,
                scaleX,
                scaleY);
        }

        private static double GetSpriterPivotY(KFrame frame)
        {
            if (frame.PivotHeight == 0)
            {
                return 0;
            }

            return (frame.PivotY / frame.PivotHeight) + 0.5;
        }

        private static System.Drawing.Size GetFrameExportSize(KFrame frame, int? textureWidth, int? textureHeight)
        {
            if (textureWidth.HasValue && textureHeight.HasValue)
            {
                var width = (int)((frame.UV_X2 - frame.UV_X1) * textureWidth.Value);
                var height = (int)((frame.UV_Y2 - frame.UV_Y1) * textureHeight.Value);
                return new System.Drawing.Size(Math.Max(1, width), Math.Max(1, height));
            }

            return new System.Drawing.Size(
                Math.Max(1, (int)Math.Floor(frame.PivotWidth / 2.0)),
                Math.Max(1, (int)Math.Floor(frame.PivotHeight / 2.0)));
        }

        private static System.Drawing.Rectangle GetFrameExportRectangle(KFrame frame, int textureWidth, int textureHeight)
        {
            var x = Math.Max(0, (int)(frame.UV_X1 * textureWidth));
            var y = Math.Max(0, (int)(frame.UV_Y1 * textureHeight));
            var size = GetFrameExportSize(frame, textureWidth, textureHeight);
            var width = Math.Min(size.Width, textureWidth - x);
            var height = Math.Min(size.Height, textureHeight - y);
            return new System.Drawing.Rectangle(x, y, Math.Max(1, width), Math.Max(1, height));
        }

        private static string TrimAnimSuffix(string value)
        {
            return value.EndsWith("_anim", StringComparison.OrdinalIgnoreCase)
                ? value[..^"_anim".Length]
                : value;
        }

        private static string NormalizeFileName(string value)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var chars = string.IsNullOrWhiteSpace(value) ? "unnamed".ToCharArray() : value.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (invalid.Contains(chars[i]))
                {
                    chars[i] = '_';
                }
            }

            return new string(chars);
        }

        private static string Format(double value) => double.IsFinite(value)
            ? value.ToString("0.###############", CultureInfo.InvariantCulture)
            : throw new InvalidDataException("动画包含无效的坐标、透明度或变换值。");

        private sealed record ScmlFileRef(int FolderId, int FileId);

        private sealed record ScmlFileMap(XElement Folder, IReadOnlyDictionary<(int SymbolHash, int FrameNumber), ScmlFileRef> Files);

        private sealed record KanimTransform(double Angle, double ScaleX, double ScaleY);
    }
}
