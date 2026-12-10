# 工程架构说明

`KK_SceneCardFittingToolkit` 是 Koikatsu Sunshine **CharaStudio** 的 BepInEx 插件（net46 / C# 7.3，进程内注入）。
它做两件事：

1. **场景卡套档**：加载场景卡后按性别把角色换成指定的角色卡，保留体型/乳量/身高/服装；
2. **批量导出**：逐张加载场景卡 → 换人换装 → 逐帧驱动 Timeline → 录成 mp4，可合并、可续导。

---

## 1. 分层架构

```
┌──────────────────────────────────────────────────────────────────────────┐
│ 表现层 UI        ConfigPanel / AutoExportPanel / TileGrid / SceneGrid …  │  IMGUI，只读后端
├──────────────────────────────────────────────────────────────────────────┤
│ 入口层 Core      KKPEHeightLockPlugin（生命周期）+ Cfg（配置）+ L10n     │  只做接线
├──────────────────────────────────────────────────────────────────────────┤
│ 应用层 Export    AutoExport（协调器）· Pipeline 阶段链 · ExportSession   │  编排 + 单轮状态
├──────────────────────────────────────────────────────────────────────────┤
│ 领域层 Game      SceneReplacer · SceneTools · SceneSaver · TimelineReader│  直接操作 Studio 对象
├──────────────────────────────────────────────────────────────────────────┤
│ 适配层 Integrations  VideoExport · MaterialEditor · KKPE · ReShade       │  反射/适配，能力探测
│ 补丁层 Compat        Harmony 补丁（身高锁 / 换人保留体型 / 场景保存）     │  运行时改写游戏行为
├──────────────────────────────────────────────────────────────────────────┤
│ 基础 Core        Files · ProcRunner · PathFix · NaturalSort · Clothes…   │  纯函数式工具
└──────────────────────────────────────────────────────────────────────────┘
```

```mermaid
flowchart TD
    P["KKPEHeightLockPlugin<br/>（生命周期）"]
    CFG["Cfg<br/>（配置）"]
    UI["UI 层<br/>ConfigPanel / AutoExportPanel"]
    EXP["Export 协调器<br/>AutoExport + ExportSession"]
    STG["Pipeline 阶段<br/>Load → Replace → Clothes → Pose<br/>→ Cleanup → Skin → Timing → Capture → Finalize"]
    DOM["Game 领域能力<br/>SceneReplacer / SceneTools / SceneSaver"]
    INT["Integrations 适配层<br/>VeCtl / MaterialEditorBridge / ReshadePreset / ColliderBindingFix"]
    ADP["Compat 补丁层<br/>HeightLock / BodyPreserve / SceneSaver patches"]
    BASE["Core 工具<br/>Files · ProcRunner · L10n · PathFix"]
    EXT["外部插件<br/>VideoExport · ReShade · KKPE/HSPE · Timeline · MaterialEditor"]
    PY["export_watch.py<br/>（内存监控 / 重启续导）"]

    P --> UI
    P --> EXP
    P --> CFG
    UI --> EXP
    UI --> CFG
    EXP --> STG
    STG --> DOM
    STG --> INT
    ADP --> DOM
    INT --> EXT
    DOM --> EXT
    EXP <--> PY
```

**依赖方向单一**：`UI → Export → Game/Integrations → Core`，反向没有引用（唯一的横向联系是
UI 直接读 `SceneCatalog`/`CardPool` 这类**数据后端**，它们不反向依赖 UI）。

**为什么要 Integrations 这一层**：只有它碰别的插件的私有成员。`VeCtl`、`MaterialEditorBridge`、
`ReshadePreset`、`ColliderBindingFix` 各自把「字段/方法名 + 取不到时的降级」关在内部，
上层只看到 `Ready / Configure / Record / Apply / FindShader` 这类语义方法。第三方插件改字段名时，
要改的只有这一个目录里的文件，不会顺着调用链散到业务代码里。

---

## 2. 文件清单（每个文件干什么）

### Core｜入口与基础设施

| 文件 | 行 | 职责 |
|---|---:|---|
| `Core/KKPEHeightLock.cs` | 152 | 插件壳：`Awake/Start/Update/LateUpdate/OnGUI` 与 `SceneLoad` 回调，只做**接线**（装补丁、转调各模块） |
| `Core/PluginConfig.cs` | 324 | `Cfg`：58 个 `ConfigEntry` 声明 + 绑定 + 旧默认值迁移 + 路径自愈。所有配置读写都走 `Cfg.*` |
| `Core/L10n.cs` | 68 | 界面文案查表（key 就是中文原文，查不到原样回退）；`Version` 供译文数组缓存失效 |
| `Core/L10n.Table.cs` | 249 | 英文文案表（纯数据） |
| `Core/NaturalSort.cs` | 43 | 数字感知排序：`场景10` 排在 `场景9` 之后。三处排序共用，保证列表顺序一致 |
| `Core/PathFix.cs` | 65 | cfg 转义自愈：`\a`/`\b` 被读成控制字符后还原，写回统一 `/`（UNC 保留 `//`） |
| `Core/FileProbe.cs` | 117 | 文件工具：真 EOF 大小（不信 `FileInfo` 缓存）、mp4 是否写完（box 链校验）、安全文件名、改名带复制兜底 |

### Export｜批量导出流水线

| 文件 | 行 | 职责 |
|---|---:|---|
| `Export/AutoExport.cs` | 649 | 导出协调器：`Start/Cancel/StartPreview`、`RunBatch`（逐卡循环、暂停、续导、合并）、运行标志转发、淡入淡出与相机诊断 |
| `Export/ExportSession.cs` | 70 | **一轮导出的全部可变状态**（运行标志/进度/结果/日志/外部通道/协程宿主）。Start 时整份换新，不再靠 `Finish()` 逐个清零 |
| `Export/AutoExport.State.cs` | 92 | 转发到 `ExportSession` 的只读属性 + 日志环形缓冲 + `SetPhase`；界面只认这一层 |
| `Export/AutoExport.Card.cs` | 119 | 单卡调度 `ExportOne`：建片段目录 → 按序跑阶段 → 交回结果。**具体步骤不在这里** |
| `Export/Pipeline/CardContext.cs` | 94 | `CardContext`（阶段间共享的数据）+ `ICardStage` 接口 + `CardPipeline.Stages` 顺序表 |
| `Export/Pipeline/CardPrepareStages.cs` | 290 | 准备阶段：`LoadCardStage` / `ReplaceCharactersStage` / `ClothesStage` / `PoseStage` / `SceneCleanupStage` / `SkinStage` |
| `Export/Pipeline/CardRecordStages.cs` | 291 | 录制阶段：`TimingStage`（算时长+配 VideoExport）/ `CaptureStage`（开录+逐帧）/ `FinalizeStage`（等编码+改名） |
| `Export/AutoExport.Capture.cs` | 140 | 逐帧采集 `CaptureFrames`（钉死 `captureFramerate`、短卡循环、暂停打断）+ 中间帧清理 |
| `Export/AutoExport.Scene.cs` | 774 | 场景内角色编排：`ReplaceFemale`（主/次/隐藏卡分配）、`ApplyClothes`、饰品显隐、拼片 `ConcatVideos` |
| `Export/AutoExport.Body.cs` | 485 | `BodySnap`：体型/乳量/身高的快照—合成—逐帧锁（KKPE 每帧回写骨骼，必须每帧压） |
| `Export/AutoExport.External.cs` | 443 | 与 Python 的文件协议：状态 JSON、队列、命令（memory_low / resume / cancel）、拉起 watch 进程 |
| `Export/AutoExport.Resume.cs` | 255 | 续导：找上一批 `segments_*`、读 `_done.tsv`、按序号+名字认卡、补队合并 |
| `Export/ExportOptions.cs` | 98 | 一次导出运行的全部参数（值对象，不含行为） |
| `Export/ExportRequest.cs` | 92 | 把界面/配置读成 `ExportOptions` 并启动（唯一入口，快捷键/命令行复用） |
| `Export/SceneCatalog.cs` | 385 | `SceneEntry` + 场景卡目录扫描、搜索过滤、勾选计数、上次勾选清单 |
| `Export/CardPool.cs` | 188 | 角色卡池：主卡 + 有序次卡（`|` 存储、编号、去重、整目录加入） |
| `Export/CardLibrary.cs` | 297 | 角色卡目录树 + 懒加载角色名（选卡弹框的数据后端） |
| `Export/CardImages.cs` | 182 | PNG 解码（截到 IEND，兼容卡尾 MessagePack）+ `ThumbCache`（缩到 192、LRU 400、每帧限量加载） |
| `Export/ClothesCatalog.cs` | 123 | 衣物部件目录：枚举名→显示名/可选状态，`"0,0,3,…"` 串解析（纯数据） |
| `Export/OutfitCatalog.cs` | 85 | 服装槽位：哪些槽位真有衣服、槽位显示名、随机换装 |
| `Export/ClothesPartSettings.cs` | 43 | 部件状态的配置读写缓存（避免每帧解析 + 落盘）。**独立于 Catalog**：Catalog 是只读数据，这里管持久化 |
| `Export/SkinMaterialCache.cs` | 446 | 全局皮肤：从模板卡提取 MaterialEditor 编辑记录 → `SkinCache/*.bin` → 套到所有 female |
| `Export/CinemaMode.cs` | 282 | 导出期清场：停 uGUI Canvas、静音纯 IMGUI 组件、藏控制台窗口；退出时原样还原 |
| `Export/ProcRunner.cs` | 93 | 起外部进程（ffmpeg concat）并按帧轮询，避免 `WaitForExit` 卡主线程 |

### Integrations｜第三方插件适配（唯一碰别人私有成员的地方）

| 文件 | 行 | 职责 |
|---|---:|---|
| `Integrations/VideoExport/VideoExportAdapter.cs` | 333 | `VeCtl`：**Adapter**。反射读写 VideoExport 私有字段（限长/输出目录/帧数/编码开关），绑不上就安全降级 |
| `Integrations/MaterialEditor/MaterialEditorBridge.cs` | 356 | `MaterialEditorBridge` + `MatSnap`/`TexSnap`：反射调控制器 `CopyEdits`、读 `CopyData`、写材质。原来叫 `SkinMaterialCache.Me` |
| `Integrations/ReShade/ReshadePreset.cs` | 144 | ReShade 预设**只读**探针：报「开了哪些效果、参数多少」，绝不写预设 |
| `Integrations/KKPE/ColliderBindingFix.cs` | 76 | 关掉 KKPE 碰撞体的「自动吸附新动骨」（否则换人后头发被吸走） |
| `Integrations/PluginProbe.cs` | 184 | 启动时逐个验一遍集成：类型/关键字段/方法在不在，一行一个打日志；缺谁只影响那一块功能 |


### Game｜游戏侧能力

| 文件 | 行 | 职责 |
|---|---:|---|
| `Game/ScenePlayerModule.cs` | 190 | 场景播放器主体：扫描/上下一张/加载/随机/删除（自然排序） |
| `Game/ScenePlayerModule.Util.cs` | 72 | 显示名与「当前编辑角色」、路径解析 |
| `Game/ScenePlayerModule.Timeline.cs` | 116 | Timeline 播放/暂停/定位、有无内容判定、相机轨道开关 |
| `Game/ScenePlayerModule.Char.cs` | 67 | 场景角色枚举、在工作室树里选中、是否选中 |
| `Game/ScenePlayerModule.Edit.cs` | 58 | 快速改：部件脱衣、套装切换、显隐 |
| `Game/ScenePlayerModule.Random.cs` | 148 | 随机换人（按性别、按子目录、可保留身高） |
| `Game/ScenePlayerModule.Fss.cs` | 56 | FSS 子场景：只显示第 i 个角色 |
| `Game/SceneReplacer.cs` | 138 | 按性别批量 `ChangeChara`（场景加载 30 帧后触发） |
| `Game/SceneSaver.cs` | 181 | 覆盖保存（备份→`OnSavePreprocessing`→`sceneInfo.Save`）+ 路径打点补丁 + 拦游戏自带 Ctrl+S |
| `Game/SceneTools.cs` | 23 | 场景工具 partial 声明（按对象类型拆成 3 个文件，公共 API 不变） |
| `Game/SceneTools.Item.cs` | 234 | 道具类：去无用球体 / 去遮挡物（胶囊道具 + Text Plugin 文字） |
| `Game/SceneTools.Material.cs` | 691 | 材质类：去码 / KKUSS 过曝抑制 / male 半透明（含 shader/贴图/性器判定） |
| `Game/SceneTools.Light.cs` | 107 | 光照类：角色灯（CameraLightCtrl）亮度封顶 |
| `Game/TimelineReader.cs` | 448 | 直接从卡文件（PNG 尾 MessagePack）读 Timeline 时长与「会被取消隐藏的对象」 |

> `ColliderBindingFix`（KKPE 碰撞体的反射操作）已归到 `Integrations/KKPE/`。

### Compat｜Harmony 补丁

| 文件 | 行 | 职责 |
|---|---:|---|
| `Compat/Patches.HeightLock.cs` | 227 | 把 `cf_n_height` 标成 KKPE 的 dirty scale，每帧强制写回身高 |
| `Compat/Patches.BodyPreserve.cs` | 297 | `ChangeChara` 前后快照/还原体型、姿势、服装（`ShapeOnly` / `AllBody`） |

> `ScenePathPatches`、`GameSaveSuppress` 放在 `Game/SceneSaver.cs` 里（与它们服务的场景保存强相关）。

### UI｜纯前端

| 文件 | 行 | 职责 |
|---|---:|---|
| `UI/ConfigPanel.cs` | 119 | 左侧工具栏两个按钮的注册与释放 |
| `UI/ConfigPanel.Window.cs` | 487 | 主窗口：分区绘制（播放器/服装/替换/工具/身高/缩放/角色）、拖动与缩放、`FitPath` 路径截断 |
| `UI/ConfigPanel.Fx.cs` | 81 | 皮肤放大、分区标题、服装部件三态行 |
| `UI/ConfigPanel.Icons.cs` | 162 | 工具栏图标：外部 png 优先，否则程序化绘制；Catmull-Rom 缩放 |
| `UI/ConfigPanel.Pickers.cs` | 137 | 子目录选择弹框（含打开/刷新）+ 选卡入口（单选/导出主卡/次卡多选） |
| `UI/PanelWindow.cs` | 258 | 批量导出面板外壳：开关、左右分栏、底栏（输出目录/预览/开始）、运行中界面、日志 |
| `UI/UiTheme.cs` | 216 | 自建深色皮肤与全部 `GUIStyle`/纹理（游戏 IMGUI 皮肤是半透明的，叠在亮画面上看不清） |
| `UI/UiWidgets.cs` | 264 | 自绘下拉框（按钮 + 浮层窗口 + 坐标换算）、数字输入框 |
| `UI/SettingsPanel.cs` | 402 | 右栏设置：主/次卡、帧率、时长、体型来源、服装、质量项、male 透明度、光照/阴影 |
| `UI/SceneGrid.cs` | 338 | 左栏场景卡大图标网格：文件夹/卡片、搜索、勾选、目录记忆 |
| `UI/CardPickerWindow.cs` | 316 | 选卡弹框：目录树 + 缩略图 + 多选编号 |
| `UI/TileGrid.cs` | 174 | 网格几何与图元：列宽均分、缩略图/文件夹图标/描边/角标 |
| `UI/UiClickBlock.cs` | 134 | 用近乎全透明的 uGUI 图元挡点击穿透（IMGUI 压不住 uGUI 射线） |
| `UI/FadeOverlay.cs` | 33 | 全屏黑场（录制时的实时淡入淡出） |

---

## 3. 主要流程图

### 3.1 启动与每帧循环

```mermaid
flowchart TD
    A[Awake] --> A1[Cfg.Bind：声明/迁移/路径自愈]
    A1 --> A2[InstallPatches：4 组补丁逐个装]
    A2 --> B[Start]
    B --> B1[订阅 KKAPI SceneLoad]
    B1 --> B2[AutoExport.HookSceneLoadEvent]
    B2 --> B3[ConfigPanel.Init：注册工具栏按钮]
    B3 --> B4[PluginProbe.Run：验第三方集成]
    B4 --> C{Update 每帧}
    C --> C1[ESC 暂停/继续]
    C --> C2[F10 启用开关 / F11 手动换人]
    C --> C3[O / P 上下一张卡 · Ctrl+Y 覆盖保存<br/>（导出中一律忽略）]
    C --> D{LateUpdate 每帧}
    D --> D1[VeCtl.Tick 绑定 VideoExport]
    D --> D2[HoldTimeline 期间按住时间轴]
    D --> D3[BodySnap.TickHeight 压身高/乳量骨骼]
    D --> D4[TickExternal 读 Python 命令]
    D --> E{OnGUI}
    E --> E1[FadeOverlay.Draw 黑场]
    E --> E2{SuppressGui?}
    E2 -->|是| E3[直接返回，界面不进录像]
    E2 -->|否| E4[ConfigPanel.OnGUI]
```

### 3.2 场景加载 → 自动套档

```mermaid
flowchart TD
    S[KKAPI SceneLoad 事件] --> S0{Operation == Load?}
    S0 -->|否| SX[忽略]
    S0 -->|是| S1[去无用球体 / 去码<br/>（各自开关）]
    S1 --> S2[刷新场景播放器列表]
    S2 --> S3{AutoReplaceOnLoad?}
    S3 -->|否| SX
    S3 -->|是| S4[SceneReplacer.ScheduleReplace]
    S4 --> S5[等 30 帧：角色网格/材质建完]
    S5 --> S6[按 sex 取 FemaleCardPath / MaleCardPath]
    S6 --> S7[oci.ChangeChara card]
    S7 --> P1[BodyPreserve Patch Prefix<br/>存体型/姿势/服装]
    P1 --> P2[ChangeChara 内部重建骨架]
    P2 --> P3[Postfix 写回体型 → 5 帧后还原姿势]
```

### 3.3 批量导出主流程（`RunBatch`）

```mermaid
flowchart TD
    A[ExportRequest.Build<br/>读配置 → ExportOptions] --> B[AutoExport.Start]
    B --> B1[写队列 kk_export_queue.txt]
    B1 --> B2[StartWatch 拉起 export_watch.py]
    B2 --> B3{RealtimeFx?}
    B3 -->|是| B4[CinemaMode.Enter 清场]
    B --> C[RunBatch 协程]
    C --> C1[建 segments_时间戳 目录]
    C1 --> C2[PrepareResume：认上一批已完成片段]
    C2 --> C3[WaitStudioReady：等 Studio + 主相机]
    C3 --> C4[EnsureSkinCache：缺缓存才提取一次]
    C4 --> D{逐张场景卡}
    D --> D1{已暂停?} -->|是| D2[原地等 ESC]
    D1 -->|否| D3{Python 报内存不足?}
    D3 -->|是| D4[停在卡间 → 交给 Python 重启续导]
    D3 -->|否| D5{续导命中?}
    D5 -->|是| D6[接上旧片段，跳过加载]
    D5 -->|否| E[ExportOne 单卡流程]
    E --> E1{被暂停打断?}
    E1 -->|是| E2[换 _r2 目录重录这张]
    E1 -->|否| E3[记录片段 + 写 _done.tsv]
    E3 --> E4[CleanupAfterCard：UnloadUnusedAssets + GC]
    E4 --> D
    D --> F{有片段?}
    F -->|否| FX[收尾：无产物]
    F -->|是| G[补上次 leftovers → ConcatVideos 合并]
    G --> G1{KeepSegments?}
    G1 -->|否| G2[删分段，只留成片]
    G1 -->|是| G3[保留分段目录]
    G --> H[Finish：复位状态、撤黑场、CinemaMode.Exit、写状态 done]
```

### 3.4 单张卡：阶段链（`CardPipeline`）

`ExportOne` 只是调度器：建片段目录 → 依次跑 `CardPipeline.Stages` → 把 `c.Result` 交回去。
阶段之间靠 `CardContext` 传值（`DidReplace` / `ClampLight` / `ExpectFrames` / `SegDir`…），
任何一个阶段把 `c.Aborted` 置 true，后面的阶段就不再执行。

| 序 | 阶段 | 做什么 | 为什么在这个位置 |
|---:|---|---|---|
| 1 | `LoadCardStage` | 暂停门 → 按住时间轴 → 手动 `MoveNext` 驱动 `LoadSceneCoroutine` → 等 KKAPI `SceneLoad`（30s 保险）→ 2s + 相机停稳 → 按 10 帧 | 必须在加载**前**按住时间轴，事后 Seek(0) 会让骨骼瞬移 |
| 2 | `ReplaceCharactersStage` | 角色灯封顶 → 读「会被显示的对象」→ 按性别换人（主卡/次卡/隐藏卡） | 换人前压灯，材质换了才需要防过曝 |
| 3 | `ClothesStage` | 套装 + 部件三态 | 放在换人之后：体型已落定，先存后还 |
| 4 | `PoseStage` | 放开 hold → Seek0 → Play 3 帧 → Pause → 恢复 hold；再关 KKPE「自动吸附新动骨」 | 所有重建网格/改骨骼的步骤都做完了才应用姿态 |
| 5 | `SceneCleanupStage` | 去球 / 去码 / 去遮挡 / 再压灯 / ShadowPower / male 半透明 | 换 shader 会重置材质，去码在前、透明靠后 |
| 6 | `SkinStage` | 全局皮肤（写一次 → 隔两帧补写）→ 等物理稳定 → 收尾补写；预览到此结束 | 皮肤会被前面任何材质操作盖回去，只能放最后 |
| 7 | `TimingStage` | 算时长（`max(Timeline, 下限)` + 头尾 pad）→ 等 VideoExport 空闲 → 写参数 → 开录前暂停门 | 参数必须在 Record 之前写 |
| 8 | `CaptureStage` | 清场 → 记下旧 mp4 → 压黑场 → `Record()` → 等首帧 → 逐帧驱时间轴 → 还原 GUI | 黑场必须早于 Record，否则第一帧是亮画面 |
| 9 | `FinalizeStage` | 等「mp4 结构完整 + 大小稳定」→ 定稿确认 → 改名 `s001_卡名.mp4` → 清中间帧 | 改名要在编码真正收尾之后 |

**加一个准备步骤 = 新增一个 `ICardStage` 再挂进 `CardPipeline.Stages`**，其余阶段一行不用动。
前提是它不改变已有步骤的先后（材质/骨骼的重建顺序是被日志验证过的，不能随手调换）。

```mermaid
flowchart TD
    A["ExportOne：建片段目录"] --> B["foreach stage in CardPipeline.Stages"]
    B --> C{"c.Aborted?"}
    C -->|是| Z["done(c.Result)<br/>（失败时为空）"]
    C -->|否| D["stage.Run(c)：内层协程逐帧转发"]
    D --> B
    B --> E["done(c.Result)"]
    E --> Z
```

### 3.5 外部监控与续导协议

```mermaid
sequenceDiagram
    participant G as 游戏进程（插件）
    participant F as BepInEx/config
    participant P as export_watch.py

    G->>F: kk_export_queue.txt（本批全部卡）
    G->>F: kk_export_status.json（seq/进度/state/restart）
    G->>P: StartWatch（pythonw.exe export_watch.py）
    loop 每 0.4s
        G->>F: 读 kk_export_command.txt
        P->>F: 写 action=memory_low / resume / cancel
    end
    P-->>G: memory_low → 只置标志，当前卡录完后卡间停手
    G->>F: state=stopped, restart=1
    P->>P: 结束游戏 → 重启 → python 再启动游戏
    P->>F: 写 action=resume snapshot=任务快照
    G->>G: StartFromSnapshot → Start → 跳过已导片段
```

### 3.6 界面结构

```mermaid
flowchart LR
    TB[工具栏按钮] --> W1[主窗口 ConfigPanel.Window]
    TB --> W2[导出面板 PanelWindow]
    W1 --> C1[选卡弹框 CardPickerWindow]
    W1 --> C2[子目录弹框 ConfigPanel.Pickers]
    W2 --> L[左栏：场景卡网格 SceneGrid]
    W2 --> R[右栏：设置 SettingsPanel]
    W2 --> B[底栏：输出目录 / 预览 / 开始导出]
    L --> CAT[(SceneCatalog)]
    R --> POOL[(CardPool / ClothesPartSettings)]
    C1 --> LIB[(CardLibrary)]
    L --> TH[(ThumbCache)]
    C1 --> TH
    ALL[所有可见窗口矩形] --> CB[UiClickBlock：挡 uGUI 穿透]
```

---

## 4. SOLID 落地情况

| 原则 | 原来的问题 | 现在的做法 |
|---|---|---|
| **S** 单一职责 | 插件类 449 行，同时管生命周期 + 58 个配置项 + 快捷键迁移 + 路径自愈 | 配置全部移到 `Cfg`，插件壳只剩 150 行接线代码 |
| **S** | `AutoExport` 一个 partial 里塞了 IMGUI 清场、Win32 句柄、ReShade 解析、文件探测、ffmpeg 进程、衣物枚举 | 拆出 `CinemaMode` / `ReshadePreset` / `Files` / `ProcRunner` / `ClothesCatalog` / `OutfitCatalog` / `FadeOverlay` |
| **O** 开闭 | 加一个导出准备步骤要改 `ExportOne` 中段（592 行协程，改一处要看十处时序） | `ICardStage` 阶段链：`ExportOne` 只剩 15 行调度，加步骤 = 新增一个阶段类并挂进 `CardPipeline.Stages` |
| **S** | `AutoExport` 上十几个 `static` 字段就是一轮导出的状态，`Finish()` 手工逐个清零 | 状态收进 `ExportSession`，`Start` 时整份换新；`AutoExport` 只留转发属性 |
| **D** 依赖倒置 | 反射 VideoExport / MaterialEditor 私有成员的代码散在业务文件里 | 全部收进 `Integrations/`，每个集成自己承担「字段不在就降级」；启动时 `PluginProbe` 报可用性 |
| **L** 里氏替换 | 无继承体系（静态工具类为主），不存在子类语义破坏 | 用「接口/适配器替代继承」：`VeCtl` 是 VideoExport 的适配器，绑不上时安全降级，不抛给调用方 |
| **I** 接口隔离 | `VeCtl` 曾嵌在 `AutoExport` 内部，界面要拿一个 `Ready` 得先认识整条流水线 | 提为独立 `VeCtl`：外部只依赖 `Ready / Configure / Record / Stop` |
| **D** 依赖倒置 | UI 直接读 `Cfg.*`，且 `AutoExport` 直接调 `VideoExport` 私有字段 | 配置集中到 `Cfg`；外部插件细节收进 `VeCtl`，流水线只依赖适配器的语义方法 |
| **迪米特** | 界面沿调用链摸 `AutoExport.VeCtl._inst`、`Studio.Studio.Instance.dicObjectCtrl` 多层 | 改成 `VeCtl.Ready`；`SceneCatalog` / `CardPool` 作为数据后端，UI 只问一次 |
| **DRY** | `HumanSize` 在 UI 与 Export 各一份 | 导出侧统一 `Files.Human`（UI 那份仍独立，因为它在 `AutoExportPanel` 局部使用，合并会引入跨层依赖） |
| **精简** | 诊断用死代码（`CacheCount` / `ClearCaches` / `HeightCount` / `ClearAll` / `ClearTimelineCache` / `ClearCache`）与两个未接线的「替换选中」入口 | 全部删除，见第 6 节 |

---

## 5. 改动记录

### 本轮（架构成型 + 编译器复核）

| 改动 | 文件 | 说明 |
|---|---|---|
| 新增 `Integrations/` 层 | `Integrations/VideoExport/VideoExportAdapter.cs`（原 `Export/`）、`Integrations/ReShade/ReshadePreset.cs`（原 `Export/`）、`Integrations/KKPE/ColliderBindingFix.cs`（原 `Game/`） | 纯移动，命名空间/类名不变；反射依赖集中到一处 |
| 拆出 MaterialEditor 桥 | `Integrations/MaterialEditor/MaterialEditorBridge.cs` | 原 `SkinMaterialCache.Me` 嵌套类 + `MatSnap`/`TexSnap` + shader 报告状态。`SkinMaterialCache` 727 → 446 行，只剩「提取/存读/挑选材质」 |
| 新增能力探测 | `Integrations/PluginProbe.cs` | 启动时验 VideoExport（关键字段/方法）、MaterialEditor（控制器 + CopyEdits）、Timeline、KKPE、ReShade；缺谁打一行日志说明影响范围 |
| 状态收进会话 | `Export/ExportSession.cs` + `AutoExport.State.cs` | `Running/Paused/CancelRequested/PreviewMode/PauseInterrupt/SuppressGui/HoldTimeline`、进度、`Segments/Failures/MergedOutput`、日志、外部通道标志全部变成实例字段；`Start` 里 `new ExportSession()` 一次换新 |
| 单卡流程阶段化 | `Export/Pipeline/*` + `AutoExport.Card.cs` | 592 行 `ExportOne` → 15 行调度 + 9 个 `ICardStage`（675 行，按业务阶段分文件） |
| 合并过度拆分 | 删除 `UI/ConfigPanel.Replace.cs`（30 行）、`UI/ConfigPanel.Util.cs`（26 行） | `OpenSubdirPicker`/`RefreshSubdirList` 归入 `ConfigPanel.Pickers.cs`，`FitPath` 归入 `ConfigPanel.Window.cs` |
| 修正失效路径 | `KK_SceneCardFittingToolkit.csproj`、`build.ps1` | `GameDir` 仍指向已废弃的 `LL2\K_K_S`，改为 `LL2PURE\K_K_S`（否则引用不到游戏 DLL、部署到不存在的目录） |
| 修编译错误 | `Integrations/ReShade/ReshadePreset.cs` | 调用点 `ResolvePresetPath()` 与实际声明 `ResolveReshadePresetPath()` 不一致（上一轮拆文件时改名漏改） |

**保持不动的**（有意为之，避免为拆而拆）：

- `UI/FadeOverlay.cs`（33 行）：被 Export 流水线和插件 `OnGUI` 同时使用，接口就 `Set/Draw` 两个，合并进任何一边都是错的。
- `Export/ClothesPartSettings.cs`（43 行）：`ClothesCatalog` 是只读数据，这里管「用户选了哪些部件」的持久化与缓存，方向不同。
- `Game/ScenePlayerModule.Fss.cs`（56 行）：FSS 子场景显示逻辑，属于模块内按功能分片。

**规模**：`src` 59 文件 13 696 行 → **66 文件 14 301 行**。
文件数增加 7 个里有 6 个是真实模块（4 个集成 + 探测 + 会话），阶段链把 592 行的协调器拆成
119 行调度 + 3 个文件 9 个阶段类；同时合并掉 2 个只有一两个方法的小 partial。
行数上涨是必然的：阶段类各自带上了原方法里的「为什么」注释，没有新增业务逻辑。

---

## 6. 怎么验证

**本机已具备编译器**（`D:\game\LL\dotnet8`，8.0.404），编译是真验证，不是静态扫描：

```powershell
cd D:\game\LL\LL2PURE\K_K_S\KK_SceneCardFittingToolkit
.\build.ps1            # 编译 + 部署 + 两处 dll 哈希校验
```

- 基线：**0 error / 3 warning**（3 条都是 `VRGIN_OpenXR`/`KKS_CharaStudioVR` 针对 net46.2/net47.2
  生成、而本工程按游戏原样 target net46 —— 历史既有，不影响产物）。
- 部署：`dotnet build` 的 `DeployPlugin` 目标把 dll 铺到游戏 `BepInEx\plugins\` 与仓库 `output\`，
  两处哈希一致才算成功。
- 没有游戏环境时：`-p:SkipDeploy=true` 只编译（缺失的目标目录只警告不报错）。

**语义层仍需在游戏里回归一次**：编译只能保证类型层面的搬运没错，帧数/时序靠人眼。
重点看三件事：单卡导出帧数对不对（`采集结束：N 帧（目标 N）`）、暂停/继续后重录用 `_r2` 目录、
续导跨进程接得上。

---

## 7. 下一步（剩余项，按价值排序）

1. **`A` 里的续导状态同样收进会话**：`_segs` / `_segByIndex` / `_segByName` / `_manifestPath`
   目前仍是静态，靠 `ResetResume()` 手工清；和 `ExportSession` 合并后，跨批次清零就真的只剩一行。
2. **反射元数据的兼容性区间**：`PluginProbe` 现在报「字段在不在」，可以再记下插件版本号，
   把「哪个版本区间验证过」写进注释/日志，方便用户升级后对照。
3. **纯逻辑下沉**：`TimelineReader`（卡片 PNG 尾 MessagePack 解析）、`Files.IsMp4Finalized`（box 链校验）、
   续导的批次识别，都不依赖 Unity，可抽成不启动 KKS 也能跑的模块 + 单测。
4. ~~`ExportOne` 策略化~~ → 已完成（`Export/Pipeline/`）。
5. ~~`SceneTools` 按对象类型拆~~ → 已完成（`SceneTools.Item/Material/Light.cs`）。
6. ~~静态可变态收敛~~ → 已完成（`ExportSession`）。
7. ~~`Me` 反射桥独立~~ → 已完成（`Integrations/MaterialEditor/MaterialEditorBridge.cs`）。
