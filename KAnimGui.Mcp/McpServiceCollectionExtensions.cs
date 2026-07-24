using KAnimGui.Application.Conversion;
using KAnimGui.Application.Platform;
using KAnimGui.Application.ResourceBridge;
using KAnimGui.Infrastructure.Conversion;
using KAnimGui.Infrastructure.Platform;
using KAnimGui.Infrastructure.ResourceBridge;
using KAnimGui.Presentation.Conversion;
using KAnimGui.Presentation.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace KAnimGui.Mcp;

internal static class McpServiceCollectionExtensions
{
    public static IServiceCollection AddKanimServices(this IServiceCollection services)
    {
        services.AddSingleton<IApplicationPathProvider, LocalApplicationPathProvider>();
        services.AddSingleton<IFileSystemGateway, LocalFileSystemGateway>();
        services.AddSingleton<IExternalLauncher, ShellExternalLauncher>();
        services.AddSingleton<HttpClient>();
        services.AddSingleton<IResourceBridgeClient, OniResourceBridgeHttpClient>();
        services.AddSingleton<IResourceBridgeStateStore, JsonResourceBridgeStateStore>();
        services.AddSingleton<IResourceBridgeExportService, FileResourceBridgeExportService>();
        services.AddSingleton<IThumbnailCache, FileThumbnailCache>();
        services.AddSingleton<IProcessRunner, CliProcessRunnerService>();
        services.AddSingleton<IKsePathSettings, PropertiesKsePathSettings>();
        services.AddSingleton<IKseExecutableLocator, KseExecutableLocator>();
        services.AddSingleton<IConversionService, LegacyConversionServiceAdapter>();
        return services;
    }
}
