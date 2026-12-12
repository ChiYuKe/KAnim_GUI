using System.Globalization;
using System.Xml.Linq;
using KanimLib;

namespace KAnimGui.Core.Kanim;

public sealed record ScmlSprite(int Id, string Name, string Symbol, int Frame, XElement File);

/// <summary>Resolve folder-local Spriter IDs into unambiguous KAnim symbol/frame pairs.</summary>
public static class ScmlSpriteIndex
{
    public static string? ResolvePath(string directory, string name)
    {
        if (Path.IsPathRooted(name) || name.Contains(':') || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            return null;
        var path = directory;
        foreach (var part in name.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part.EndsWith('.') || part.EndsWith(' ')) return null;
            path = Path.Combine(path, part);
            if (!Path.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return null;
        }
        return File.Exists(path) ? path : null;
    }

    // The document belongs to this conversion. Only in-memory object references are rewritten.
    public static IReadOnlyList<ScmlSprite> Resolve(XElement root, XElement entity, Func<string, bool> isTransparentPixel)
    {
        var sources = new Dictionary<(int Folder, int File), List<ScmlSprite>>();
        var sprites = new List<ScmlSprite>();
        var folders = new HashSet<int>();
        var symbols = new Dictionary<int, string>();
        var used = new Dictionary<int, HashSet<int>>();
        foreach (var folder in root.Elements("folder"))
        {
            var folderId = Id(folder, "id", 0);
            if (!folders.Add(folderId)) throw new InvalidDataException($"SCML 文件夹编号重复：{folderId}。");
            foreach (var file in folder.Elements("file"))
            {
                var key = (folderId, Id(file, "id"));
                var name = (string?)file.Attribute("name") ?? throw new InvalidDataException("图片缺少名称。");
                var (symbol, frame) = ParseStem(Path.GetFileNameWithoutExtension(name.Replace('\\', '/')));
                var hash = symbol.KHash();
                if (symbols.TryGetValue(hash, out var previous) && previous != symbol)
                    throw new InvalidDataException($"符号哈希冲突：{previous}、{symbol}。");
                symbols[hash] = symbol;
                if (!used.TryGetValue(hash, out var frames)) used[hash] = frames = [];
                frames.Add(frame);
                if (!sources.TryGetValue(key, out var candidates)) sources[key] = candidates = [];
                var sprite = new ScmlSprite(sprites.Count, name, symbol, frame, file);
                candidates.Add(sprite);
                sprites.Add(sprite);
            }
        }
        if (sprites.Count == 0) throw new InvalidDataException("SCML 中没有可用的图片。");
        foreach (var pair in sources.Where(pair => pair.Value.Count > 1))
        {
            if (!pair.Value.All(s => isTransparentPixel(s.Name)))
                throw new InvalidDataException($"SCML 图片编号重复：folder={pair.Key.Folder}, file={pair.Key.File}。");
        }

        // Preserve explicit numeric suffixes before assigning unused frames to aliases like body.png.
        var assigned = new HashSet<(int, int)>();
        var next = new Dictionary<int, int>();
        foreach (var sprite in sprites.OrderBy(s => !HasFrameSuffix(s.Name)))
        {
            var hash = sprite.Symbol.KHash();
            if (assigned.Add((hash, sprite.Frame))) continue;
            var index = next.GetValueOrDefault(hash);
            while (!used[hash].Add(index)) index++;
            next[hash] = index + 1;
            sprites[sprite.Id] = sprite with { Frame = index };
        }

        foreach (var timeline in entity.Elements("animation").Elements("timeline"))
        foreach (var obj in timeline.Elements("key").Elements("object"))
        {
            var folder = Id(obj, "folder", 0);
            var file = Id(obj, "file");
            if (!sources.TryGetValue((folder, file), out var candidates))
                throw new InvalidDataException($"找不到图片引用：folder={folder}, file={file}。");
            var target = candidates.Count == 1 ? candidates[0] : ResolvePlaceholder(candidates, timeline);
            obj.SetAttributeValue("folder", 0);
            obj.SetAttributeValue("file", target.Id);
        }
        return sprites;
    }

    private static ScmlSprite ResolvePlaceholder(List<ScmlSprite> candidates, XElement timeline)
    {
        // Older exports shared one ID for all 1x1 placeholders. Timeline suffixes are occurrence
        // numbers, not guaranteed source frame numbers. Never guess across different symbols.
        var name = (string?)timeline.Attribute("name") ?? "";
        var (symbol, occurrence) = ParseStem(name);
        var matches = candidates.Where(s => s.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) matches = candidates.Where(s => s.Symbol.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.FirstOrDefault(s => s.Frame == occurrence) ?? matches.MinBy(s => s.Frame)
            ?? throw new InvalidDataException($"无法根据时间轴 {name} 区分重复的占位图编号。");
    }

    private static int Id(XElement element, string name, int? fallback = null)
    {
        var value = (string?)element.Attribute(name);
        if (value == null && fallback.HasValue) return fallback.Value;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            throw new InvalidDataException($"节点 <{element.Name}> 缺少或包含无效的 {name} 编号。");
        return id;
    }

    private static bool HasFrameSuffix(string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name.Replace('\\', '/'));
        return ParseStem(stem).Symbol != stem;
    }

    private static (string Symbol, int Frame) ParseStem(string stem)
    {
        var split = stem.LastIndexOf('_');
        return split > 0 && int.TryParse(stem.AsSpan(split + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var frame)
            ? (stem[..split], frame) : (stem, 0);
    }
}
