using KAnimGui.Mcp.Security;

namespace KAnimGui.Tests;

[Collection(nameof(McpPathPolicyTests))]
public sealed class McpPathPolicyTests
{
    [Fact]
    public void OutputDirectory_RejectsDriveRoot()
    {
        McpPathPolicy policy = McpPathPolicy.FromEnvironment();
        string root = Path.GetPathRoot(Path.GetTempPath())!;

        Assert.Throws<UnauthorizedAccessException>(() => policy.ValidateOutputDirectory(root));
    }

    [Fact]
    public void AllowedRoots_RejectsOutsideDirectory()
    {
        string root = Path.Combine(Path.GetTempPath(), "KAnimGuiMcpTests", Guid.NewGuid().ToString("N"));
        string outside = Path.Combine(Path.GetTempPath(), "KAnimGuiMcpOutside", Guid.NewGuid().ToString("N"));
        string? original = Environment.GetEnvironmentVariable("KANIM_MCP_ALLOWED_ROOTS");
        try
        {
            Environment.SetEnvironmentVariable("KANIM_MCP_ALLOWED_ROOTS", root);
            McpPathPolicy policy = McpPathPolicy.FromEnvironment();

            Assert.Throws<UnauthorizedAccessException>(() => policy.ValidateOutputDirectory(outside));
        }
        finally
        {
            Environment.SetEnvironmentVariable("KANIM_MCP_ALLOWED_ROOTS", original);
        }
    }

    [Fact]
    public async Task AllowedRoots_AcceptsExistingInputFile()
    {
        string root = Path.Combine(Path.GetTempPath(), "KAnimGuiMcpTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "sample.bytes");
        await File.WriteAllTextAsync(file, "sample");
        string? original = Environment.GetEnvironmentVariable("KANIM_MCP_ALLOWED_ROOTS");
        try
        {
            Environment.SetEnvironmentVariable("KANIM_MCP_ALLOWED_ROOTS", root);
            McpPathPolicy policy = McpPathPolicy.FromEnvironment();

            Assert.Equal(Path.GetFullPath(file), policy.ValidateInputFile(file, nameof(file)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("KANIM_MCP_ALLOWED_ROOTS", original);
            Directory.Delete(root, true);
        }
    }
}
