# 批量导出参数与排查

## 角色卡

勾选场景后到「角色卡」页选择主卡和次卡。「数字优先」仍从列表第一个编号开始。「随机」按场景平衡首张次卡的使用次数。

- 没有主卡时，首个显示角色使用本场景抽出的次卡。有主卡时，第一个显示角色用主卡，只有实际用了次卡的场景才计入次卡分布。
- 开启隐藏角色替换时，隐藏槽复用首个显示角色的卡。即使隐藏槽排在前面，或者中途还有别的显示角色，也不改变这个选择。该规则覆盖所有初始隐藏槽，不推断不同人物之间的剧情关系。
- [CardDistribution](../src/Export/CardDistribution.cs) 从使用最少的次卡中等概率抽取。其余显示角色独立随机，可以重复。只有成功落盘的场景计一次。暂停重试保留首卡，续导从清单恢复计数。
- 固定 20 张有效次卡并且每个场景都使用次卡时，100 个场景每卡 5 次，77 个场景有 17 张各 4 次、3 张各 3 次。中途增删卡、替换失败和旧清单缺少计数时，分布可能不同。

## 全局皮肤

模板可直接选卡，清除后停用。模板只覆盖 MaterialEditor 中有编辑记录的属性。不同角色的未编辑属性、灯光方向和颜色、环境光、Bloom、曝光与 ReShade 都可能影响最终亮度。

本机历史日志中有 592 条角色灯调整记录，其中 550 条结果为 0.85，其他记录低至 0.10。同一场景可能记录多次。这证实上限会保留暗场景，无法据此把所有差异归因于角色灯。三次应用零材质的记录来自没有 female 的场景。

| 选项 | 默认与范围 | 工作方式 |
| --- | --- | --- |
| 录制前检查皮肤亮度 | 开 | 预览和导出在开录前采一帧。查 BepInEx/LogOutput.log 的 `[肤色]`、场景文件名和角色 key。只报告，不改灯光。 |
| 固定角色灯为上限值 | 关 | 配置了全局皮肤且上限大于 0 时可用。开启后同时提高较暗的角色灯，保留场景灯和环境光。Timeline 后续仍可改变灯光。 |
| 鞋内独立腿部材质使用 KKLT/Skin | 关 | 仅检查 shoes 系列槽，识别独立 leg、calf、thigh、skin、body 等名称。多材质网格只按材质名匹配。优先复制角色现有 KKLT 身体参数并保留鞋腿主贴图。找不到 shader 时跳过。 |
| 尾巴和腰饰透明度 | 1 | 1 保留原样，0.5 半透明，0 全透明。按 ao_waist 分类、a_n_waist 挂点或尾巴名称匹配。腰带等其他腰饰也会受影响。处理结果见 `[鞋腿]` 和 `[腰饰]`。 |

[亮度检测](../src/Game/SkinExposure.cs) 用独立深度缓冲区标识身体和脸部网格，从 Unity 画面取对应像素。每个角色至少 32 个内部采样点，按 RGB 加权亮度的中位数判断，低于 0.18 报偏暗，高于 0.90 报偏亮。阈值是初始经验值。透明遮挡、裁切贴图、特殊材质、预览界面与后处理可能产生误差。它不检查整段成片，也不保证包含 Present 阶段的 ReShade。样本不足时先检查角色是否入镜和材质名。

其他材质保留待复核。尤其要检查鞋面和腿共用同一材质、特殊 UV、无标准名称的腰饰和不支持透明的 shader。先用预览核对，避免大批量误处理。

## 导出设置

- **录制速度**默认为 1，可调 0.1 到 4。选择 0.8× 后，Timeline 原始速度再乘 0.8，VideoExport 采集与编码帧率不变。Unity 每帧模拟步长为倍率除以 fps，动骨也按这个步长推进。有效时长优先取 Timeline 运行时估算，回退到卡片时长。没有 Timeline 的场景保持时长下限。
- 目标秒数为 `max(原播放秒数 / 倍率, 时长下限) + 2 × 淡入淡出秒数`。原片 10 秒、60 fps、下限 5 秒、淡入淡出为 0 时，0.8× 对应 12.5 秒、750 帧。头尾各加 1 秒则为 870 帧。没有额外处理音频变速。
- **MP4** 默认为 H.264，选择 H.265 后通过 VideoExport 的 MP4Extension 配置编码。实际硬件加速遵循 VideoExport 能力与设置。定稿和续导检查 avc1/avc3 或 hvc1/hev1 标记，编码不匹配的片段不复用。流复制合并失败时按选项使用 libx264 或 libx265。改变速度、角色或画面参数后，若要全部重录，请关闭续导或换输出目录。

## ReShade 和 DX12

本机 ReShade.log 显示 CharaStudio 使用 D3D11 且已注册 OpenNR。amd-nr.ini 选择 danielblnc，amd-nr.log 显示 RX 7800 XT、danielblnc 0.6.0 和插件自建 D3D12 设备。插件的桥接设备不能证明游戏在用 DX12。

[OpenNR-ReShade 安装说明](https://github.com/zmodelerlover/OpenNR-ReShade#what-you-need)将 Mochizuki 限定到 RX 9000。本机建议保留 danielblnc。受支持机器需要启用完整附加组件支持的 ReShade 6.x，通过 OpenNR 安装器部署 MochizukiNrRuntime.dll 和 dlssnr-amd 目录，在 Home → Add-ons → OpenNR → NR runtime 选择 mochizuki，重启后检查 mochizuki_nr.log。首启构建网络时可能需要等待约一分钟。现有 KKReshade.addon 负责截图，不用修改工具箱的截图选项。

本机 UnityPlayer 版本是 2019.4.9。[Unity 2019.4 启动参数](https://docs.unity3d.com/2019.4/Documentation/Manual/PlayerCommandLineArguments.html)列出 Windows 的 `-force-d3d12`。可在游戏目录临时试运行以下命令。

```powershell
.\CharaStudio.exe -force-d3d12 -logFile .\studio-dx12-test.log
```

检查引擎日志里的实际图形设备，再核对 Studio 场景、ReShade、KKReshade 截图和 VideoExport 成片。无法启动或截图异常时去掉该参数，或用 `-force-d3d11`。目前未实测 DX12 启动，未修改启动配置。OpenNR 官方优先推荐 D3D11。

## 离线回归

从仓库根运行 `test/ExportLogic/run.ps1`，通过真实 FFmpeg 片段检查编码标识、合并、续导、多人分配、隐藏角色复用、变速帧数与短卡循环。该测试不启动游戏。实际录制、界面和材质仍需 CharaStudio 回归。
