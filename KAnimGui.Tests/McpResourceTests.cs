using KAnimGui.Application.ResourceBridge;
using KAnimGui.Mcp.ResourceBridge;

namespace KAnimGui.Tests;

public sealed class McpResourceTests
{
    [Fact]
    public async Task PagesUseStableOrderAndPreserveTotal()
    {
        var tools = new ResourceBridgeTools(new Bridge());
        var request = new ResourceSearchRequest(Query: "ICONS", Limit: 1);
        var first = await tools.ListResourcesAsync(request);
        Assert.Equal(2, first.TotalMatches);
        Assert.Equal("a", Assert.Single(first.Resources).Id);
        Assert.Equal(1, first.NextOffset);
        var last = await tools.ListResourcesAsync(request with { Offset = 1 });
        Assert.Equal("b", Assert.Single(last.Resources).Id);
        Assert.Null(last.NextOffset);
        Assert.Empty((await tools.ListResourcesAsync(request with { Offset = int.MaxValue })).Resources);
    }

    [Fact]
    public async Task OfflineSearchResultCanBePreviewedByIdAndSource()
    {
        var bridge = new Bridge();
        var list = await new ResourceBridgeTools(bridge).ListResourcesAsync(new(Type: " sprite ", Source: "offline"));
        var item = Assert.Single(list.Resources);
        var tools = new ResourcePreviewExportTools(bridge, bridge);
        var reference = new ResourceReference(Id: item.Id, Type: item.Type, IncludeOffline: true);
        Assert.False((await tools.PreviewAsync(reference)).Succeeded);
        var preview = await tools.PreviewAsync(reference with { Source = item.Source, IncludeOffline = false });
        Assert.True(preview.Succeeded);
        Assert.Equal("Offline", preview.PngBase64);
        Assert.False((await tools.ExportAsync(new(Id: "missing"))).Succeeded);
    }

    [Fact]
    public async Task InvalidInputAndConnectionFailuresReturnErrorsButCancellationPropagates()
    {
        var bridge = new Bridge { Offline = true };
        var tools = new ResourcePreviewExportTools(bridge, bridge);
        var list = new ResourceBridgeTools(bridge);
        Assert.Contains("Offset", (await list.ListResourcesAsync(new(Offset: -1))).ErrorMessage);
        Assert.Contains("Source", (await tools.PreviewAsync(new("icon", Source: "bad"))).ErrorMessage);
        Assert.Contains("Id", (await tools.ExportAsync(new())).ErrorMessage);
        Assert.Equal("down", (await list.ListResourcesAsync(new())).ErrorMessage);
        Assert.Equal("down", (await tools.PreviewAsync(new("icon"))).ErrorMessage);
        Assert.Equal("down", (await tools.ExportAsync(new("icon"))).ErrorMessage);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => list.ListResourcesAsync(new(), new CancellationToken(true)));
    }

    private sealed class Bridge : IResourceBridgeClient, IResourceBridgeExportService
    {
        public bool Offline { get; init; }
        private static BridgeSpriteResource Sprite(string id, BridgeResourceSource source = BridgeResourceSource.Loaded) =>
            new(new(BridgeResourceType.Sprite, source, id, "icon"), "icons", 1, 1);

        public Task<BridgeSnapshot> GetSnapshotAsync(CancellationToken token) => Offline
            ? throw new InvalidOperationException("down")
            : Task.FromResult(new BridgeSnapshot("local", new(true, "test", "1", 0, true, 0, 0),
                [], [], [Sprite("b"), Sprite("a")], [Sprite("a", BridgeResourceSource.Offline)]));

        public Task<BridgeSpritePackage> GetSpritePackageAsync(string url, BridgeResourceKey key, CancellationToken token) =>
            Task.FromResult(new BridgeSpritePackage(true, key.Name, key.Source, key.Source.ToString(), 1, 1, null, null));
        public Task<BridgeKAnimPackage> GetKAnimPackageAsync(string url, BridgeResourceKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<BridgePreview> GetPreviewAsync(string url, BridgeResourceKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<ExportArtifact> ExportAsync(BridgeExportRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<BatchExportResult> ExportBatchAsync(IEnumerable<BridgeExportRequest> requests, IProgress<BatchProgress>? progress, CancellationToken token) => throw new NotSupportedException();
        public Task<string?> WriteFailureReportAsync(IEnumerable<string> failures, CancellationToken token) => throw new NotSupportedException();
    }
}
