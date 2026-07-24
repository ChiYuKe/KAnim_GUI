using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KAnimGui.Mcp;

internal static class McpServerHost
{
    public static IHost Build(string[] args)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

        builder.Services
            .AddKanimServices()
            .AddMcpServer()
            .WithStdioServerTransport()
            .WithToolsFromAssembly(typeof(McpServerHost).Assembly);

        return builder.Build();
    }
}
