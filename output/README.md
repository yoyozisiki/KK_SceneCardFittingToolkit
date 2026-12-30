# Scene Card Fitting Toolkit 3.7.0

O/P 连续按键会按顺序逐张切换，非导出时 Esc 取消尚未执行的切换。工具箱读卡时自动修正解码器 GUID 大小写。男角色未指定解码器且自身有 BP 定位约束时使用已安装的 BP SoS。全局换肤后服装遮罩跟随穿脱状态。安装包不含 BP 模型。

当定位约束需要 BP 目标骨时，缺失的 bp.sac_innie、bp.sac_innie_nt 和 bp.sac_clit2 可使用 BP.innie，缺失的 bp.profundis_nt 可使用 BP.profundis。换入女卡未指定型号时沿用场景的 BP 女体。兼容型号可能与原作外观不同。

未指定女体的换入卡可继承场景实际加载的 BP 型号，包括已安装的 SAC 和 NT 变体。场景或次卡列表中的“清空”会清除该列表所有目录的勾选。

原生读卡不受影响，身高锁仅作用于替换的女角色。社团服装使用第 6 号槽。H Anim#63 换人时若缺少定位骨骼，工具箱可使用本机已安装的 BP.innie 模型恢复自动定位。安装包不含该模型。

关闭游戏和工作室，解压完整安装包，双击 run.bat。程序会在上级目录查找 CharaStudio.exe，找不到时请选择包含它的游戏根目录。也可以将游戏目录拖到 run.bat 上。

安装程序先核对 payload.sha256，再安装缺少的组件。已有同名依赖和配置会保留。更新工具箱 DLL 和监控脚本前会备份到游戏目录的 _backup/SCT-时间戳。若提示已有不同版本，请留意 MaterialEditor 5.0 和 ShaderManagementTool 2.2 的兼容性。监控脚本另需 Python。

在工作室的 MaterialEditor 找到 Renderer 标题行，点 Export UVs 左侧的 Copy，输入名称，按需 Ctrl+V 粘贴预览图并确认。到场景卡批量导出 → 全局皮肤 → 全局材质(测试版) 选择部件和预设。单个材质行的 Copy 只保存该层。

安装包不含个人存档、卡片、角色服装资源和着色器 zipmod。复现胶衣要另有 Goo 和 Shader Forge/toon_glasses_lod0。ReShade 为选装项。旧版 AccStateSync 与 JetPack 放在 Optional，默认不启用。如确需旧版且没有 ClothesLoadOption 冲突，可执行 run.bat -WithAccStateSync。

## 从源码打包

先用 .NET SDK 执行 dotnet build -c Release，再执行 ./publish.ps1。游戏根目录默认取项目的上级，也可在编译时传入 -p:GameDir=路径，打包时传入 -GameDir 路径。需要旧版可选项时给打包脚本传入 -LegacyPlugins 旧版插件目录。每次重新编译后重新打包，以更新校验清单。

二进制和生成的清单沿用项目约定，仅随发布包分发。请保留各依赖的许可证并核对再分发权限。安装器仅处理清单列出的文件。
