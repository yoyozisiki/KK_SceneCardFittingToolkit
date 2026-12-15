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

全局皮肤同时处理 Material Editor 的编号副本。例如 animfriend 05 的 cf_m_face_00.MECopy1 会和原脸一起应用模板。可用日志中的 [皮肤副本] 对比实际与目标 shader。

全局皮肤页的「柔光高光」在预览和导出时处理所有女性角色的头发、服装、鞋和饰品。也可选中女性或导入的道具，按「套用到选中的女性或导入道具」。切换参数后需重新套用。材质改动只在当前场景实例上生效，不写入原角色卡或 Material Editor 存档。

通用预设以 KKSUTS 的 KKUTSclothes 为基础，使用两段染色阴影、轮廓光和运行时生成的 MatCap。发片使用横向高光，普通织物使用较宽的反射。主贴图提供补光，不需要专用通道贴图。暗部补光默认 0.32，高光默认 0.44，均可在 0 到 1 之间调整。透明队列或缺失该着色器时使用 Standard 回退。身体、脸和鞋袜的独立皮肤覆盖材质不参加全局衣发替换。启用鞋袜 KKLT 后，重新显示角色会立即同步腿片，延迟三帧再次同步。

## PMX 导入和角色外观

- [PoeraWork/AssetImport](https://github.com/PoeraWork/AssetImport) 的 KKS 版可用左 Alt + I 导入 PMX 2.0。保留 textures 子目录，选择 PMX / VMD preset，比例从 1 开始。保持 Material per Renderer 关闭，否则改版跳过所有源材质和贴图。PMX 读入时已将模型单位乘以 0.0832。等待 Textures ready 后再保存或套材质。已有的旧版导入道具需要从源文件重新导入。
- MMDD 3.0 播放道具动画时使用 Load VMD Advanced 和 AssetImport PMX Auto。原生导入道具的骨架、物理、形态和映射详见[改版使用指南](https://github.com/PoeraWork/AssetImport/blob/main/docs/PMX-SUPPORT.md)。
- 若需要沿用场景中女性角色的动作，在「角色卡」扫描 UserData/chara 下的 PMX，选择文件并点击「应用到当前场景的女性角色」，或执行预览和导出。点击「关闭 PMX」恢复。该选项对场景里的所有女性生效。
- 外观替换是工具箱独立的实验功能。保留场景角色驱动动画，以标准日文骨骼名匹配躯干、四肢和手指，其他骨骼跟随已匹配的祖先。支持 PMX 2.0 与同目录内的 PNG/JPEG，不转换成原生角色卡，不复现完整的 PMX 物理、表情、衣装槽和 VMD 映射。换装或重载角色后需重新套用。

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
