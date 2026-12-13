namespace KAnimGui.Mcp.Security;

internal sealed class McpPathPolicy
{
    private readonly string[] allowedRoots;

    private McpPathPolicy(IEnumerable<string> allowedRoots)
    {
        this.allowedRoots = allowedRoots
            .Select(Path.GetFullPath)
            .Select(TrimDirectorySeparator)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static McpPathPolicy FromEnvironment() => new(
        (Environment.GetEnvironmentVariable("KANIM_MCP_ALLOWED_ROOTS") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    public string ValidateInputFile(string value, string argumentName)
    {
        string path = Required(value, argumentName);
        string fullPath = Path.GetFullPath(path);
        EnsureAllowed(fullPath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"找不到文件: {fullPath}", fullPath);
        }

        return fullPath;
    }

    public string ValidateOutputDirectory(string value)
    {
        string path = Required(value, nameof(ValidateOutputDirectory));
        string fullPath = Path.GetFullPath(path);
        string root = Path.GetPathRoot(fullPath) ?? string.Empty;
        if (string.Equals(TrimDirectorySeparator(fullPath), TrimDirectorySeparator(root), StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("不允许把磁盘根目录作为 MCP 输出目录。");
        }

        EnsureAllowed(fullPath);
        Directory.CreateDirectory(fullPath);
        return fullPath;
    }

    internal void EnsureAllowed(string path)
    {
        if (allowedRoots.Length == 0)
        {
            return;
        }

        string normalized = TrimDirectorySeparator(path);
        bool allowed = allowedRoots.Any(root =>
            normalized.Equals(root, StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith(root + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (!allowed)
        {
            throw new UnauthorizedAccessException($"路径不在 KANIM_MCP_ALLOWED_ROOTS 允许的目录内: {path}");
        }
    }

    private static string Required(string value, string argumentName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("参数不能为空。", argumentName);
        }

        return value.Trim();
    }

    private static string TrimDirectorySeparator(string path) =>
        path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
