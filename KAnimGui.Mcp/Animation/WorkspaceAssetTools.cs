using System.ComponentModel;
using KAnimGui.Mcp.Security;
using KAnimStudio;
using ModelContextProtocol.Server;

namespace KAnimGui.Mcp.Animation;

internal sealed record WorkspaceAsset(string Name, string Path, string Type);

[McpServerToolType]
internal sealed class WorkspaceAssetTools(AnimationSession session)
{
    [McpServerTool(Name = "search_workspace_assets", ReadOnly = true, Destructive = false, UseStructuredContent = true)]
    [Description("查找用户放在 Workspace/Input 的 PNG、SCML 和 Output/SCML 下的工程。返回路径供 import_sprite 或 open_animation_project 使用。可按相对路径、中文部件名筛选。")]
    public CatalogMcpPage<WorkspaceAsset> Search(string? query = null, int offset = 0, int limit = 30,
        CancellationToken cancellationToken = default)
    {
        CatalogMcpPage<WorkspaceAsset>.Validate(offset, limit);
        var policy = McpPathPolicy.FromEnvironment();
        var terms = CatalogMcpSession.Terms(query);
        var results = new List<WorkspaceAsset>();
        int skipped = 0;
        foreach (var directory in new[] { session.Storage.Input, session.Storage.Scml })
        {
            try
            {
                policy.EnsureAllowed(directory);
                AnimationSession.RejectLinks(directory);
                if (!Directory.Exists(directory)) continue;
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System };
                foreach (var path in Directory.EnumerateFiles(directory, "*", options))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var ext = Path.GetExtension(path).ToLowerInvariant();
                    if (ext != ".scml" && !(directory == session.Storage.Input && ext == ".png")) continue;
                    var relative = Path.GetRelativePath(directory, path);
                    if (relative.StartsWith(".saving-", StringComparison.Ordinal) ||
                        !terms.All(t => CatalogMcpSession.Matches(relative, t))) continue;
                    results.Add(new(Path.GetFileNameWithoutExtension(path), path, ext == ".png" ? "PNG" : "SCML"));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
        }
        return CatalogMcpPage<WorkspaceAsset>.From(results.OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase), offset, limit, skipped);
    }
}
