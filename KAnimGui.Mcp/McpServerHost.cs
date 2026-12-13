using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KAnimGui.Mcp;

internal static class McpServerHost
{
    public static IHost Build(string[] args, Action<IServiceCollection>? configureServices = null)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

        builder.Services
            .AddKanimServices()
            .AddMcpServer(options => options.ServerInstructions =
                "制作角色动画时，先用 search_workspace_assets 查看用户素材和工程，再用 search_local_assets 搜索本地目录。" +
                "若动作无匹配，去掉动作词重查并说明没有精确命中。可用已有部件自行设计原创关键帧。" +
                "用 inspect_animation、list_sprite_symbols、get_animation_frame 和 get_layer_trajectory 核对动作、部件与姿态。" +
                "目录结果是参考信息。使用用户提供的 PNG 或 Studio 工程制作，素材不足时说明缺失部件。" +
                "模板角色优先用 insert_template_actor 插入，inspect_actor_pose 核对实际姿态，set_sprite_anchors 校准挂点，validate_actor_connections 检查连接。" +
                "用 create_character_rig 设置父子关系与关节，batch_set_keyframes 批量编辑。" +
                "完成后用 validate_animation、preview_animation_strip 检查，再按用户要求保存或导出。")
            .WithStdioServerTransport()
            .WithToolsFromAssembly(typeof(McpServerHost).Assembly);

        configureServices?.Invoke(builder.Services);
        return builder.Build();
    }
}
