# MCP 使用说明

## 启动

在解决方案根目录执行：

```powershell
dotnet run --project .\KAnimGui.Mcp\KAnimGui.Mcp.csproj --no-build
```

MCP 使用标准输入输出传输：标准输出只包含 JSON-RPC，诊断日志写入标准错误。
客户端可以直接使用 `mcp-server.example.json` 的配置结构。

## 工具

| 工具 | 用途 |
| --- | --- |
| `kanim_to_scml` | PNG、`_anim.bytes`、`_build.bytes` 转 SCML |
| `scml_to_kanim` | SCML 转 PNG、`_anim.bytes`、`_build.bytes` |
| `list_oni_resources` | 搜索本机 ONI 资源桥资源 |
| `preview_oni_resource` | 获取资源 PNG Base64 预览 |
| `export_oni_resource` | 导出资源到本地目录 |

转换和导出工具会写入文件，客户端应在调用前向用户说明目标目录。查询和预览
工具声明为只读。

## 文件访问限制

设置 `KANIM_MCP_ALLOWED_ROOTS` 可以限制 MCP 允许读取和写入的目录。例如：

```powershell
$env:KANIM_MCP_ALLOWED_ROOTS = 'C:\Users\Administrator\Documents;C:\Users\Administrator\Desktop'
```

配置后，输入文件和输出目录都必须位于这些目录内；磁盘根目录永远不能作为
输出目录。

## 冒烟检查

初始化后调用 `tools/list` 应看到五个工具。服务端启动不需要 WPF 主窗口，适合
由支持 MCP 的桌面客户端作为子进程启动。
