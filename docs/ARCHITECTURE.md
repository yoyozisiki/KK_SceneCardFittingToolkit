# Scene Card Fitting Toolkit 开发指南

面向 Koikatsu Sunshine 的 CharaStudio 插件，使用 BepInEx、Harmony、.NET Framework 4.6 和 C# 7.3。下文路径相对仓库根，游戏目录为仓库的上级目录。历史变更见 [CHANGELOG](../CHANGELOG.md)。

[批量导出参数与排查](EXPORT.md)涵盖次卡分配、材质检测、编码、ReShade 和 DX12。

## 从哪里开始

| 任务 | 入口与边界 |
| --- | --- |
| 插件启动与配置 | [KKPEHeightLock](../src/Core/KKPEHeightLock.cs) 安装补丁、订阅加载事件、转发每帧回调。[PluginConfig](../src/Core/PluginConfig.cs) 绑定配置并迁移旧快捷键。 |
| 手动操作 | `Game/ScenePlayerModule.*` 浏览场景、播放 Timeline、编辑角色。`SceneReplacer` 管理加载后自动换人和 F11 手动换人。批量换人单独走 `Export/AutoExport.Scene.cs`。 |
| 选卡与参数 | `UI/PanelWindow` 管理批量窗口。`SceneCatalog` 保存场景选择，`CardPool` 管理主卡和次卡。[ExportRequest](../src/Export/ExportRequest.cs) 构建本轮参数。 |
| 批量与预览 | [AutoExport](../src/Export/AutoExport.cs) 每轮新建 ExportSession，向 UI 提供进度、日志和结果。RunBatch 为本轮创建独立的 [ResumeManifest](../src/Export/ResumeManifest.cs)。 |
| 单卡处理 | [AutoExport.Card](../src/Export/AutoExport.Card.cs) 调度协程。[CardContext](../src/Export/Pipeline/CardContext.cs) 保存单卡数据并声明阶段顺序。Aborted 跳过剩余阶段，Result 返回片段路径或预览标记。 |
| 外部插件 | 新增插件反射适配放在 `src/Integrations/<插件>/`，由 [PluginProbe](../src/Integrations/PluginProbe.cs) 检查接口。Timeline 有直接引用。角色保留和身高锁的 Harmony 补丁在 `Compat/`。 |

默认 O / P 通过 `SceneNavigation.Adjacent` 在当前卡所在文件夹内循环，只加载原卡。尚未载入场景时，P 从播放器所选目录的第一张开始，O 从最后一张开始。面板的 ◀ / ▶ 和随机仍包含子目录。

`SceneSaver` 记录完整路径和加载来源。原生面板和 O/P 读卡均跳过工具箱的自动换人、清理和身高锁。只有播放器面板的按钮会执行面板设置的自动操作。预览和导出与 O/P 共用 `ScenePlayerModule.BeginLoad`，随后按本轮设置处理。读卡期间点停止会在进入换人准备前退出。身高锁只针对工具箱实际替换的女角色，预览和导出独立使用 `BodySnap` 管理，换场景或清空时释放。Ctrl+Y 单独备份并覆盖保存。导出期间禁用这三项快捷键。Esc 暂停或继续，录制中暂停会丢弃当前半成品，恢复后使用独立的 `_r2` 等目录重录。

O/P 在切换前暂停旧时间轴。Update 逐条执行排队的切卡指令。KKAPI 报告完成且 Timeline 处理完同一个 XML 节点后才继续。没有轨道通知时兼容旧版等待 22 帧，收到开始通知却没有完成时在 120 帧后清空队列，Studio 仍在加载时不启动另一轮。自动播放设置为 Ignore 时沿用切换前的播放状态。Esc 取消排队，不强停正在执行的协程。播放器选卡取代排队请求，原生读卡、导入、清空场景或开始导出会清除旧指令。覆盖保存和切卡互斥，保存中发生外部读卡会让旧保存失效。

## 单卡时序

[准备阶段](../src/Export/Pipeline/CardPrepareStages.cs) 与 [录制阶段](../src/Export/Pipeline/CardRecordStages.cs) 共用下表顺序。预览只处理第一张，完成第 7 步后退出。

| 顺序 | 阶段 | 关键操作 |
| --- | --- | --- |
| 1 | LoadCardStage | 暂停时间轴，加载场景，等相机稳定，保存景深。 |
| 2 | ReplaceCharactersStage | 按配置限制角色灯，按对象编号换人。换人前关闭 KKPE 自动绑定新动骨。 |
| 3 | ClothesStage | 应用套装、部件状态，恢复体型。 |
| 4 | PoseStage | 换人后定位到开头，播放三帧再暂停，解除衣服动骨对外部碰撞体的引用。 |
| 5 | SkirtColliderStage | 按配置调整角色指定骨骼上的碰撞体半径。 |
| 6 | SceneCleanupStage | 按选项清理道具、关闭 Bloom、限制角色灯、处理透明度，静音被隐藏道具的显隐轨道。 |
| 7 | SkinStage | 应用全局皮肤并补写，等待物理稳定，恢复景深，刷新 BP 目标，处理鞋袜腿片与腰饰，再检查皮肤亮度。预览省略物理等待。 |
| 8 | TimingStage | 读取 Timeline 时长，应用时长下限与头尾补时，配置 VideoExport。 |
| 9 | CaptureStage | 开录前设置黑场，按已采帧数推进淡入淡出，短卡循环，结束后恢复界面。 |
| 10 | FinalizeStage | 检查 MP4 结构和大小稳定性，移动成片并清理中间帧。 |

## 修改时需要保留的行为

- [解码器修正](../src/Integrations/BetterPenetration/SceneUncensorFix.cs) 使用工具箱发起的一次性场景路径，在 SceneInfo.Load 完成后、Studio 构建角色前处理内存中的 Uncensor Selector v2 数据。原生读卡入口清除待处理路径。NodesConstraints 的 childObjectIndex 依全部对象的 dicKey 排序，必须包含文件夹和嵌套对象。用原始 #33、#34、#34 Ver.2 验证，再原生重载同一文件检查隔离。

- [女体兼容](../src/Integrations/BetterPenetration/SceneUncensorFix.cs) 按场景对象索引找出 `cf_J_Vagina_root` 指向 `k_f_dan_entry` 的女角色，包括可由时间轴启用的约束。缺失的已知型号仅在本机有兼容模型时替换。换人时先记录当前控制器和原始约束，模型重建前为未指定型号的女卡沿用场景 BP 型号。在首次应用姿态前将原约束关联到唯一的新目标骨，保留 Timeline 用来控制开关的对象引用。回归时检查 2023_0524_1805 第 0 秒开启、第 3 秒关闭、回到开头重新开启。
- [BP 换人定位](../src/Integrations/BetterPenetration/BpAutoTarget.Pair.cs) 中的 RepairPair 只在预览或导出成功替换唯一女角色后运行。H Anim#63 的男角色启用了第一种自动定位模式，入口与终点却共用 `dane`。若缺少目标骨，且角色指定的旧 `bp.sac_*` 模型不存在或未指定模型，当前场景可使用已安装的 `BP.innie`。等 BP 重建完成并确认两个新约束都指向替换角色后，才清除旧的两条定位。原生加载不走此流程。回归时检查换人后入口和终点分别跟随 `cf_J_Vagina_root` 与 `cf_j_waist01`，重新原生读卡后两者仍跟随 `dane`。
- [SkinMaterialCache](../src/Export/SkinMaterialCache.cs) 将模板卡的 MaterialEditor 编辑缓存到游戏的 `BepInEx/config/SkinCache/`。读取模板和应用皮肤时使用 `sharedMaterials`，保留角色的 `customMatBody` 引用。首次应用和补写都不重载角色。缓存第 14 版区分未指定渲染队列和显式指定 0。回归时在 Yuiri 第 5 套服装上切换上衣状态，确认换肤后身体材质的 `_alpha_a / _alpha_b` 随穿着、半脱、脱下和穿回依次变为 `1/1、0/1、0/0、1/1`。
- [HideRules](../src/Core/HideRules.cs) 读取 `BepInEx/config/kk_scenecardfittingtoolkit_hide_rules.ini`。道具只隐藏，保留场景对象。スフィア(通常) 和 スフィア(影) 分别按完整节点名匹配去码和辅助球规则。排查误判查看同目录的 `kk_scenecardfittingtoolkit_hide.log`。
- LateUpdate 执行时间轴暂停控制、身体锁定和外部命令轮询。OnGUI 先绘制淡入淡出黑场，再判断是否隐藏插件界面。ReShade 预设由插件只读检查。

## 续导与内存监控

1. [外部通道](../src/Export/AutoExport.External.cs) 在游戏的 `BepInEx/config/` 交换 `kk_export_queue.txt`、`kk_export_status.json` 和 `kk_export_command.txt`。
2. [export_watch.py](../watch/export_watch.py) 负责监控内存、快照和重启。收到 memory_low 后，插件在卡间停下并保留分段。重启须等待旧进程退出，清除继承的 DOORSTOP_、BEPINEX_ 和 MONO_ 环境变量。
3. 每批在 `segments_时间戳/` 写入 `_done.tsv`，每行记录场景名、MP4 路径和首张次卡。旧版两列清单仍可读，但无法还原旧片段的次卡计数。续导优先按序号与名字匹配，再按名字回退。不同目录下的同名卡需要复核。已录但未重新勾选的片段按原序号补到前面。
4. 续导与定稿检查 MP4 的 moov、mdat 和视频样本编码。合并优先使用 FFmpeg 流复制，失败后按所选编码重试。只在合并成功且关闭保留分段时清理本批分段。

## 构建与验证

在仓库根执行下列命令。脚本优先选择本机固定 SDK，系统 PATH 中的 dotnet 可能只有运行时。

```powershell
.\build.ps1 -SkipDeploy
.\build.ps1
```

第一条只编译。第二条由项目文件部署插件和 watch，再校验 bin、游戏插件目录与 output 的 DLL 哈希。PowerShell 5.1 脚本保留 UTF-8 BOM。插件备份放在 BepInEx/plugins 之外，防止递归加载。版本号由维护者修改。

- 编译基线有 VRGIN_OpenXR 与 KKS_CharaStudioVR 的三条框架版本警告。test 目录不参与插件编译。
- 修改协程后核对 yield 顺序。游戏内用含隐藏角色、表情和换装的场景预览，确认父文件夹、口型、景深和服装保持预期。
- 录制短卡和长卡，对照日志目标帧数与实际帧数。暂停重录、重启续导、合并失败保留分段分别验证。
