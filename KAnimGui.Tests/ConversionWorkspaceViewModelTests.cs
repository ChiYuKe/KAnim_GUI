using KAnimGui.Application.Conversion;
using KAnimGui.Infrastructure.Platform;
using KAnimGui.Presentation.Conversion;

namespace KAnimGui.Tests;

public sealed class ConversionWorkspaceViewModelTests
{
    [Fact]
    public void Constructor_UsesDefaultOutputDirectories()
    {
        using var viewModel = new ConversionWorkspaceViewModel(
            new FakeConversionService(),
            new FakeInputFilePreparer(),
            new LocalFileSystemGateway());

        Assert.Equal(ConversionOutputPathResolver.KanimToScmlDirectory, viewModel.KanimOutputDirectory);
        Assert.Equal(ConversionOutputPathResolver.ScmlToKanimDirectory, viewModel.ScmlOutputDirectory);
    }

    [Fact]
    public async Task ViewModel_BuildsTypedKanimRequestAndPublishesLog()
    {
        string root = Path.Combine(Path.GetTempPath(), "KAnimGuiTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string png = Path.Combine(root, "hero.png");
            string anim = Path.Combine(root, "hero_anim.bytes");
            string build = Path.Combine(root, "hero_build.bytes");
            await File.WriteAllBytesAsync(png, new byte[] { 1 });
            await File.WriteAllBytesAsync(anim, new byte[] { 2 });
            await File.WriteAllBytesAsync(build, new byte[] { 3 });
            var service = new FakeConversionService();
            using var viewModel = new ConversionWorkspaceViewModel(service, new FakeInputFilePreparer(), new LocalFileSystemGateway())
            {
                PngPath = png,
                AnimPath = anim,
                BuildPath = build,
                KanimOutputDirectory = root,
                StrictMode = true,
                StrictOrder = true
            };

            await viewModel.ConvertKanimCommand.ExecuteAsync(null);
            await Task.Delay(50);

            var request = Assert.IsType<KanimToScmlRequest>(service.LastRequest);
            Assert.True(request.StrictMode);
            Assert.True(request.StrictOrder);
            Assert.Contains("转换完成", viewModel.KanimLog);
            Assert.Equal("转换成功", viewModel.KanimStatus);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task ViewModel_BatchUsesFileMatcherAndReportsResults()
    {
        string root = Path.Combine(Path.GetTempPath(), "KAnimGuiTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "hero.png"), new byte[] { 1 });
            await File.WriteAllBytesAsync(Path.Combine(root, "hero_anim.bytes"), new byte[] { 2 });
            await File.WriteAllBytesAsync(Path.Combine(root, "hero_build.bytes"), new byte[] { 3 });
            var service = new FakeConversionService();
            using var viewModel = new ConversionWorkspaceViewModel(service, new FakeInputFilePreparer(), new LocalFileSystemGateway())
            {
                KanimOutputDirectory = root,
                StrictMode = true,
                StrictOrder = true
            };

            ConversionBatchResult? result = await viewModel.ConvertKanimBatchAsync(root);

            Assert.NotNull(result);
            Assert.Single(result!.Results);
            Assert.Single(service.BatchRequests);
            var request = Assert.IsType<KanimToScmlRequest>(service.BatchRequests[0]);
            Assert.True(request.StrictMode);
            Assert.True(request.StrictOrder);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task ViewModel_StopsWhenOverwriteIsDeclined()
    {
        string root = Path.Combine(Path.GetTempPath(), "KAnimGuiTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "hero.png"), new byte[] { 1 });
            await File.WriteAllBytesAsync(Path.Combine(root, "hero_anim.bytes"), new byte[] { 2 });
            await File.WriteAllBytesAsync(Path.Combine(root, "hero_build.bytes"), new byte[] { 3 });
            Directory.CreateDirectory(Path.Combine(root, "hero"));

            var service = new FakeConversionService();
            using var viewModel = new ConversionWorkspaceViewModel(
                service,
                new FakeInputFilePreparer(),
                new LocalFileSystemGateway())
            {
                PngPath = Path.Combine(root, "hero.png"),
                AnimPath = Path.Combine(root, "hero_anim.bytes"),
                BuildPath = Path.Combine(root, "hero_build.bytes"),
                KanimOutputDirectory = root,
                ConfirmOverwriteRequested = _ => false
            };

            await viewModel.ConvertKanimCommand.ExecuteAsync(null);

            Assert.Null(service.LastRequest);
            Assert.Contains("已取消", viewModel.KanimStatus);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task ScmlBatch_RejectsDuplicateAndExistingOutputsAndPassesOptions()
    {
        var temp = Directory.CreateTempSubdirectory("KAnimBatch-");
        try
        {
            string first = Path.Combine(temp.FullName, "hero.scml");
            string second = Path.Combine(temp.FullName, "hero_anim.scml");
            File.WriteAllText(first, "");
            File.WriteAllText(second, "");
            var service = new FakeConversionService();
            using var vm = new ConversionWorkspaceViewModel(service, new FakeInputFilePreparer(), new LocalFileSystemGateway())
            {
                ScmlOutputDirectory = temp.FullName,
                Interpolate = true,
                Debone = true,
                ConfirmOverwriteRequested = _ => false
            };
            Assert.Null(await vm.ConvertScmlBatchAsync([first, second]));
            Assert.Empty(service.BatchRequests);
            temp.CreateSubdirectory("hero");
            Assert.Null(await vm.ConvertScmlBatchAsync([second]));
            Assert.Empty(service.BatchRequests);
            vm.ConfirmOverwriteRequested = _ => true;
            await vm.ConvertScmlBatchAsync([second]);
            var request = Assert.IsType<ScmlToKanimRequest>(Assert.Single(service.BatchRequests));
            Assert.True(request.Interpolate);
            Assert.True(request.Debone);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private sealed class FakeConversionService : IConversionService
    {
        public ConversionRequest? LastRequest { get; private set; }
        public List<ConversionRequest> BatchRequests { get; } = [];

        public Task<ConversionExecutionResult> ConvertAsync(
            ConversionRequest request,
            IProgress<OperationEvent>? progress = null,
            CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            progress?.Report(new OperationEvent("test", "转换完成", Stage: "conversion"));
            return Task.FromResult(new ConversionExecutionResult(true, request.OutputDirectory, null, false, false));
        }

        public Task<ConversionBatchResult> ConvertBatchAsync(
            IEnumerable<ConversionRequest> requests,
            IProgress<ConversionBatchProgress>? batchProgress = null,
            IProgress<OperationEvent>? progress = null,
            CancellationToken cancellationToken = default)
        {
            BatchRequests.Clear();
            BatchRequests.AddRange(requests);
            var results = requests
                .Select(request => new ConversionExecutionResult(true, request.OutputDirectory, null, false, false))
                .ToList();
            return Task.FromResult(new ConversionBatchResult(results, false));
        }
    }

    private sealed class FakeInputFilePreparer : IInputFilePreparer
    {
        public Task<string> PrepareBytesAsync(string path, bool allowTxt, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(path);
        }
    }
}
