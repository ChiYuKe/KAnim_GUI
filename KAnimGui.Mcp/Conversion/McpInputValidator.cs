namespace KAnimGui.Mcp.Conversion;

internal static class McpInputValidator
{
    public static string ExistingFile(string value, string argumentName)
    {
        string path = Required(value, argumentName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"找不到文件: {path}", path);
        }

        return Path.GetFullPath(path);
    }

    public static string OutputDirectory(string value)
    {
        string path = Required(value, nameof(OutputDirectory));
        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(fullPath);
        return fullPath;
    }

    private static string Required(string value, string argumentName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("参数不能为空。", argumentName);
        }

        return value.Trim();
    }
}
