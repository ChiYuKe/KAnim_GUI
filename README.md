# KAnim Studio

KAnim Studio（KAnim GUI）是一款面向 Oxygen Not Included Mod 制作的 Windows 动画资源工作台，集 KAnim/SCML 双向转换、批量处理、结构诊断、动画预览、颜色调整和 ONI 资源桥于一体。

[![CI](https://github.com/ChiYuKe/KAnim_GUI/actions/workflows/ci.yml/badge.svg)](https://github.com/ChiYuKe/KAnim_GUI/actions/workflows/ci.yml)
[![Windows](https://img.shields.io/badge/platform-Windows-0078D4?logo=windows11&logoColor=white)](https://github.com/ChiYuKe/KAnim_GUI/releases/latest)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/download/dotnet/8.0)

转换本地文件无需安装游戏本体或外部转换程序。新版 KAnim Studio 2.0、原有 WPF 桌面端和 MCP 共用转换内核。以下界面截图及预览、调色功能说明以 WPF 版为准。

> [下载最新版本](https://github.com/ChiYuKe/KAnim_GUI/releases/latest) · [查看构建状态](https://github.com/ChiYuKe/KAnim_GUI/actions)

## 项目导航

| 入口 | 内容 |
| --- | --- |
| [Studio 2.0 使用与构建指南](Studio/README.md) | 新版 Windows 桌面端，包含 [ONI 资源库](Studio/README.md#oni-资源库)、动画预览和 SCML 编辑器 |
| [Studio 前端](Studio/ui/src/) · [桌面宿主](Studio/) | React 界面、Canvas 预览与 WebView2 宿主 |
| [原版解决方案](KAnimGui.sln) | WPF 桌面端与共享项目。Studio 2.0 需单独构建 |
| [Studio 测试](Studio.Tests/) · [原版及共享模块测试](KAnimGui.Tests/) | 两套测试分别运行，仅读取解决方案不会运行 Studio 测试 |

## 界面预览

### 转换工作台

集中完成文件导入、输出设置、批量转换、进度查看和覆盖保护。

![KAnim Studio 转换工作台](docs/images/conversion-workspace.png)

### KAnim 预览器

浏览 Build、Symbol、Frame、Animation 和 Element 结构，并实时播放、定位和检查动画元素。

![KAnim Studio KAnim 预览器](docs/images/preview-workspace.png)

### 颜色调整

按“颜色 → 效果 → 应用范围”三步调整预览颜色，可控制混合模式、强度以及当前帧、动画序列或整个预览的作用范围。

![KAnim Studio 颜色调整面板](docs/images/color-adjustment.png)

## 功能

- **双向转换**：`.png` + `_anim.bytes` + `_build.bytes` 转 Spriter `.scml`，也可将 `.scml` 转回 ONI 可用的 KAnim 资源
- **批量工作流**：自动配对同名资源组，显示实时进度，输出前确认覆盖，并为失败任务生成汇总报告
- **拖放导入**：可直接把 KAnim 或 SCML 文件拖进工作台，减少重复选择文件
- **KAnim 预览器**：浏览 Build、Symbol、Frame、Animation、Element 结构，播放动画并检查元素属性
- **预览编辑与导出**：支持元素高亮、原点/包围盒、颜色混合、PNG/GIF 导出，以及保存修改后的完整 KAnim 包
- **结构诊断**：检查引用、计数、UV、颜色和矩阵异常，并生成便于定位问题的报告
- **内置转换内核**：支持多页图集读取、SCML 多文件夹、曲线插值、独立支点和骨骼变换合并
- **ONI 资源桥**：连接本机 ONI Mod，搜索、预览并导出游戏当前加载的 KAnim/Sprite 资源
- **日志与设置持久化**：记录转换命令和错误信息，常用路径、主题、导出和通知选项自动保存
- **`.txt` 兼容**：可选将 `_anim.txt` / `_build.txt` 自动复制为 `.bytes`

## 依赖

单项和批量转换均在本进程中执行。SCML 支持单个 entity 下的多个 folder，贴图必须是工程目录或其子目录中的 PNG。旧工程中共用编号的透明占位图会按时间轴名称匹配，无法确认符号时会报错。

GIF 动画导出内置 FFmpeg 8.1.2，并使用 `palettegen` / `paletteuse` 和可选缩放算法（Lanczos、Bicubic、Spline、Nearest）改善颜色、抖动和边缘质量。播放速度、输出尺寸、缩放算法、输出目录和完成通知选项会持久化到 `%LocalAppData%/KAnimGui/settings.json`。应用设置不再依赖 `KAnimGui.dll.config`；首次启动会自动迁移旧 `user.config` 中的已知选项，因此旧配置文件损坏也不会阻止程序启动。FFmpeg 压缩包会随发布包复制到 `Resources/ffmpeg`，首次导出时解压到当前用户的 KAnimGui 工具缓存；导出的临时 PNG 和调色板会在完成后自动删除。FFmpeg 的许可证见 `KAnimGui/Resources/ffmpeg/LICENSE-FFMPEG.txt`。

## 字体许可

界面内置 HarmonyOS Sans SC（Regular/Bold）字体，字体版权归 Huawei Device Co., Ltd. 所有。字体随程序资源发布，完整许可协议见 `KAnimGui/Fonts/HarmonyOS_Sans_SC/LICENSE.txt`。

## 架构与扩展

项目按依赖方向分为四层：

- `KAnimGui.Core`：不依赖 WPF、HTTP 或用户目录的 KAnim 数据模型、二进制读写、解析规则与预览基础能力
- `KAnimGui.Application`：转换与资源桥的请求/结果类型和接口
- `KAnimGui.Infrastructure`：HTTP、文件导出、缩略图缓存、JSON 状态和 `.txt` 输入准备
- `KAnimGui`：WPF 视图、ViewModel、窗口导航和渲染互操作；主工作台由 `MainWindowController` 协调转换、拖放和导航，预览器的加载、树模型、播放协调、参数检查、渲染缓存、文件选择与 PNG 操作分别由 Presentation 服务承载

Core 的二进制编解码器只接收 `Stream`，纹理以 `KAnimTextureData`（PNG 字节 + 尺寸）跨层传递；`BitmapImage` 只在 WPF 外层适配，避免纯业务层被 UI 类型污染。

应用启动时由 `App` 统一组装依赖。扩展新的转换器或资源类型时，先在 Application 增加强类型请求和接口，再在 Infrastructure 提供实现，最后在 ViewModel 注册命令；窗口和 ViewModel 通过文件系统/外部启动器网关访问本机资源，不直接依赖 `HttpClient`、`File` 或 `Process`。资源桥状态只保存导出布局，保存在 `%LOCALAPPDATA%\KAnimGui\ResourceBridgeState.json`；在线缩略图缓存在 `%LOCALAPPDATA%\KAnimGui\Cache\ResourceBridge`。

当动画引用当前 Build 不包含的外部符号或帧时，普通模式使用前一帧或透明 1×1 占位图，严格模式中止该项并报告原因。

## 兼容性说明

本项目是面向 Oxygen Not Included KAnim 资源格式的独立辅助工具，不包含、分发或替换游戏本体源码与素材。项目中的格式解析和预览逻辑用于资源兼容与 Mod 制作辅助；Oxygen Not Included、Klei 以及相关名称和素材权利归其各自所有者所有。

## 下载与运行

1. 从 Release 下载 `KAnimGui-win-x64.zip`
2. 解压到任意目录
3. 运行 `KAnimGui.exe`

发布包为 `win-x64` 自包含版本，通常不需要额外安装 .NET Runtime。

## 使用

### KAnim -> SCML

准备同一套资源：

```text
example.png
example_anim.bytes
example_build.bytes
```

在 `KAnim -> SCML` 页签中选择或拖入三个文件，选择输出目录后点击 `开始转换`。

常用选项：

- `严格模式`：出现结构警告或错误时拒绝导出该项
- `按帧号排序`：按符号名及数值帧号分配图片编号，保持动画图层顺序
- `批量转换`：选择包含多组 KAnim 文件的文件夹，程序会按基础文件名自动配对

### SCML -> KAnim

在 `SCML -> KAnim` 页签中选择 `.scml` 文件和输出目录，然后点击 `开始转换`。

常用选项：

- `启用插值`：按主线与时间轴曲线采样，优先使用工程的 `interval`，缺省时每 33 毫秒采样一次（约 30.30 FPS）
- `去骨骼`：把父骨骼的变换和透明度合并到图片帧
- `批量转换`：一次选择多个 `.scml` 文件逐个转换

## 预览器

点击左侧导航中的“预览”即可进入 KAnim 预览器。可以直接拖入完整资源包，也可以通过“文件 → 打开”选择文件。预览器支持：

- 打开 `.png`、`_anim.bytes`、`_build.bytes`
- 查看 Build、Symbol、Frame、Animation、Element 树
- 搜索 symbol / animation
- 播放、暂停、上一帧、下一帧
- 帧滑条快速跳转
- 属性、帧列表、元素列表页签
- 元素高亮
- 原点和包围盒叠加显示
- 鼠标滚轮缩放、左键拖动平移、双击恢复视图
- 导出或替换选中的 Symbol/Frame 图片
- 使用“颜色调整”按颜色、混合效果和应用范围修改当前预览
- 将当前修改后的完整 KAnim 包保存回 PNG、`_build.bytes` 和 `_anim.bytes`
- 诊断当前 KAnim 包并生成结构报告

## ONI 资源桥

如果安装并启用了 `ONIResourceBridge` 模组，游戏启动后会在本机 `127.0.0.1` 开放资源桥端口。点击 KAnimGUI 顶部的资源桥按钮，可以查看游戏当前已加载的 KAnim/Sprite 资源、搜索名称或 Bundle，并在线加载缩略图；选中资源后可直接导出 PNG、`_anim.bytes` 和 `_build.bytes`，也可以批量导出当前筛选结果。

资源桥窗口只保留“筛选 → 缩略图预览 → 导出”主流程，不再维护收藏、标签或导入工作区状态。导出支持“按资源分目录”和“按文件类型分组”两种布局，并在底部显示批量进度、成功/失败数量和失败报告位置。

KAnim 资源行的操作按钮会显示为“预览”：点击后会把在线 KAnim 临时写入本地缓存，并自动打开 KAnim 预览器播放动画；不会把预览文件写入正式导出目录。Sprite 资源仍直接提供“导出”。

资源桥只绑定本机地址，不对局域网或公网开放。默认端口为 `17871`，被占用时会尝试到 `17890`，实际端口状态会写入 `%LOCALAPPDATA%\KAnimGui\ONIResourceBridge.json`。

## 日志

WPF 转换日志会显示在界面中，并自动写入本地 log 文件，包含转换进度、导出路径及错误信息。

如果转换失败，优先查看日志中的：

- 工程引用的图片与时间轴是否存在
- 输入文件是否配对
- 输出目录是否可写
- 内核报告的结构诊断或校验错误

## 常见问题

### 批量转换找不到文件组

批量 KAnim 转 SCML 只扫描所选文件夹的顶层目录，并要求基础文件名一致：

```text
name.png
name_anim.bytes
name_build.bytes
```

### `.txt` 文件能不能转

可以。在设置中启用 `.txt` 转 `.bytes` 后，程序会把 `_anim.txt` / `_build.txt` 复制成对应 `.bytes` 再执行转换。

### 预览器播放卡顿

预览器会缓存动画帧，播放时尽量使用缓存画面。辅助显示如包围盒、元素高亮主要用于暂停检查，播放时会避免每帧重绘检查层。

## 开发

环境：

- Windows
- .NET 8 SDK
- WPF

构建：

```powershell
dotnet build KAnimGui.sln --no-restore
```

运行测试：

```powershell
dotnet test KAnimGui.sln --configuration Release --no-restore
```

采集并校验 Core/Application 行覆盖率（门槛 80%）：

```powershell
$out = Join-Path $env:TEMP "kanimgui-coverage"
dotnet test KAnimGui.sln -c Release --no-build --no-restore --settings coverage.runsettings --collect:"XPlat Code Coverage" --results-directory $out
$report = Get-ChildItem $out -Recurse -Filter coverage.cobertura.xml | Select-Object -First 1
./check-coverage.ps1 -CoverageFile $report.FullName
```

CI 在 Windows 上测试解决方案。Build 工作流另行构建前端、运行 Studio.Tests，并分别上传 `KAnimGui-win-x64` 和 `KAnimStudio-win-x64`。新版 Studio 需要 WebView2 Runtime。

发布 win-x64 自包含包：

```powershell
dotnet publish KAnimGui/KAnimGui.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o artifacts/KAnimGui-win-x64
```

## 清理本地构建缓存

在仓库根目录运行以下命令，先预览，再执行清理。

```powershell
./scripts/clean.ps1 -WhatIf
./scripts/clean.ps1
```

脚本清理各项目的 `obj` 中间产物、已知的旧嵌套构建副本，以及 Studio 前端的 `.check-*` 验证副本。下次构建会重新生成中间产物。清理后首次构建或测试应省略 `--no-restore`，让 .NET 自动恢复依赖。

清理时保留 `bin` 下的程序和工作区、根目录的 `artifacts` 发布包与验证资料、设计稿、Visual Studio 用户设置、前端依赖和 `ui/dist`。执行前应等待正在进行的构建和测试结束。若目标包含 Git 跟踪文件，脚本会停止清理。

## 致谢

- [skairunner/kanimal-SE](https://github.com/skairunner/kanimal-SE)：早期转换流程与格式兼容参考
- [romen-h/kanim-explorer](https://github.com/romen-h/kanim-explorer)：KAnim 预览和结构检查方向的参考
