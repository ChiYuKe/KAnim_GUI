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

## 查找角色素材与动作

服务在初始化时建议客户端先搜索再制作。具体工具调用由客户端决定。

1. `search_workspace_assets` 在 Workspace/Input 搜索 PNG 和 SCML，在 Output/SCML 搜索已保存的工程。返回的 `path` 可用于 `import_sprite` 或 `open_animation_project`。
2. `search_local_assets` 只读查询本机游戏目录，无需运行游戏。自动发现失败时，将环境变量 `KANIM_ONI_INSTALL` 指向游戏安装目录并重启服务。首次按动作搜索时会建立索引。更新游戏后传 `refresh:true`。
3. 用 `{"query":"复制人走路","type":"KAnim"}` 搜索中文关键词。多个条件取交集。无精确匹配时去掉动作词重试。`duplicant` 是按名称和部件推断的候选标记。列表使用 `offset` 和 `limit`（1–100）分页。
4. 用返回的 `assetId` 调用 `get_asset_details` 查看尺寸与统计，`list_sprite_symbols` 查看部件和外部依赖，`inspect_animation` 查看动作、帧数和帧率。
5. `get_animation_frame` 传 `assetId`、`animation`、`frame` 获取图层顺序、透明度和原始变换矩阵。`get_layer_trajectory` 传 `assetId`、`animation`、`layer`（名称或哈希字符串），用 `offset`、`limit` 按帧读轨迹。

本地游戏目录工具提供参考数据。制作时使用工作空间里自己的图片和 Studio 工程。缺少的部件需另行提供。

## 在同一动作中插入两个模板角色

| 工具 | 参数示例 |
| --- | --- |
| `create_animation_project` | `{"name":"两人待机","animation":"idle","frames":75,"fps":25}` |
| `insert_template_actor` | `{"template":"复制人基础模板","motion":"anim_idles_default\u007cidle_default","actorId":"A","x":-48}` |
| `insert_template_actor` | `{"template":"复制人基础模板","motion":"idles_default__idle_default","actorId":"B","x":48,"mirrored":true,"mode":"editable","referenceFrame":0}` |
| `inspect_actor_pose` | `{"frames":[0,14,17,34,55,59,74],"actorId":"B","layers":["B.snapto_hair_0","B.snapto_headshape_0"]}` |
| `preview_animation_strip` | `{"frames":[0,14,17],"actorId":"B","cameraX":48,"cameraY":-90,"cameraSize":220,"size":256,"checkerboard":true,"showAnchors":true,"overlayTemplate":true}` |
| `set_actor_transform` | `{"actorId":"B","x":60,"scale":95,"mirrored":false}` |
| `set_actor_delta` | `{"layer":"B.hand_paint_0","startFrame":14,"endFrame":17,"dy":-4,"angle":10}` |

插入会保留当前动作的帧率与长度。原动作循环时按时间循环采样，否则保持末帧。`referenceFrame` 是源动作的参考帧。`layers` 返回原层名与实例名、参考帧姿态及层序，`missing` 表示缺失素材，`markers` 是原始定位点。角色 ID 在动作内唯一，新角色整组放在前景。`playback` 和 `editable` 均保留原始矩阵及模板轨迹。Studio 按现有的均匀缩放模型渲染。模板只给出绝对姿态时，`unbound` 列出独立轨迹，需明确指定关节。`editable` 下用 `set_actor_delta` 从原轨迹重算未改绑层的区间姿态，重复设置同一增量不会累加。

高级模式选中图层后，使用“校准挂点”在原图上拖动定位。坐标以 PNG 中心为原点，向右、向下为正，单位为原图像素。也可以用以下工具读写同一份标注。

| 工具 | 参数示例 |
| --- | --- |
| `get_sprite_anchors` | `{"layers":["B.snapto_hair_0","新发型"]}` |
| `set_sprite_anchors` | `{"edits":[{"layer":"新发型","anchors":[{"name":"snapto_hair","x":0,"y":12,"source":"manual"}]}]}` |
| `set_actor_appearance` | `{"actorId":"B","appearance":[{"layer":"B.snapto_hair_0","sprite":"新发型","mount":"snapto_hair"}]}` |
| `set_layer_parent` | `{"layer":"hand","parent":"forearm","parentAnchor":"wrist","mountAnchor":"mount","keepWorldTransform":true}` |
| `validate_actor_connections` | `{"pairs":[{"parentLayer":"forearm","parentAnchor":"wrist","childLayer":"hand","mountAnchor":"mount","startFrame":14,"endFrame":17,"tolerance":1}]}` |

示例中的新发型需先导入并实测安装点。校准表含版本、素材 SHA-256、原图尺寸、来源及坐标约定，跨工程写入时带 `assetId` 可校验 PNG。`set_sprite_anchors` 替换所选图层或素材的整组挂点。`set_layer_parent` 默认保留局部键，配对后局部位置为相对挂点的偏移，设为零即可重合。`keepWorldTransform` 会反解每帧局部键，保留已有偏移。

`inspect_actor_pose` 的 `matrix` 顺序是 `[a,b,c,d,tx,ty]`，`reference.originalMatrix` 是模板原始 `[M00,M01,M02,M10,M11,M12]`。`preview_animation_strip` 可用 `hideLayers` 临时排除特效，`crops` 返回各格的世界坐标范围。连接检查按父角色缩放归一化，分开报告未校准、不可见和超差。`validate_animation` 只报告工程结构与循环问题，视觉验收仍需检查接缝、遮挡与接触。

## 角色关节与批量编辑

导入图片并创建 `body`、`arm` 图层后，可在同一动作中按顺序调用以下工具。

| 工具 | 参数示例 |
| --- | --- |
| `create_character_rig` | `{"bindings":[{"layer":"arm","parent":"body","pivotY":-16}]}` |
| `set_layer_parent` | `{"layer":"arm","parent":"body"}` |
| `set_layer_pivot` | `{"layer":"arm","pivotX":0,"pivotY":-16}` |
| `batch_set_keyframes` | `{"edits":[{"layer":"arm","frame":0,"x":20,"angle":0},{"layer":"arm","frame":12,"angle":-70},{"layer":"arm","frame":24,"angle":0}]}` |
| `validate_animation` | `{}` |
| `preview_animation_strip` | `{"startFrame":0,"endFrame":24,"count":6,"size":128}` |

轴心使用相对图片中心的像素偏移，右下为正。子层相对父层中心定位，继承旋转、缩放和透明度。解除绑定传 `parent:null`，局部坐标保留。保存时写出世界坐标，同时保留 Studio 局部关键帧和关节信息。批量编辑按顺序执行 1–1000 项，失败不提交，成功可一次撤销。校验工具报告空动作、无效图片、不可见图层与循环跳变。连续预览返回单行 PNG 和实际帧号，最多 16 帧，每格 32–256 像素。

## 制作动画

每个标准输入输出会话保留一份内存草稿。请在断开前保存。独立服务默认以程序目录为基准，
可用 `KANIM_MCP_HOME` 指定基准目录。允许的路径需包含其下的 `Workspace/Output` 和输入图片目录。
Studio 内置服务使用自身的 `Workspace/Input` 和 `Workspace/Output`。动画制作不需要游戏资源桥。

按顺序调用下表中的工具。参数直接作为 `tools/call` 的 `arguments`，将示例图片路径换成本机 PNG。

| 工具 | 参数示例 | 作用 |
| --- | --- | --- |
| `create_animation_project` | `{"name":"fan","animation":"idle","fps":24,"frames":48}` | 新建 2 秒工程 |
| `list_animation_templates` | `{}` | 获取四类 Studio 模板和默认动作 |
| `list_template_animations` | `{"template":"复制人基础模板","query":"挥手","limit":20}` | 分页查询模板动作、标签、帧数和帧率 |
| `create_animation_project_from_template` | `{"name":"小人","template":"复制人基础模板","animations":["anim_loco_walk|floor_floor_1_0_loop"]}` | 按默认或指定动作创建模板工程 |
| `import_sprite` | `{"pngPath":"D:\\Studio\\Workspace\\Input\\fan_0.png"}` | 将 PNG 加入素材库 |
| `add_animation_layer` | `{"sprite":"fan_0","index":0,"fromFrame":0}` | 添加图层，0 为顶层，可延迟出场 |
| `remove_animation_layer` | `{"layer":"fan_0"}` | 删除图层并同步逐帧层序 |
| `set_layer_visibility` | `{"layer":"fan_0","hidden":true}` | 隐藏或显示整个动作中的图层 |
| `move_animation_layer` | `{"layer":"fan_0","frame":12,"slot":0}` | 从指定帧调整图层顺序 |
| `set_keyframe` | `{"layer":"fan_0","frame":24,"angle":180}` | 第 24 帧顺时针旋转半圈 |
| `set_transform` | `{"layer":"fan_0","frame":47,"angle":352.5}` | 更新或新增关键帧，未指定值沿用当前姿态 |
| `set_interpolation` | `{"layer":"fan_0","frame":0,"interpolation":"linear"}` | 到下一个关键帧使用 linear、instant 或 smooth |
| `delete_keyframe` | `{"layer":"fan_0","frame":24}` | 删除指定帧的关键帧 |
| `set_animation_timing` | `{"fps":24,"frames":48,"looping":true}` | 末关键帧后保持姿态至重播，KAnim 播放循环由游戏控制 |
| `get_animation_project` | `{"includeKeys":true}` | 查看会话快照和全部关键帧 |
| `preview_animation` | `{"frame":12,"size":512}` | 返回单帧透明 PNG 的 Base64 |
| `save_animation_project` | `{}` | 在 Output/SCML 保存独立副本，返回 scmlPath |
| `export_animation` | `{}` | 保存新快照并插值编译，在 Output/KAnim 的独立子目录生成三件套 |

`create_animation` 使用 `{"name":"run","frames":24,"fps":24}` 增加空动作。后续操作通过
`animation` 指定动作名，默认使用首个动作。每个动作需要至少一个图层才能编译。帧号从 0 开始，
`x` 向右、`y` 向下，`scale`、`opacity` 使用百分比。`undo_animation` 撤销最近一次编辑，
最多保留 32 步，磁盘上的副本会保留。

模板工程可以直接用于制作，也可以传 `referenceOnly:true` 只导入模板图集作为参考素材，
随后用 `get_animation_project` 查看素材名，再用 `add_animation_layer` 和关键帧工具制作原创动作。

`open_animation_project` 传 `scmlPath` 打开 Studio 原生工程副本。新建或打开前请先保存，
明确放弃未保存的会话改动时才传 `replace:true`。普通 Spriter 工程仍可使用 `scml_to_kanim`。

### 实时编辑

使用同一安装目录的 `KAnimStudio.exe --mcp-server` 或设置页提供的中继配置。
在高级模式保存手动修改，开启「文件 → 允许 MCP 实时编辑」。已有工程调用
`open_animation_project` 并传 `{"live":true}`，空白窗口调用 `create_animation_project`
并传 `{"name":"fan","live":true}`。随后使用相同的编辑工具。手动修改导致快照冲突时，
先在 Studio 保存并重新连接。MCP 保存副本不会覆盖当前工程，在编辑器内保存可更新原工程。

## 资源搜索、预览与导出

`list_oni_resources` 的 `arguments` 示例

```json
{"request":{"query":"water","type":"Sprite","includeOffline":true,"limit":20,"offset":0}}
```

`query` 匹配名称、ID 或 Bundle。`type` 支持 `KAnim`、`Sprite`、`all`。
`limit` 默认 50，限制在 1–500。`totalMatches` 是全部匹配数。保持筛选条件不变，
将 `nextOffset` 传给下一次的 `offset`，为空或缺失时结束。每次调用重新读取游戏快照。

`preview_oni_resource` 的 `arguments` 示例，实际调用时替换为搜索结果中的值

```json
{"reference":{"id":"example-id","type":"Sprite","source":"Offline"}}
```

`export_oni_resource` 使用同样的 `reference`，可在同级传入 `outputDirectory`。
至少提供 `name` 或 `id`，两者同时传入时必须同时匹配。`source` 可精确指定
`Loaded`、`Offline` 或 `Runtime`。指定 `Offline` 时无需再传 `includeOffline`。
未指定来源时，默认排除离线资源。资源不唯一、参数错误或桥接失败时，检查
`succeeded` 和 `errorMessage`。

## 文件访问限制

设置 `KANIM_MCP_ALLOWED_ROOTS` 可以限制 MCP 允许读取和写入的目录。例如：

```powershell
$env:KANIM_MCP_ALLOWED_ROOTS = 'C:\Users\Administrator\Documents;C:\Users\Administrator\Desktop'
```

配置后，输入文件和输出目录都必须位于这些目录内；磁盘根目录永远不能作为
输出目录。

## 冒烟检查

初始化后调用 `tools/list` 应看到 36 个工具。构建 Release 后在解决方案目录执行
`node KAnimGui.Tests/animation-mcp.mjs`，可用临时工作空间验证制作、撤销、预览、重开及导出。
