using System;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 全部配置项与 BepInEx 绑定（含旧版值迁移、路径自愈）。
    /// 插件壳只管生命周期，配置一律走 Cfg.*。
    /// </summary>
    internal static class Cfg
    {
        internal static ConfigEntry<string> BoneName;
        internal static ConfigEntry<bool> Enabled, TimelineAudioSync;
        internal static ConfigEntry<KeyboardShortcut> ToggleKey;
        internal static ConfigEntry<KeyboardShortcut> CancelQueueKey;
        internal static ConfigEntry<KeyboardShortcut> PauseKey;
        internal static ConfigEntry<KeyboardShortcut> MaterialPasteKey;
        internal static ConfigEntry<KeyboardShortcut> MaterialCloseKey;
        internal static ConfigEntry<KeyboardShortcut> SceneFolderKey;
        internal static ConfigEntry<KeyboardShortcut> CardFolderKey;

        internal static ConfigEntry<BodyLockMode> LockMode;

        // 场景加载自动替换角色
        internal static ConfigEntry<bool> AutoReplaceOnLoad;
        internal static ConfigEntry<bool> ReplaceFemaleOnLoad;
        internal static ConfigEntry<bool> ReplaceMaleOnLoad;
        internal static ConfigEntry<string> FemaleCardPath;
        internal static ConfigEntry<string> MaleCardPath;
        internal static ConfigEntry<KeyboardShortcut> ReplaceKey;

        // 场景工具:去无用球体 / 去码
        internal static ConfigEntry<bool> AutoRemoveSpheres;
        internal static ConfigEntry<bool> AutoDecensor;

        // 场景播放器(ScenePlayer 复刻)
        internal static ConfigEntry<string> SceneDir;
        internal static ConfigEntry<string> RandomFemaleDir;
        internal static ConfigEntry<string> RandomMaleDir;
        internal static ConfigEntry<bool> RetainHeightOnRandom;

        // 场景卡切换 / 覆盖保存快捷键
        internal static ConfigEntry<bool> ShortcutReplaceFemale;
        internal static ConfigEntry<KeyboardShortcut> PrevSceneKey;
        internal static ConfigEntry<KeyboardShortcut> NextSceneKey;
        internal static ConfigEntry<KeyboardShortcut> OverwriteSceneKey;
        internal static ConfigEntry<int> OverwriteKeyVersion;

        // 替换角色时保留原场景状态
        internal static ConfigEntry<bool> PreservePoseOnReplace;
        internal static ConfigEntry<bool> PreserveClothesOnReplace;

        // UI 缩放
        internal static ConfigEntry<float> UIScale;

        // 界面语言
        internal static ConfigEntry<UiLang> UiLanguage;

        internal static ConfigEntry<string> ExportSceneDir;
        internal static ConfigEntry<string> ExportFemaleCard;
        // 次角色卡：多选列表（| 分隔，顺序 = 编号顺序），主卡只替换第一个 female
        internal static ConfigEntry<string> ExportSubCards;
        internal static ConfigEntry<bool> ExportSubRandom;
        // 场景卡列表的界面状态（当前目录 / 滚动位置 / 上次点开的卡），纯记忆用
        internal static ConfigEntry<string> ExportTreeDir;
        internal static ConfigEntry<float> ExportTreeScroll;
        internal static ConfigEntry<string> ExportTreeSel;
        internal static ConfigEntry<string> ExportOutputDir;
        internal static ConfigEntry<bool> ExportReplaceFemale;
        // 隐藏角色也换卡（关掉只换显示中的，内存省一半以上）
        internal static ConfigEntry<bool> ExportReplaceHidden;
        internal static ConfigEntry<bool> LimbRetarget, ExportArmCheck, FixBustAttraction, TestContactFit, InheritHiddenTeeth;
        internal static ConfigEntry<float> HeadContactDistance, PelvisContactDistance;
        internal static ConfigEntry<bool> ExportShapeFromScene;
        internal static ConfigEntry<bool> ExportBustFromScene;
        internal static ConfigEntry<bool> ExportBoneFromScene;
        internal static ConfigEntry<bool> ExportLockHeight;
        internal static ConfigEntry<bool> ExportDecensor;
        internal static ConfigEntry<bool> ExportRemoveSpheres;
        internal static ConfigEntry<float> ExportMinSeconds;
        internal static ConfigEntry<float> ExportFadeSeconds;
        internal static ConfigEntry<float> ExportTimelineSpeed, ExportWaistAlpha;
        internal static ConfigEntry<bool> ExportAuditSkin, ExportShoeLegSkin, ExportH265;
        internal static ConfigEntry<int> ExportFps;
        internal static ConfigEntry<int> ExportOutfit;
        internal static ConfigEntry<string> ExportClothesParts;
        internal static ConfigEntry<int> ExportResizeWidth;
        internal static ConfigEntry<int> ExportResizeHeight;
        internal static ConfigEntry<bool> ExportMerge;
        internal static ConfigEntry<bool> ExportKeepSegments;
        internal static ConfigEntry<bool> ExportResume;
        // 外部监控用哪个 Python（留空 = 自动找 pythonw.exe / python.exe / 常见安装目录）
        internal static ConfigEntry<string> ExportWatchPython;
        internal static ConfigEntry<bool> ExportUncapFps;
        internal static ConfigEntry<int> ExportStartupDelay;
        internal static ConfigEntry<float> ExportReplaceSettle;
        /// <summary>male 半透明：0 = 不处理，0~1 = 透明度（越小越透）。</summary>
        internal static ConfigEntry<float> ExportMaleAlpha;
        /// <summary>male 半透明总开关：关掉就完全不碰 male 的材质。</summary>
        internal static ConfigEntry<bool> ExportMaleAlphaEnabled;
        /// <summary>角色光照亮度上限（0 = 不处理；仅应用全局皮肤时生效）。</summary>
        internal static ConfigEntry<float> ExportClampCharLight, ExportMinCharLight, ExportModMapLightMax;
        /// <summary>全局 female 皮肤卡（相对 UserData 或绝对路径；空 = 不应用）。</summary>
        internal static ConfigEntry<bool> ExportOriginalSkin;
        internal static ConfigEntry<string> ExportGlobalSkinCard;
        internal static readonly ConfigEntry<bool>[] PartColors = new ConfigEntry<bool>[PartMaterials.Keys.Length];
        internal static readonly ConfigEntry<string>[] PartCards = new ConfigEntry<string>[PartMaterials.Keys.Length];
        /// <summary>裙子/腿穿模：角色自身碰撞体半径倍率（1 = 不处理）。</summary>
        internal static ConfigEntry<float> ExportSkirtColliderScale;
        /// <summary>参与放大的骨骼关键字（逗号分隔）。</summary>
        internal static ConfigEntry<string> ExportSkirtColliderBones;
        /// <summary>导出前关掉工作室的泛光（System → 画面效果 → 泛光）。</summary>
        internal static ConfigEntry<bool> ExportRemoveBlur;
        internal static ConfigEntry<bool> ExportRemoveBloom;

        private static ManualLogSource _log;

        /// <summary>声明并绑定全部配置项。</summary>
        internal static void Bind(ConfigFile config, ManualLogSource log)
        {
            _log = log;
            BoneName = config.Bind("General", "BoneName", "cf_n_height",
                "要自动锁定缩放的身高骨骼名(在 cf_j_root 下)。变体如 cf_n_heightD / cf_n_heightE 也可填。");
            Enabled = config.Bind("General", "Enabled", true,
                "是否启用本插件功能。");
            ToggleKey = config.Bind("General", "ToggleKey", new KeyboardShortcut(KeyCode.F10),
                "在游戏内切换启用开关的快捷键。");
            LockMode = config.Bind("General", "LockMode", BodyLockMode.HeightOnly,
                "身材锁定模式:\n" +
                "HeightOnly = 仅锁定工具箱换过的女角色的身高骨骼缩放(cf_n_height),不保留身材参数\n" +
                "ShapeOnly = 变更角色时只保留体型滑块(身高/三围等 shapeValueBody)\n" +
                "AllBody = 变更角色时保留全部体型参数(体型滑块 + 胸部软硬度 + 骨架类型)");

            AutoReplaceOnLoad = config.Bind("SceneReplace", "AutoReplaceOnLoad", false,
                "仅在工具箱播放器面板读卡后自动替换角色。");
            ReplaceFemaleOnLoad = config.Bind("SceneReplace", "ReplaceFemaleOnLoad", true,
                "自动替换时是否替换女角色(需 AutoReplaceOnLoad 开启)。");
            ReplaceMaleOnLoad = config.Bind("SceneReplace", "ReplaceMaleOnLoad", true,
                "自动替换时是否替换男角色(需 AutoReplaceOnLoad 开启)。");
            FemaleCardPath = config.Bind("SceneReplace", "FemaleCardPath", "",
                "女角色替换卡路径(角色卡 .png 文件)。留空 = 不替换女角色。");
            MaleCardPath = config.Bind("SceneReplace", "MaleCardPath", "",
                "男角色替换卡路径(角色卡 .png 文件)。留空 = 不替换男角色。");
            ReplaceKey = config.Bind("SceneReplace", "ReplaceKey", new KeyboardShortcut(KeyCode.F11),
                "在游戏内手动触发一次按性别替换角色的快捷键。");

            AutoRemoveSpheres = config.Bind("SceneTools", "AutoRemoveSpheres", false,
                "仅在工具箱播放器面板读卡后自动隐藏无用球体(灯光/阴影辅助球)。");
            AutoDecensor = config.Bind("SceneTools", "AutoDecensor", false,
                "仅在工具箱播放器面板读卡后自动去码(移除马赛克/圣光材质)。");

            SceneDir = config.Bind("ScenePlayer", "SceneDir", "UserData/studio/scene",
                "场景播放器扫描的场景目录(默认 UserData/studio/scene)。");
            RandomFemaleDir = config.Bind("ScenePlayer", "RandomFemaleDir", "",
                "随机替换女角色卡的目录。留空 = 用 UserData/chara/female。");
            RandomMaleDir = config.Bind("ScenePlayer", "RandomMaleDir", "",
                "随机替换男角色卡的目录。留空 = 用 UserData/chara/male。");
            RetainHeightOnRandom = config.Bind("ScenePlayer", "RetainHeightOnRandom", true,
                "随机替换女角色时保留原身高(防穿模)。");
            CancelQueueKey = config.Bind("Shortcuts", "CancelQueueKey", new KeyboardShortcut(KeyCode.Escape), "取消排队切卡");
            PauseKey = config.Bind("Shortcuts", "PauseKey", new KeyboardShortcut(KeyCode.Escape), "暂停 / 继续预览或导出");
            MaterialPasteKey = config.Bind("Shortcuts", "MaterialPasteKey", new KeyboardShortcut(KeyCode.V, KeyCode.LeftControl), "材质窗口中粘贴预览图");
            MaterialCloseKey = config.Bind("Shortcuts", "MaterialCloseKey", new KeyboardShortcut(KeyCode.Escape), "关闭材质窗口");
            SceneFolderKey = config.Bind("Shortcuts", "SceneFolderKey", new KeyboardShortcut(KeyCode.Mouse0, KeyCode.LeftControl), "整组选中或取消场景卡");
            CardFolderKey = config.Bind("Shortcuts", "CardFolderKey", new KeyboardShortcut(KeyCode.Mouse0, KeyCode.LeftControl), "多选时整组加入次角色卡");
            ShortcutReplaceFemale = config.Bind("ScenePlayer", "ShortcutReplaceFemale", false,
                "快捷键切换场景时执行替换预览的完整流程，不录制。");
            PrevSceneKey = config.Bind("ScenePlayer", "PrevSceneKey", new KeyboardShortcut(KeyCode.O),
                "切换到当前场景卡同文件夹内的上一张。");
            NextSceneKey = config.Bind("ScenePlayer", "NextSceneKey", new KeyboardShortcut(KeyCode.P),
                "切换到当前场景卡同文件夹内的下一张。");
            OverwriteSceneKey = config.Bind("ScenePlayer", "OverwriteSceneKey",
                new KeyboardShortcut(KeyCode.Y, KeyCode.LeftControl),
                "覆盖保存当前场景卡：写回加载时那张 .png（场景数据、镜头、缩略图一起更新），"
                + "覆盖前自动备份成 *.png.bak。只在认得出当前卡路径时生效。\n"
                + "默认 Ctrl+Y —— 别用 Ctrl+S，游戏自己也把它绑成了「保存场景」，会一起弹窗。");
            // 快捷键版本：4 = Ctrl+Y。
            // 默认值必须写 0（= 未迁移）：写 3 的话 BepInEx 会把默认值先落盘，
            // if (Value < 3) 永远不成立，老 cfg 的旧键就永远换不掉。
            OverwriteKeyVersion = config.Bind("ScenePlayer", "OverwriteKeyVersion", 0,
                "（自动保存）覆盖保存快捷键的版本号，4 = Ctrl+Y。不用手改。");
            if (OverwriteKeyVersion.Value < 4)
            {
                var k = OverwriteSceneKey.Value;
                int mods = 0;
                bool onlyCtrl = true, ctrlShift = true;
                foreach (var m in k.Modifiers)
                {
                    mods++;
                    bool isCtrl = m == KeyCode.LeftControl || m == KeyCode.RightControl;
                    bool isShift = m == KeyCode.LeftShift || m == KeyCode.RightShift;
                    if (!isCtrl) onlyCtrl = false;
                    if (!isCtrl && !isShift) ctrlShift = false;
                }
                // 只在还是旧默认（Ctrl+S / Ctrl+Shift+S）时才替换，用户自己设过的键不动
                bool oldDefault = k.MainKey == KeyCode.S
                                  && ((mods == 1 && onlyCtrl) || (mods == 2 && ctrlShift));
                if (oldDefault)
                {
                    OverwriteSceneKey.Value = new KeyboardShortcut(KeyCode.Y, KeyCode.LeftControl);
                    log.LogInfo("[快捷键] 覆盖保存已改为 Ctrl+Y（旧的 Ctrl+S / Ctrl+Shift+S 已替换）");
                }
                else
                {
                    log.LogInfo("[快捷键] 覆盖保存 = " + k + "（保留自定义键）");
                }
                OverwriteKeyVersion.Value = 4;
            }

            PreservePoseOnReplace = config.Bind("SceneReplace", "PreservePoseOnReplace", true,
                "替换角色后恢复原场景的姿势/骨骼变换(只换外观,姿势不变)。");
            PreserveClothesOnReplace = config.Bind("SceneReplace", "PreserveClothesOnReplace", false,
                "替换角色后恢复原场景的服装(只换脸/身材,服装不变)。");

            UIScale = config.Bind("General", "UIScale", 1.0f,
                "菜单界面和按钮的整体缩放倍率（桌面建议 1.0，觉得小可以调到 1.5）。");
            UiLanguage = config.Bind("General", "Language", UiLang.Auto,
                "界面语言：Auto = 跟随系统，Chinese = 中文，English = English。"
                + "只影响界面文案，日志固定中文。改完立即生效。");
            UiLanguage.SettingChanged += delegate { L10n.Refresh(UiLanguage.Value); };
            L10n.Refresh(UiLanguage.Value);

            // 批量导出面板只从工具栏按钮打开，没有快捷键（F9 被 ReShade 占用，F8 又和别的插件撞）
            ExportSceneDir = config.Bind("AutoExport", "SceneDir", "UserData/studio/scene",
                "批量导出扫描场景卡的目录（递归包含子目录）。");
            ExportFemaleCard = config.Bind("AutoExport", "FemaleCard", "",
                "批量导出时的【主角色卡】（.png）。场景里第一个 female 换成这张卡；"
                + "场景里有多个 female 时，剩下的按「次角色卡」列表替换。"
                + "留空 = 全部按次角色卡替换（次角色卡也没选就不替换）。");
            ExportSubCards = config.Bind("AutoExport", "SubCards", "",
                "批量导出的【次角色卡】列表（| 分隔，顺序就是编号顺序）。"
                + "可以在列表里多选单卡，也可以整个角色卡文件夹加进来。"
                + "第一个 female 用主角色卡，其余按这个列表（数字优先或随机）替换。");
            ExportSubRandom = config.Bind("AutoExport", "SubCardsRandom", false,
                "次角色卡的替换顺序：false = 数字优先，true = 按场景均匀随机。");
            ExportTreeDir = config.Bind("AutoExport", "TreeDir", "",
                "（自动保存）场景卡列表上次打开的目录（相对场景根）。不用手改。");
            ExportTreeScroll = config.Bind("AutoExport", "TreeScroll", 0f,
                "（自动保存）场景卡列表的滚动位置。不用手改。");
            ExportTreeSel = config.Bind("AutoExport", "TreeSelected", "",
                "（自动保存）上次点开预览的场景卡路径。不用手改。");
            ExportOutputDir = config.Bind("AutoExport", "OutputDir", "",
                "成片输出目录。留空 = UserData/VideoExport/AutoExport。");
            ExportReplaceHidden = config.Bind("AutoExport", "ReplaceHiddenChars", true,
                "隐藏角色也换角色卡（换装卡需要：同一个人的其他造型）。"
                + "关掉只换显示中的角色，每次 ChangeChara 会留下一份 ChaFile，内存能省一半以上。");
            ExportReplaceFemale = config.Bind("AutoExport", "ReplaceFemale", true,
                "导出前把所有 female 替换成上面那张角色卡。");
            FixBustAttraction = config.Bind("General", "FixBustAttraction", true,
                "仅在女性胸部物理计算时忽略半径为零或超出胸部骨链可达范围的 Inside 独立碰撞器，保留场景原设置。");
            TimelineAudioSync = config.Bind("AutoExport", "TimelineAudioSync", true,
                "播放、暂停和拖动时间轴时同步 Hermes 音轨。关闭仅停用本插件的同步补偿。");
            TestContactFit = config.Bind("AutoExport", "TestContactFit", false,
                "双点对位：近距离触发后，继承换人前头部或骨盆原点的世界位置和朝向。");
            var previousDistance = config.Bind("AutoExport", "ContactDistance", 0.08f,
                new ConfigDescription("触发距离（世界单位）", new AcceptableValueRange<float>(0f, 10f)));
            HeadContactDistance = config.Bind("AutoExport", "HeadContactDistance", previousDistance.Value,
                new ConfigDescription("头部触发距离（世界单位）", new AcceptableValueRange<float>(0f, 10f)));
            PelvisContactDistance = config.Bind("AutoExport", "PelvisContactDistance", previousDistance.Value,
                new ConfigDescription("骨盆触发距离（世界单位）", new AcceptableValueRange<float>(0f, 10f)));
            config.Remove(previousDistance.Definition);
            InheritHiddenTeeth = config.Bind("AutoExport", "InheritHiddenTeeth", true,
                "女性换人后继承原场景 RendererEditor 明确隐藏的牙齿，其他角色保持原状。");
            LimbRetarget = config.Bind("AutoExport", "LimbRetarget", true,
                "优先完成双点对位，再按原场景手脚末端点位求解。超出最大距离时沿目标方向伸直，不改变骨长。可独立启用。");
            ExportArmCheck = config.Bind("AutoExport", "CheckArmFlip", true,
                "换人时自动检测并校正女性双侧前臂和手腕的异常扭转，独立于体型滑块。");
            ExportShapeFromScene = config.Bind("AutoExport", "ShapeFromScene", false,
                "体型 44 个滑块取自场景原角色（关 = 用角色卡自己的）。");
            ExportBustFromScene = config.Bind("AutoExport", "BustFromScene", false,
                "乳量取自场景原角色：滑块 10 项 + 乳晕大小 + bust 骨骼缩放（KKPE 手调的部分）+ 乳摇物理参数。\n"
                + "可独立于体型滑块启用。切换衣服显隐时保持场景的乳量参数与骨骼缩放一致。");
            ExportBoneFromScene = config.Bind("AutoExport", "BoneFromScene", false,
                "骨架类型 typeBone 取自场景原角色（关 = 用角色卡自己的）。");
            ExportLockHeight = config.Bind("AutoExport", "LockHeight", true,
                "仅锁定预览或导出中替换过的女角色的 cf_n_height。");
            ExportDecensor = config.Bind("AutoExport", "Decensor", true,
                "导出前去掉场景里的马赛克/圣光材质。");
            ExportRemoveSpheres = config.Bind("AutoExport", "RemoveSpheres", true,
                "导出前隐藏场景里的无用辅助球。");
            ExportRemoveBlur = config.Bind("AutoExport", "RemoveCameraBlur", false,
                "工具箱读卡、预览和导出时关闭相机景深和运动模糊。保留泛光及其他效果。");
            ExportRemoveBloom = config.Bind("AutoExport", "RemoveBloom", false,
                "导出前关掉工作室的「System → 画面效果 → 泛光」(Bloom)。\n"
                + "泛光是挂在相机上的后处理，插件会把它整个停用并清零强度；"
                + "不动场景灯光，也不动 ReShade。默认关 —— 关掉泛光会明显改变画面观感。");
            for (int i = 0; i < PartCards.Length; i++)
                PartCards[i] = config.Bind("PartMaterials", PartMaterials.Keys[i], "", PartMaterials.Labels[i] + "材质预设名");
            for (int i = 0; i < PartColors.Length; i++)
                PartColors[i] = config.Bind("PartColors", PartMaterials.Keys[i], false, PartMaterials.Labels[i] + "替换预设颜色，保留目标透明度");
            ExportOriginalSkin = config.Bind("AutoExport", "ReuseOriginalSkin", false, "Reuse each female character’s pre-replacement skin edits.");
            ExportGlobalSkinCard = config.Bind("AutoExport", "GlobalSkinCard",
                System.IO.File.Exists(System.IO.Path.Combine(BepInEx.Paths.GameRootPath, "UserData", "chara/female/151579669_p3.png"))
                    ? "chara/female/151579669_p3.png" : "",
                "全局 female 皮肤卡：替换 female 之后，把这张卡的 face + body（皮肤/五官）套给所有 female。\n"
                + "填相对 UserData 的路径（如 chara/female/xxx.png）或绝对路径；留空 = 不应用。\n"
                + "体型不会被这张卡覆盖（应用前拍快照，应用后还原）。");
            ExportMaleAlpha = config.Bind("AutoExport", "MaleAlpha", 0.35f,
                new ConfigDescription("male（男性角色）的透明度：0 = 不处理，0.35 = 半透明，1 = 不透明。\n"
                    + "会同时作用于 male 的身体、服装和饰品（换成透明 shader + alpha 混合）。",
                    new AcceptableValueRange<float>(0f, 1f)));
            ExportMaleAlphaEnabled = config.Bind("AutoExport", "MaleAlphaEnabled", true,
                "male 半透明总开关。关掉 = 完全不碰 male 的材质（透明度数值保留，下次打开还用它）。");
            ExportMinSeconds = config.Bind("AutoExport", "MinSeconds", 5f,
                "时长下限（秒）。卡里的 Timeline 比这个长就按 Timeline 录；"
                + "没 Timeline 或 Timeline 比这个短，就录这么久（短卡循环补齐）。");
            ExportClampCharLight = config.Bind("AutoExport", "ClampCharLight", 0.9f,
                new ConfigDescription("全局皮肤角色灯上限，0 不限上限。", new AcceptableValueRange<float>(0f, 10f)));
            ExportMinCharLight = config.Bind("AutoExport", "MinCharLight", 0.75f,
                new ConfigDescription("全局皮肤角色灯下限，超过上限时以上限为准。", new AcceptableValueRange<float>(0f, 10f)));
            ExportModMapLightMax = config.Bind("AutoExport", "ModMapLightMax", 0.9f,
                new ConfigDescription("P-MODMAP 点光独立上限，0 不处理。", new AcceptableValueRange<float>(0f, 10f)));
            ExportFadeSeconds = config.Bind("AutoExport", "FadeSeconds", 1f,
                "头尾各多录多少秒用于淡入淡出（0 = 不淡入淡出）。");
            ExportReplaceSettle = config.Bind("AutoExport", "ReplaceSettleSeconds", 3f,
                "替换 female 之后、开录之前等多少秒让动态骨骼（头发/裙子/胸部）稳下来。"
                + "旧脚本这一段是「等主线程闲下来 + 日志安静 1 秒」再加换装/去码，前后好几秒；"
                + "给太短成片开头头发会向上飞。");
            ExportSkirtColliderScale = config.Bind("AutoExport", "SkirtColliderScale", 1.3f,
                new ConfigDescription("裙子/腿穿模：把角色自身碰撞体（骨盆/大腿/小腿）的半径放大到几倍。\n"
                    + "1 = 不处理；1.3~1.6 是常见有效区间，再大裙子会明显浮起来。\n"
                    + "只改半径，不动碰撞体高度和内外方向；以首次见到的半径为基准，反复导出不会越乘越大。",
                    new AcceptableValueRange<float>(1f, 3f)));
            ExportSkirtColliderBones = config.Bind("AutoExport", "SkirtColliderBones",
                BodyColliderScale.DefaultBones,
                "上面那一项作用于哪些骨骼（逗号分隔，匹配骨骼名及向上两级父级）。\n"
                + "默认 kosi(骨盆) + thigh(大腿) + leg(小腿/膝)。留空 = 用默认值。");
            ExportTimelineSpeed = config.Bind("AutoExport", "TimelineSpeed", 1f, "原有 Timeline 速度的倍率，0.1~4，输出帧率不变。");
            ExportAuditSkin = config.Bind("AutoExport", "AuditSkin", true, "录制前采样可见皮肤亮度并记录异常。");
            ExportShoeLegSkin = config.Bind("AutoExport", "ShoeLegSkin", false, "鞋袜独立腿部材质跟随全局皮肤，未指定模板时跟随角色当前身体主材质。");
            ExportWaistAlpha = config.Bind("AutoExport", "WaistAlpha", 1f, "尾巴和腰部饰品透明度，1 保持原样。");
            ExportH265 = config.Bind("AutoExport", "H265", false, "使用 H.265 编码 MP4。");
            ExportFps = config.Bind("AutoExport", "Fps", 60,
                "录制/导出帧率。");
            ExportOutfit = config.Bind("AutoExport", "Outfit", -1,
                "切换到第几套预设服装（对应角色卡里的 coordinate 槽位，实测 0~6）。"
                + "-1 = 不改变。注意切套装会把体型冲掉，插件会自动写回。");
            ExportClothesParts = config.Bind("AutoExport", "ClothesParts", "",
                "各部件脱衣状态，按 ChaFileDefine.ClothesKind 的顺序（KKS 实测 9 个："
                + "top,bot,bra,shorts,gloves,panst,socks,shoes_inner,shoes_outer），"
                + "逗号分隔。取值 -1 = 不改，0 = 穿，1/2 = 半脱，3 = 脱。"
                + "留空 = 全部不改。例：0,0,3,3,-1,-1,-1,-1,-1");
            ExportResizeWidth = config.Bind("AutoExport", "ResizeWidth", 0,
                "输出宽度（0 = 用游戏当前窗口尺寸；要和高度一起填）。");
            ExportResizeHeight = config.Bind("AutoExport", "ResizeHeight", 0,
                "输出高度（0 = 用游戏当前窗口尺寸）。");
            // 泛光/暗角强度归 ReShade 面板，插件不配、也不写预设
            ExportMerge = config.Bind("AutoExport", "Merge", true,
                "全部录完后把各段合并成一个 mp4。");
            ExportKeepSegments = config.Bind("AutoExport", "KeepSegments", true,
                "保留每张场景卡单独的片段。");
            ExportResume = config.Bind("AutoExport", "Resume", true,
                "续导：开跑前找上一次没跑完的 segments_* 目录，已经导出的卡直接跳过，"
                + "合并时把它们按顺序带上。崩溃/手动停止后重启游戏再点导出，就从断点继续。");
            ExportWatchPython = config.Bind("AutoExport", "WatchPython", "",
                "外部监控脚本用哪个 Python。留空 = 自动找 pythonw.exe / python.exe，"
                + "再退回 %LOCALAPPDATA%\\Python\\bin、C:\\Python3xx 等常见目录。");
            ExportStartupDelay = config.Bind("AutoExport", "StartupDelay", 60,
                "等 Studio 启动完成的**上限**（秒）。正常情况下插件一收到 KKAPI 的 "
                + "SceneLoad 事件就开跑，用不到这个值；只有拿不到事件时才等满再带警告继续。");
            ExportUncapFps = config.Bind("AutoExport", "UncapFps", true,
                "逐帧录制时关掉垂直同步、放开帧率上限，让引擎尽快出帧。"
                + "关掉就按显示器刷新率走（更稳但更慢）。");

            // 路径类配置自愈：BepInEx 读 cfg 会把 \a \b 之类当转义吃掉，
            // 这里就地修好并统一存成 /。
            MigratePath("FemaleCard", ExportFemaleCard);
            MigratePath("SubCards", ExportSubCards);
            MigratePath("OutputDir", ExportOutputDir);
            MigratePath("SceneDir", ExportSceneDir);
        }

        /// <summary>路径类配置自愈：被 cfg 转义吃掉的字符还原，并统一存成 /。</summary>
        private static void MigratePath(string name, ConfigEntry<string> entry)
        {
            try
            {
                string old = entry.Value ?? "";
                string fix = PathFix.ToConfig(old);
                if (string.Equals(fix, old, StringComparison.Ordinal)) return;
                entry.Value = fix;
                _log.LogInfo("[路径修复] " + name + " 里有被转义吃掉的字符，已还原为：" + fix);
            }
            catch (Exception e)
            {
                _log.LogWarning("[路径修复] " + name + " 失败：" + e.Message);
            }
        }
    }
}
