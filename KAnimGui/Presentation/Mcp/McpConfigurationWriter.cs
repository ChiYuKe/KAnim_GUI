using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace KAnimGui.Presentation.Mcp;

internal static class McpConfigurationWriter
{
    private static readonly JsonSerializerOptions jsonOptions = new()
    {
        WriteIndented = true
    };

    public static string ConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KAnimGui",
        "mcp-server.json");

    public static void Save(string configuredServerPath, string allowedRoots)
    {
        try
        {
            string directory = Path.GetDirectoryName(ConfigPath)!;
            Directory.CreateDirectory(directory);
            string temporaryPath = ConfigPath + ".tmp";
            File.WriteAllText(temporaryPath, BuildJson(configuredServerPath, allowedRoots));
            File.Move(temporaryPath, ConfigPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Unable to save MCP client configuration: {ex}");
        }
    }

    public static string BuildJson(string configuredServerPath, string allowedRoots, string[]? arguments = null)
    {
        string command = ResolveServerPath(configuredServerPath);
        var configuration = new
        {
            mcpServers = new
            {
                kanimStudio = new
                {
                    command,
                    args = arguments ?? Array.Empty<string>(),
                    env = new
                    {
                        KANIM_MCP_ALLOWED_ROOTS = allowedRoots ?? string.Empty
                    }
                }
            }
        };
        return JsonSerializer.Serialize(configuration, jsonOptions);
    }

    public static string ResolveServerPath(string configuredServerPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredServerPath))
        {
            return Path.GetFullPath(configuredServerPath.Trim());
        }

        string bundledPath = Path.Combine(AppContext.BaseDirectory, "KAnimGui.Mcp.exe");
        return File.Exists(bundledPath) ? bundledPath : "KAnimGui.Mcp.exe";
    }
}
