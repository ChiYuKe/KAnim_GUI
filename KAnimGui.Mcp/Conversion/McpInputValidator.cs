using KAnimGui.Mcp.Security;

namespace KAnimGui.Mcp.Conversion;

internal static class McpInputValidator
{
    private static readonly McpPathPolicy pathPolicy = McpPathPolicy.FromEnvironment();

    public static string ExistingFile(string value, string argumentName)
        => pathPolicy.ValidateInputFile(value, argumentName);

    public static string OutputDirectory(string value)
        => pathPolicy.ValidateOutputDirectory(value);
}
