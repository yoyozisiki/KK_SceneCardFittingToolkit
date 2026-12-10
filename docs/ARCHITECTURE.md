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
│ 应用层 Export    AutoExport 流水线 · ExportRequest · SceneCatalog        │  编排，不含游戏 API 细节
├──────────────────────────────────────────────────────────────────────────┤
│ 领域层 Game      SceneReplacer · SceneTools · SceneSaver · TimelineReader│  直接操作 Studio 对象
├──────────────────────────────────────────────────────────────────────────┤
│ 适配层 Compat     Harmony 补丁 · VeCtl · ReshadePreset · CinemaMode      │  与外部插件/OS 打交道
├──────────────────────────────────────────────────────────────────────────┤
│ 基础 Core        Files · ProcRunner · PathFix · NaturalSort · Clothes…   │  纯函数式工具
└──────────────────────────────────────────────────────────────────────────┘
```

```mermaid
flowchart TD
    P["KKPEHeightLockPlugin<br/>（生命周期）"]
    CFG["Cfg<br/>（配置）"]
    UI["UI 层<br/>ConfigPanel / AutoExportPanel"]
    EXP["Export 流水线<br/>AutoExport / ExportRequest"]
    DOM["Game 领域能力<br/>SceneReplacer / SceneTools / SceneSaver"]
    ADP["适配层<br/>Compat · VeCtl · CinemaMode · ReshadePreset"]
    BASE["Core 工具<br/>Files · ProcRunner · L10n · PathFix"]
    EXT["外部插件<br/>VideoExport · ReShade · KKPE/HSPE · Timeline · MaterialEditor"]
    PY["export_watch.py<br/>（内存监控 / 重启续导）"]

    P --> UI
    P --> EXP
    P --> CFG
    UI --> EXP
    UI --> CFG
    EXP --> DOM
    EXP --> ADP
    EXP --> BASE
    DOM --> EXT
    ADP --> EXT
    EXP <--> PY
```

**依赖方向单一**：`UI → Export → Game/Compat → Core`，反向没有引用（唯一的横向联系是
UI 直接读 `SceneCatalog`/`CardPool` 这类**数据后端**，它们不反向依赖 UI）。

---

## 2. 文件清单（每个文件干什么）

### Core｜入口与基础设施

| 文件 | 行 | 职责 |
|---|---:|---|
| `Core/KKPEHeightLock.cs` | 150 | 插件壳：`Awake/Start/Update/LateUpdate/OnGUI` 与 `SceneLoad` 回调，只做**接线**（装补丁、转调各模块） |
| `Core/PluginConfig.cs` | 324 | `Cfg`：58 个 `ConfigEntry` 声明 + 绑定 + 旧默认值迁移 + 路径自愈。所有配置读写都走 `Cfg.*` |
| `Core/L10n.cs` | 68 | 界面文案查表（key 就是中文原文，查不到原样回退）；`Version` 供译文数组缓存失效 |
| `Core/L10n.Table.cs` | 249 | 英文文案表（纯数据） |
| `Core/NaturalSort.cs` | 43 | 数字感知排序：`场景10` 排在 `场景9` 之后。三处排序共用，保证列表顺序一致 |
| `Core/PathFix.cs` | 65 | cfg 转义自愈：`\a`/`\b` 被读成控制字符后还原，写回统一 `/`（UNC 保留 `//`） |
| `Core/FileProbe.cs` | 117 | 文件工具：真 EOF 大小（不信 `FileInfo` 缓存）、mp4 是否写完（box 链校验）、安全文件名、改名带复制兜底 |

### Export｜批量导出流水线

| 文件 | 行 | 职责 |
|---|---:|---|
| `Export/AutoExport.cs` | 646 | 流水线主体：`Start/Cancel/StartPreview`、`RunBatch`（逐卡循环、暂停、续导、合并）、淡入淡出与相机诊断 |
| `Export/AutoExport.State.cs` | 54 | 对外状态：进度、阶段文案、`Segments/Failures`、环形日志缓冲 |
| `Export/AutoExport.Card.cs` | 592 | **单张卡**的完整流程 `ExportOne`：加载 → 逐项准备 → 配 VideoExport → 逐帧出片 → 等编码收尾 → 定位产物 |
| `Export/AutoExport.Capture.cs` | 140 | 逐帧采集 `CaptureFrames`（钉死 `captureFramerate`、短卡循环、暂停打断）+ 中间帧清理 |
| `Export/AutoExport.Scene.cs` | 774 | 场景内角色编排：`ReplaceFemale`（主/次/隐藏卡分配）、`ApplyClothes`、饰品显隐、拼片 `ConcatVideos` |
| `Export/AutoExport.Body.cs` | 485 | `BodySnap`：体型/乳量/身高的快照—合成—逐帧锁（KKPE 每帧回写骨骼，必须每帧压） |
| `Export/AutoExport.External.cs` | 437 | 与 Python 的文件协议：状态 JSON、队列、命令（memory_low / resume / cancel）、拉起 watch 进程 |
| `Export/AutoExport.Resume.cs` | 255 | 续导：找上一批 `segments_*`、读 `_done.tsv`、按序号+名字认卡、补队合并 |
| `Export/ExportOptions.cs` | 98 | 一次导出运行的全部参数（值对象，不含行为） |
| `Export/ExportRequest.cs` | 92 | 把界面/配置读成 `ExportOptions` 并启动（唯一入口，快捷键/命令行复用） |
| `Export/SceneCatalog.cs` | 385 | `SceneEntry` + 场景卡目录扫描、搜索过滤、勾选计数、上次勾选清单 |
| `Export/CardPool.cs` | 188 | 角色卡池：主卡 + 有序次卡（`|` 存储、编号、去重、整目录加入） |
| `Export/CardLibrary.cs` | 297 | 角色卡目录树 + 懒加载角色名（选卡弹框的数据后端） |
| `Export/CardImages.cs` | 182 | PNG 解码（截到 IEND，兼容卡尾 MessagePack）+ `ThumbCache`（缩到 192、LRU 400、每帧限量加载） |
| `Export/ClothesCatalog.cs` | 123 | 衣物部件目录：枚举名→显示名/可选状态，`"0,0,3,…"` 串解析（纯数据） |
| `Export/OutfitCatalog.cs` | 85 | 服装槽位：哪些槽位真有衣服、槽位显示名、随机换装 |
| `Export/ClothesPartSettings.cs` | 43 | 部件状态配置的读写缓存（避免每帧解析 + 落盘） |
| `Export/SkinMaterialCache.cs` | 727 | 全局皮肤：从模板卡提取 MaterialEditor 编辑记录 → `SkinCache/*.bin` → 套到所有 female |
| `Export/VideoExportAdapter.cs` | 333 | **Adapter**：反射读写 VideoExport 的私有字段（限长/输出目录/帧数/编码开关） |
| `Export/CinemaMode.cs` | 282 | 导出期清场：停 uGUI Canvas、静音纯 IMGUI 组件、藏控制台窗口；退出时原样还原 |
| `Export/ProcRunner.cs` | 93 | 起外部进程（ffmpeg concat）并按帧轮询，避免 `WaitForExit` 卡主线程 |
| `Export/ReshadePreset.cs` | 144 | ReShade 预设**只读**探针：报「开了哪些效果、参数多少」，绝不写预设 |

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
| `Game/SceneTools.cs` | 1000 | 场景清理与材质：去球体/去遮挡/去码/角色灯上限/ShadowPower 抑制/male 半透明 |
| `Game/TimelineReader.cs` | 448 | 直接从卡文件（PNG 尾 MessagePack）读 Timeline 时长与「会被取消隐藏的对象」 |
| `Game/ColliderBindingFix.cs` | 76 | 关掉 KKPE 碰撞体的「自动吸附新动骨」（否则换人后头发被吸走） |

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
| `UI/ConfigPanel.Window.cs` | 476 | 主窗口：分区绘制（播放器/服装/替换/工具/身高/缩放/角色）、拖动与缩放 |
| `UI/ConfigPanel.Fx.cs` | 81 | 皮肤放大、分区标题、服装部件三态行 |
| `UI/ConfigPanel.Icons.cs` | 162 | 工具栏图标：外部 png 优先，否则程序化绘制；Catmull-Rom 缩放 |
| `UI/ConfigPanel.Pickers.cs` | 122 | 子目录选择弹框 + 选卡入口（单选/导出主卡/次卡多选） |
| `UI/ConfigPanel.Replace.cs` | 30 | 子目录选择器的状态维护 |
| `UI/ConfigPanel.Util.cs` | 26 | 路径按窗口宽度截断 |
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
    B3 --> C{Update 每帧}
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

### 3.4 单张卡（`ExportOne`）的处理阶段

```mermaid
flowchart TD
    A[建片段目录 s001_卡名] --> B[HoldTimeline=true：先按住时间轴]
    B --> C[LoadScene：手动 MoveNext 驱动 Studio.LoadSceneCoroutine]
    C --> C1[等 KKAPI SceneLoad 事件，最多 30s]
    C1 --> C2[等 2s + WaitCameraSettle 相机停稳]
    C2 --> D{配了全局皮肤卡?}
    D -->|是| D1[SceneTools.ClampCharacterLighting]
    D --> E{ReplaceFemale?}
    E -->|是| E1[TimelineReader.ReadRevealedObjects<br/>→ ReplaceFemale：主卡/次卡/隐藏卡 + 体型合成]
    E1 --> E2[ApplyClothes：套装 + 部件三态]
    E2 --> E3[Seek0 → Play 3 帧 → Pause：应用时间轴姿态]
    E3 --> E4[ColliderBindingFix：关自动吸附新动骨]
    E --> F[RemoveSpheres / Decensor + RemoveObstructions]
    F --> G[再压一次角色灯 → MinShadowPower 抑制]
    G --> H{MaleAlphaEnabled?}
    H -->|是| H1[SceneTools.ApplyMaleTransparency]
    H --> H2[全局皮肤 ApplyToAll（隔两帧再补一次）]
    H2 --> I[等物理稳定 ReplaceSettle 秒 → 再补一笔皮肤]
    I --> J{PreviewOnly?}
    J -->|是| J1[放开时间轴 → 交回画面，结束]
    J -->|否| K[算时长：max(Timeline 秒, MinSeconds) + 头尾 FadePad]
    K --> L[等上一片段收尾 → VeCtl.Configure 写帧数/目录/编码]
    L --> M[FadeOverlay 先压黑 → VeCtl.Record]
    M --> N[CaptureFrames：逐帧等 CurrentFrame 追上]
    N --> O[等 mp4 结构完整 + 大小稳定 → 定稿确认]
    O --> P[改名 s001_卡名.mp4 → 清中间帧]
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
| **O** 开闭 | 加一个导出准备步骤要改 `ExportOne` 中段 | 见「下一步」：`ICardStage` 策略链（本次先拆出各步骤的依赖，未改控制流） |
| **L** 里氏替换 | 无继承体系（静态工具类为主），不存在子类语义破坏 | 用「接口/适配器替代继承」：`VeCtl` 是 VideoExport 的适配器，绑不上时安全降级，不抛给调用方 |
| **I** 接口隔离 | `VeCtl` 曾嵌在 `AutoExport` 内部，界面要拿一个 `Ready` 得先认识整条流水线 | 提为独立 `VeCtl`：外部只依赖 `Ready / Configure / Record / Stop` |
| **D** 依赖倒置 | UI 直接读 `Cfg.*`，且 `AutoExport` 直接调 `VideoExport` 私有字段 | 配置集中到 `Cfg`；外部插件细节收进 `VeCtl`，流水线只依赖适配器的语义方法 |
| **迪米特** | 界面沿调用链摸 `AutoExport.VeCtl._inst`、`Studio.Studio.Instance.dicObjectCtrl` 多层 | 改成 `VeCtl.Ready`；`SceneCatalog` / `CardPool` 作为数据后端，UI 只问一次 |
| **DRY** | `HumanSize` 在 UI 与 Export 各一份 | 导出侧统一 `Files.Human`（UI 那份仍独立，因为它在 `AutoExportPanel` 局部使用，合并会引入跨层依赖） |
| **精简** | 诊断用死代码（`CacheCount` / `ClearCaches` / `HeightCount` / `ClearAll` / `ClearTimelineCache` / `ClearCache`）与两个未接线的「替换选中」入口 | 全部删除，见第 6 节 |

---

## 5. 本次改动清单

**新增 9 个文件**（另 1 个是改名）

| 文件 | 说明 |
|---|---|
| `Core/PluginConfig.cs` | `Cfg`：配置项 + 绑定 + 迁移 |
| `Core/FileProbe.cs` | `Files`：大小/写完判定/安全名/改名 |
| `Export/ProcRunner.cs` | `ProcRunner`：ffmpeg 启动与轮询 |
| `Export/VideoExportAdapter.cs` | `VeCtl`：VideoExport 适配器（原 `AutoExport` 嵌套类） |
| `Export/CinemaMode.cs` | 清场（原 `AutoExport.Cinema.cs` 的清场部分） |
| `Export/ReshadePreset.cs` | ReShade 只读探针 |
| `Export/ClothesCatalog.cs` | 衣物部件目录 |
| `Export/OutfitCatalog.cs` | 服装槽位目录 |
| `UI/FadeOverlay.cs` | 黑场叠层 |
| `Export/AutoExport.State.cs` | **改名**：原 `AutoExport.Cinema.cs` 剩下的状态/日志部分 |

**删除**：`Export/AutoExport.Video.cs`（内容已并入 `VideoExportAdapter.cs` + `ProcRunner.cs`）、上表第 4 类死代码。

**改写调用点**：约 120 处 `KKPEHeightLockPlugin.<ConfigEntry>` → `Cfg.<ConfigEntry>`；
`ApplyFade/SetFadeBlack/DrawFadeOverlay` → `FadeOverlay.Set/Draw`；
`HumanSize/FileSize/IsMp4Finalized/SafeName/TryMove` → `Files.*`；
`FfmpegPath/RunProcess/Q` → `ProcRunner.Ffmpeg/Run/Quote`；
`AutoExport.ClothesKind*` → `ClothesCatalog.*`；`AutoExport.RandomOutfit/AvailableOutfits/OutfitName` → `OutfitCatalog.*`；
`AutoExport.VeCtl.Ready` → `VeCtl.Ready`；`EnterCinemaMode/EnforceCinemaMode/RestoreImgui/ExitCinemaMode` → `CinemaMode.Enter/Enforce/RestoreImgui/Exit`。

**注释处理**：新文件只留「为什么」（引擎坑、时序要求），删掉复述代码的注释；
原文件里的历史踩坑注释保留 —— 那些是调试成本换来的，删了才是损失。

**规模**：`src` 由 51 个文件 13 707 行 → 59 个文件 13 696 行。行数只降 11 行 —— 目的是「职责归位」，不是「删到最少」；真正的减法在死代码（约 60 行）与重复注释上，其余是搬运。

---

## 6. 怎么验证（本机没有 MSBuild / 游戏 DLL）

无法编译，所以用三层静态校验，脚本在 `.workbuddy/tools/`：

```bash
py .workbuddy/tools/csharp_syntax_check.py     # tree-sitter 解析，0 个 ERROR/MISSING 节点
py .workbuddy/tools/check_cfg_symbols.py       # 每个 Cfg.X 都有声明
py .workbuddy/tools/check_extracted_symbols.py # 拆出去的 9 个类，调用点无悬空成员
```

之后仍建议在有游戏环境的机器上 `dotnet build` 复核一次（语义层的东西只有编译器能保证）。

---

## 7. 下一步（本次未做，避免无编译器下的高风险重写）

1. **`ExportOne` 策略化**：把 12 段「if 开关 → try → yield」抽成 `ICardStage`
   （`LoadStage` / `ReplaceStage` / `ClothesStage` / `FxStage` / `CaptureStage`…），
   `ExportOne` 变成 `foreach (stage in BuildStages(o)) yield return stage.Run(ctx)`。
   加一个准备步骤 = 新增一个类，不再改主流程（真正落实 OCP）。
2. **`SceneTools`（1000 行）按对象类型拆**：`item`（球体/遮挡）、`material`（去码/过曝/透明）、`light`。
3. **`AutoExport` 的静态可变态收敛成 `BatchContext` 实例**：现在 `Running/Paused/Segments/...`
   都是全局静态，跨批次只能靠 `Finish()` 手工清零，容易漏。
4. **`SkinMaterialCache` 的反射桥（`Me`）** 独立成 `MaterialEditorBridge`，便于单测。
