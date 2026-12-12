using System.IO;

namespace KAnimGui.Presentation.Conversion;

public static class ConversionOutputPathResolver
{
    public static string RootDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "KSE_Output");

    public static string KanimToScmlDirectory => Path.Combine(RootDirectory, "KSE_Scml");

    public static string ScmlToKanimDirectory => Path.Combine(RootDirectory, "KSE_Kanim");

    internal static string Resolve(string outputDirectory, string inputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        var name = Path.GetFileNameWithoutExtension(inputPath);
        if (name.EndsWith("_anim", StringComparison.OrdinalIgnoreCase)) name = name[..^5];
        if (name.TrimEnd(' ', '.').Length == 0 || name.EndsWith(' ') || name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("资源名称不能用作输出目录。");
        return Path.Combine(outputDirectory, name);
    }
}
