# 批量导出参数与排查

## 角色卡

勾选场景后到「角色卡」页选择主卡和次卡。「数字优先」仍从列表第一个编号开始。「随机」按场景平衡首张次卡的使用次数。

- 没有主卡时，首个显示角色使用本场景抽出的次卡。有主卡时，第一个显示角色用主卡，只有实际用了次卡的场景才计入次卡分布。
- 默认开启隐藏角色替换，隐藏槽复用首个显示角色的卡。即使隐藏槽排在前面，或者中途还有别的显示角色，也不改变这个选择。该规则覆盖所有初始隐藏槽，不推断不同人物之间的剧情关系。
- [CardDistribution](../src/Export/CardDistribution.cs) 从使用最少的次卡中等概率抽取。其余显示角色独立随机，可以重复。只有成功落盘的场景计一次。暂停重试保留首卡，续导从清单恢复计数。
- 固定 20 张有效次卡并且每个场景都使用次卡时，100 个场景每卡 5 次，77 个场景有 17 张各 4 次、3 张各 3 次。中途增删卡、替换失败和旧清单缺少计数时，分布可能不同。

## 部件隐藏

在第五页点击「编辑 INI」打开 BepInEx/config/kk_scenecardfittingtoolkit_hide_rules.ini。保存后下次清场自动读取，也可手动重新加载。项目 HideRules.ini 只用于首次生成和读取失败时的回退。已有配置不会被覆盖。

[Item] 按树节点名称隐藏道具，独立于其他开关。[Sphere] 跟随去球开关，[Capsule]、[Text]、[Censor] 跟随去码开关。每条名称规则单独一行，支持 equals、prefix、contains 和 glob。glob 匹配整个名字，忽略大小写，星号代表零个或多个字符，问号代表一个字符。例如：

```ini
[Item]
glob = helper_*_?
```

## 全局皮肤

皮肤选择器从 UserData/chara/female 选择角色卡。151579669_p3.png 是角色格式的皮肤模板，继续沿用原皮肤缓存和应用流程。工作室 Female List 隐藏 DefaultData/chara/female 下的官方卡，保留用户卡、男角色和服装列表。

### 全局材质(测试版)

要复制整个节点，在 MaterialEditor 找到 o_bra_a 等 Renderer 标题行。点 Export UVs 左侧的 Copy，检查名称、子网格数和材质槽数，再按下方第 2 步保存。下方材质行的 Copy 仍只保存单层。

整组预设把底层写入 SMT，在预览目录另存 .layers.xml，记录源队列、其余层和附加层透明度。迁移时一起复制。只应用到所选部件内子网格数量相同的 Renderer，按顺序替换其材质槽，额外层绘制在最后一个子网格上。若部件有多个匹配节点，会一起处理。只迁移细节法线，GlassRamp 等专用贴图和光照差异会影响复现效果。

在选择窗口点击「删除」并确认，可移除预设和预览图，同时清空引用它的部件设置。删除前会将材质库、对应配套文件备份至 BepInEx/config/MaterialBackups。

场景卡及角色卡选择器的搜索、全选、清空、反选只作用于当前目录及其子目录。有搜索词时仅处理匹配项，其他目录的勾选保持不变。

#### 单层材质与通用操作

1. 在工作室载入角色，按需穿上服装卡。在 MaterialEditor 选中具体材质并点击 Copy Edits。弹窗显示本次保存的着色器、质感参数与颜色数量，以及细节法线和缩放信息。若没有自动弹窗，可在「全局皮肤」中点「保存已复制的材质…」。手动入口只能读取剪贴板的编辑记录。
2. 输入名称。预览图可用系统截图后按 Ctrl + V 或点「粘贴预览图」。点击「确认保存」。同名时须再次确认覆盖，不粘贴新图片会保留原图。取消保存不影响原本的 Copy Edits。
3. 在「全局皮肤 → 全局材质(测试版)」选择服装部件或饰品，点击「选择材质…」，在置顶窗口中搜索并点击预览图。饰品覆盖全部饰品槽。预设共用 KKS ShaderManagementTool 2.2 的 BepInEx/plugins/ShaderManagementTool.sav，预览图在 BepInEx/config/MaterialPreviews。只使用本机可信存档。
4. 每行的「替换颜色」独立生效，默认关闭。打开时复制支持的颜色 RGB，保留目标透明度。点击「应用到选中角色」可立即应用。预览和导出使用各自启动时的设置。关闭开关或清除只影响下一次应用，已被改过的实例可重载恢复。

| 项目 | 保存和应用规则 |
|---|---|
| 着色器 | Copy 弹窗记录当前着色器。目标环境须安装相应着色器。单层复制保留目标渲染队列。 |
| 质感 | 根据可用属性保存光滑度、粗糙度、金属度、高光、反射、各向异性、阴影、边缘光及背光等独立数值。具体名单见 src/Game/PartMaterials.cs 的 Surface。 |
| 细节法线 | 只接收 NormalMapDetail 的编辑贴图和 X/Y 缩放，并保留强度参数。没有图片时沿用目标细节法线。保持目标偏移。 |
| 可选颜色 | 主色、高光、反射、阴影、边缘光、背光等兼容属性。不同着色器对相同色值的显示可能不同。 |
| 不迁移 | 主贴图、遮罩、MatCap、普通法线、叠加图、线条图等其他图片、关联参数与 UV 变换，以及身体专属参数、透明裁切和渲染状态。 |

工具箱保存和读取时都筛选属性。原 ShaderManagementTool 自己的 Save Preset 保持原行为。不同着色器不会自动转换贴图通道，依赖专用贴图的外观无法完全复现。

### 皮肤与鞋袜

全局皮肤同时处理 Material Editor 的编号副本。例如 animfriend 05 的 cf_m_face_00.MECopy1 会和原脸一起应用模板。可用日志中的 [皮肤副本] 对比实际与目标 shader。

启用鞋袜 KKLT 后，重新显示角色会立即同步腿片，延迟三帧再次同步。


模板可直接选卡，清除后停用。模板只覆盖 MaterialEditor 中有编辑记录的属性。不同角色的未编辑属性、灯光方向和颜色、环境光、Bloom、曝光与 ReShade 都可能影响最终亮度。

本机历史日志中有 592 条角色灯调整记录，其中 550 条结果为 0.85，其他记录低至 0.10。同一场景可能记录多次。这证实上限会保留暗场景，无法据此把所有差异归因于角色灯。三次应用零材质的记录来自没有 female 的场景。

| 选项 | 默认与范围 | 工作方式 |
| --- | --- | --- |
| 录制前检查皮肤亮度 | 开 | 预览和导出在开录前采一帧。查 BepInEx/LogOutput.log 的 `[肤色]`、场景文件名和角色 key。只报告，不改灯光。 |
| 光照下限、光照上限 | 0.75、0.9 | 配置全局皮肤后，将角色灯限制在区间内，区间内保持原值。0 关闭对应限制，下限高于有效上限时以上限为准。 |
| P-MODMAP 点光上限 | 0.9 | 独立限制 P-MODMAP 节点及子级的点光，0 关闭。录制开始后的 Timeline 仍可改变灯光。 |
| 鞋袜独立腿部材质使用 KKLT/Skin | 关 | 鞋内腿部保留原主贴图。鞋袜和连裤袜中的 o_thigh_L、o_thigh_R、DoNotEidt_cf_m_body、DoNotEdit_cf_m_body 复制角色身体的 KKLT 参数与贴图。多材质网格仅按材质名匹配。 |
| 尾巴和腰饰透明度 | 1 | 1 保留原样，0.5 半透明，0 全透明。按 ao_waist 分类、a_n_waist 挂点或尾巴名称匹配。腰带等其他腰饰也会受影响。处理结果见 `[鞋腿]` 和 `[腰饰]`。 |

[亮度检测](../src/Game/SkinExposure.cs) 用独立深度缓冲区标识身体和脸部网格，从 Unity 画面取对应像素。每个角色至少 32 个内部采样点，按 RGB 加权亮度的中位数判断，低于 0.18 报偏暗，高于 0.90 报偏亮。阈值是初始经验值。透明遮挡、裁切贴图、特殊材质、预览界面与后处理可能产生误差。它不检查整段成片，也不保证包含 Present 阶段的 ReShade。样本不足时先检查角色是否入镜和材质名。

其他材质保留待复核。尤其要检查鞋面和腿共用同一材质、特殊 UV、无标准名称的腰饰和不支持透明的 shader。先用预览核对，避免大批量误处理。

## 导出设置

- **录制速度**默认为 1，可调 0.1 到 4。输入 0.8 后，Timeline 原始速度再乘 0.8，VideoExport 采集与编码帧率不变。Unity 每帧模拟步长为倍率除以 fps，动骨也按这个步长推进。有效时长优先取 Timeline 运行时估算，回退到卡片时长。没有 Timeline 的场景保持时长下限。
- 目标秒数为 `max(原播放秒数 / 倍率, 时长下限) + 2 × 淡入淡出秒数`。原片 10 秒、60 fps、下限 5 秒、淡入淡出为 0 时，0.8× 对应 12.5 秒、750 帧。头尾各加 1 秒则为 870 帧。没有额外处理音频变速。
- **MP4** 默认为 H.264，选择 H.265 后通过 VideoExport 的 MP4Extension 配置编码。实际硬件加速遵循 VideoExport 能力与设置。定稿和续导检查 avc1/avc3 或 hvc1/hev1 标记，编码不匹配的片段不复用。流复制合并失败时按选项使用 libx264 或 libx265。改变速度、角色或画面参数后，若要全部重录，请关闭续导或换输出目录。

## ReShade 和 DX12

本机 ReShade.log 显示 CharaStudio 使用 D3D11 且已注册 OpenNR。amd-nr.ini 选择 danielblnc，amd-nr.log 显示 RX 7800 XT、danielblnc 0.6.0 和插件自建 D3D12 设备。插件的桥接设备不能证明游戏在用 DX12。

[OpenNR-ReShade 安装说明](https://github.com/zmodelerlover/OpenNR-ReShade#what-you-need)将 Mochizuki 限定到 RX 9000。本机建议保留 danielblnc。受支持机器需要启用完整附加组件支持的 ReShade 6.x，通过 OpenNR 安装器部署 MochizukiNrRuntime.dll 和 dlssnr-amd 目录，在 Home → Add-ons → OpenNR → NR runtime 选择 mochizuki，重启后检查 mochizuki_nr.log。首启构建网络时可能需要等待约一分钟。现有 KKReshade.addon 负责截图，不用修改工具箱的截图选项。

本机 UnityPlayer 版本是 2019.4.9。[Unity 2019.4 启动参数](https://docs.unity3d.com/2019.4/Documentation/Manual/PlayerCommandLineArguments.html)列出 Windows 的 `-force-d3d12`。可在游戏目录临时试运行以下命令。

```powershell
.\CharaStudio.exe -force-d3d12 -logFile .\studio-dx12-test.log
```

检查引擎日志里的实际图形设备，再核对 Studio 场景、ReShade、KKReshade 截图和 VideoExport 成片。无法启动或截图异常时去掉该参数，或用 `-force-d3d11`。2026-12-15 在 RX 7800 XT 上实测，Unity 成功初始化 D3D12 12.1，随后在 D3D12Core 崩溃。移除本地 ReShade 代理后仍然复现，已恢复原文件。建议保留 D3D11。OpenNR 官方优先推荐 D3D11。

## 离线回归

在游戏目录下构建部署后，运行 `test/SceneMatching.ps1` 检查本机隐藏规则、角色材质副本、腿片和地图点光名称。Aston 的 DoNotEdit 腿片由 CopyChaBodyMat 监听，改主贴图前必须同步 customMatBody，否则插件会重置身体和腿片。验证时应等待数帧再比较身体和腿片的 shader 与主贴图。

从仓库根运行 `test/ExportLogic/run.ps1`，通过真实 FFmpeg 片段检查编码标识、合并、续导、多人分配、隐藏角色复用、变速帧数与短卡循环。该测试不启动游戏。实际录制、界面和材质仍需 CharaStudio 回归。
