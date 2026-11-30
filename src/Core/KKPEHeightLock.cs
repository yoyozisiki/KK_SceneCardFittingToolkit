using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using HSPE.AMModules;
using KKAPI.Studio.SaveLoad;
using UnityEngine;

namespace KKPEHeightLock
{
    public enum BodyLockMode
    {
        HeightOnly = 0,   // 只锁定身高骨骼(cf_n_height),不保留身材参数
        ShapeOnly = 1,    // 只保留体型滑块 shapeValueBody
        AllBody = 2       // 保留全部体型参数(滑块 + 乳量物理 + 骨架类型)
    }

    [BepInPlugin(GUID, PluginName, Version)]
    [BepInProcess("CharaStudio.exe")]
    public class KKPEHeightLockPlugin : BaseUnityPlugin
    {
        public const string GUID = "com.kkpeheightlock";
        public const string PluginName = "Scene Card Fitting Toolkit";
        public const string Version = "2.4.1";

        internal static ManualLogSource Log;
        internal static KKPEHeightLockPlugin Instance;
        internal static ConfigEntry<string> BoneName;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<KeyboardShortcut> ToggleKey;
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

        // ---------------------------------------------------------------- 批量导出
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
        internal static ConfigEntry<bool> ExportShapeFromScene;
        internal static ConfigEntry<bool> ExportBustFromScene;
        internal static ConfigEntry<bool> ExportBoneFromScene;
        internal static ConfigEntry<bool> ExportLockHeight;
        internal static ConfigEntry<bool> ExportDecensor;
        internal static ConfigEntry<bool> ExportRemoveSpheres;
        internal static ConfigEntry<float> ExportMinSeconds;
        internal static ConfigEntry<float> ExportFadeSeconds;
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
        internal static ConfigEntry<float> ExportClampCharLight;
        /// <summary>KKUSSitem 材质的 ShadowPower 下限（0 = 不处理）。</summary>
        internal static ConfigEntry<float> ExportMinShadowPower;
        /// <summary>全局 female 皮肤卡（相对 UserData 或绝对路径；空 = 不应用）。</summary>
        internal static ConfigEntry<string> ExportGlobalSkinCard;

        private void Awake()
        {
            Log = Logger;
            Instance = this;
            BoneName = Config.Bind("General", "BoneName", "cf_n_height",
                "要自动锁定缩放的身高骨骼名(在 cf_j_root 下)。变体如 cf_n_heightD / cf_n_heightE 也可填。");
            Enabled = Config.Bind("General", "Enabled", true,
                "是否启用本插件功能。");
            ToggleKey = Config.Bind("General", "ToggleKey", new KeyboardShortcut(KeyCode.F10),
                "在游戏内切换启用开关的快捷键。");
            LockMode = Config.Bind("General", "LockMode", BodyLockMode.HeightOnly,
                "身材锁定模式:\n" +
                "HeightOnly = 只锁定身高骨骼缩放(cf_n_height),不保留身材参数\n" +
                "ShapeOnly = 变更角色时只保留体型滑块(身高/三围等 shapeValueBody)\n" +
                "AllBody = 变更角色时保留全部体型参数(体型滑块 + 胸部软硬度 + 骨架类型)");

            AutoReplaceOnLoad = Config.Bind("SceneReplace", "AutoReplaceOnLoad", false,
                "加载场景卡后,自动把场景中的角色替换为指定角色卡。");
            ReplaceFemaleOnLoad = Config.Bind("SceneReplace", "ReplaceFemaleOnLoad", true,
                "自动替换时是否替换女角色(需 AutoReplaceOnLoad 开启)。");
            ReplaceMaleOnLoad = Config.Bind("SceneReplace", "ReplaceMaleOnLoad", true,
                "自动替换时是否替换男角色(需 AutoReplaceOnLoad 开启)。");
            FemaleCardPath = Config.Bind("SceneReplace", "FemaleCardPath", "",
                "女角色替换卡路径(角色卡 .png 文件)。留空 = 不替换女角色。");
            MaleCardPath = Config.Bind("SceneReplace", "MaleCardPath", "",
                "男角色替换卡路径(角色卡 .png 文件)。留空 = 不替换男角色。");
            ReplaceKey = Config.Bind("SceneReplace", "ReplaceKey", new KeyboardShortcut(KeyCode.F11),
                "在游戏内手动触发一次按性别替换角色的快捷键。");

            AutoRemoveSpheres = Config.Bind("SceneTools", "AutoRemoveSpheres", false,
                "加载场景后自动隐藏无用球体(灯光/阴影辅助球)。");
            AutoDecensor = Config.Bind("SceneTools", "AutoDecensor", false,
                "加载场景后自动去码(移除马赛克/圣光材质)。");

            SceneDir = Config.Bind("ScenePlayer", "SceneDir", "UserData/studio/scene",
                "场景播放器扫描的场景目录(默认 UserData/studio/scene)。");
            RandomFemaleDir = Config.Bind("ScenePlayer", "RandomFemaleDir", "",
                "随机替换女角色卡的目录。留空 = 用 UserData/chara/female。");
            RandomMaleDir = Config.Bind("ScenePlayer", "RandomMaleDir", "",
                "随机替换男角色卡的目录。留空 = 用 UserData/chara/male。");
            RetainHeightOnRandom = Config.Bind("ScenePlayer", "RetainHeightOnRandom", true,
                "随机替换角色时保留原身高(防穿模)。");
            PrevSceneKey = Config.Bind("ScenePlayer", "PrevSceneKey", new KeyboardShortcut(KeyCode.O),
                "上一张场景卡（预览时左右切卡用）。");
            NextSceneKey = Config.Bind("ScenePlayer", "NextSceneKey", new KeyboardShortcut(KeyCode.P),
                "下一张场景卡（预览时左右切卡用）。");
            OverwriteSceneKey = Config.Bind("ScenePlayer", "OverwriteSceneKey",
                new KeyboardShortcut(KeyCode.Y, KeyCode.LeftControl),
                "覆盖保存当前场景卡：写回加载时那张 .png（场景数据、镜头、缩略图一起更新），"
                + "覆盖前自动备份成 *.png.bak。只在认得出当前卡路径时生效。\n"
                + "默认 Ctrl+Y —— 别用 Ctrl+S，游戏自己也把它绑成了「保存场景」，会一起弹窗。");
            // 快捷键版本：4 = Ctrl+Y。
            // 默认值必须写 0（= 未迁移）：写 3 的话 BepInEx 会把默认值先落盘，
            // if (Value < 3) 永远不成立，老 cfg 的旧键就永远换不掉。
            OverwriteKeyVersion = Config.Bind("ScenePlayer", "OverwriteKeyVersion", 0,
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
                    Logger.LogInfo("[快捷键] 覆盖保存已改为 Ctrl+Y（旧的 Ctrl+S / Ctrl+Shift+S 已替换）");
                }
                else
                {
                    Logger.LogInfo("[快捷键] 覆盖保存 = " + k + "（保留自定义键）");
                }
                OverwriteKeyVersion.Value = 4;
            }

            PreservePoseOnReplace = Config.Bind("SceneReplace", "PreservePoseOnReplace", true,
                "替换角色后恢复原场景的姿势/骨骼变换(只换外观,姿势不变)。");
            PreserveClothesOnReplace = Config.Bind("SceneReplace", "PreserveClothesOnReplace", false,
                "替换角色后恢复原场景的服装(只换脸/身材,服装不变)。");

            UIScale = Config.Bind("General", "UIScale", 1.0f,
                "菜单界面和按钮的整体缩放倍率（桌面建议 1.0，觉得小可以调到 1.5）。");
            UiLanguage = Config.Bind("General", "Language", UiLang.Auto,
                "界面语言：Auto = 跟随系统，Chinese = 中文，English = English。"
                + "只影响界面文案，日志固定中文。改完立即生效。");
            UiLanguage.SettingChanged += delegate { L10n.Refresh(UiLanguage.Value); };
            L10n.Refresh(UiLanguage.Value);

            // ------------------------------------------------------------ 批量导出
            // 批量导出面板只从工具栏按钮打开，没有快捷键（F9 被 ReShade 占用，F8 又和别的插件撞）
            ExportSceneDir = Config.Bind("AutoExport", "SceneDir", "UserData/studio/scene",
                "批量导出扫描场景卡的目录（递归包含子目录）。");
            ExportFemaleCard = Config.Bind("AutoExport", "FemaleCard", "",
                "批量导出时的【主角色卡】（.png）。场景里第一个 female 换成这张卡；"
                + "场景里有多个 female 时，剩下的按「次角色卡」列表替换。"
                + "留空 = 全部按次角色卡替换（次角色卡也没选就不替换）。");
            ExportSubCards = Config.Bind("AutoExport", "SubCards", "",
                "批量导出的【次角色卡】列表（| 分隔，顺序就是编号顺序）。"
                + "可以在列表里多选单卡，也可以整个角色卡文件夹加进来。"
                + "第一个 female 用主角色卡，其余按这个列表（数字优先或随机）替换。");
            ExportSubRandom = Config.Bind("AutoExport", "SubCardsRandom", false,
                "次角色卡的替换顺序：false = 数字优先（按列表编号 1、2、3…），true = 随机。");
            ExportTreeDir = Config.Bind("AutoExport", "TreeDir", "",
                "（自动保存）场景卡列表上次打开的目录（相对场景根）。不用手改。");
            ExportTreeScroll = Config.Bind("AutoExport", "TreeScroll", 0f,
                "（自动保存）场景卡列表的滚动位置。不用手改。");
            ExportTreeSel = Config.Bind("AutoExport", "TreeSelected", "",
                "（自动保存）上次点开预览的场景卡路径。不用手改。");
            ExportOutputDir = Config.Bind("AutoExport", "OutputDir", "",
                "成片输出目录。留空 = UserData/VideoExport/AutoExport。");
            ExportReplaceHidden = Config.Bind("AutoExport", "ReplaceHiddenChars", true,
                "隐藏角色也换角色卡（换装卡需要：同一个人的其他造型）。"
                + "关掉只换显示中的角色，每次 ChangeChara 会留下一份 ChaFile，内存能省一半以上。");
            ExportReplaceFemale = Config.Bind("AutoExport", "ReplaceFemale", true,
                "导出前把所有 female 替换成上面那张角色卡。");
            ExportShapeFromScene = Config.Bind("AutoExport", "ShapeFromScene", false,
                "体型 44 个滑块取自场景原角色（关 = 用角色卡自己的）。");
            ExportBustFromScene = Config.Bind("AutoExport", "BustFromScene", false,
                "乳量取自场景原角色：滑块 10 项 + 乳晕大小 + bust 骨骼缩放（KKPE 手调的部分）+ 乳摇物理参数。\n"
                + "⚠ 只有「体型也取自场景」时才生效：体型用角色卡时，场景的乳摇参数和卡的身体不匹配，会胸腔塌陷。");
            ExportBoneFromScene = Config.Bind("AutoExport", "BoneFromScene", false,
                "骨架类型 typeBone 取自场景原角色（关 = 用角色卡自己的）。");
            ExportLockHeight = Config.Bind("AutoExport", "LockHeight", true,
                "锁定 cf_n_height 身高，不被姿势动画覆盖。");
            ExportDecensor = Config.Bind("AutoExport", "Decensor", true,
                "导出前去掉场景里的马赛克/圣光材质。");
            ExportRemoveSpheres = Config.Bind("AutoExport", "RemoveSpheres", true,
                "导出前隐藏场景里的无用辅助球。");
            ExportGlobalSkinCard = Config.Bind("AutoExport", "GlobalSkinCard",
                "chara/female/151579669_p3.png",
                "全局 female 皮肤卡：替换 female 之后，把这张卡的 face + body（皮肤/五官）套给所有 female。\n"
                + "填相对 UserData 的路径（如 chara/female/xxx.png）或绝对路径；留空 = 不应用。\n"
                + "体型不会被这张卡覆盖（应用前拍快照，应用后还原）。");
            ExportMaleAlpha = Config.Bind("AutoExport", "MaleAlpha", 0.35f,
                new ConfigDescription("male（男性角色）的透明度：0 = 不处理，0.35 = 半透明，1 = 不透明。\n"
                    + "会同时作用于 male 的身体、服装和饰品（换成透明 shader + alpha 混合）。",
                    new AcceptableValueRange<float>(0f, 1f)));
            ExportMaleAlphaEnabled = Config.Bind("AutoExport", "MaleAlphaEnabled", true,
                "male 半透明总开关。关掉 = 完全不碰 male 的材质（透明度数值保留，下次打开还用它）。");
            ExportMinSeconds = Config.Bind("AutoExport", "MinSeconds", 5f,
                "时长下限（秒）。卡里的 Timeline 比这个长就按 Timeline 录；"
                + "没 Timeline 或 Timeline 比这个短，就录这么久（短卡循环补齐）。");
            ExportClampCharLight = Config.Bind("AutoExport", "ClampCharLight", 0.9f,
                new ConfigDescription("角色光照亮度上限。场景卡常把角色灯设到 1~8，过曝就来自这盏灯。\n"
                    + "只压这盏角色灯，不动场景灯光与环境光。\n"
                    + "仅当配置了「全局 female 皮肤卡」时才生效；0 = 不处理。",
                    new AcceptableValueRange<float>(0f, 10f)));
            ExportMinShadowPower = Config.Bind("AutoExport", "MinShadowPower", 0.85f,
                new ConfigDescription("衣物/饰品的 ShadowPower 下限（这个值越小越亮，卡里常被调到 0.5 导致过曝）。\n"
                    + "只处理 shader 为 KKUSSitem 的材质，不碰皮肤与脸。0 = 不处理。",
                    new AcceptableValueRange<float>(0f, 1f)));
            ExportFadeSeconds = Config.Bind("AutoExport", "FadeSeconds", 1f,
                "头尾各多录多少秒用于淡入淡出（0 = 不淡入淡出）。");
            ExportReplaceSettle = Config.Bind("AutoExport", "ReplaceSettleSeconds", 3f,
                "替换 female 之后、开录之前等多少秒让动态骨骼（头发/裙子/胸部）稳下来。"
                + "旧脚本这一段是「等主线程闲下来 + 日志安静 1 秒」再加换装/去码，前后好几秒；"
                + "给太短成片开头头发会向上飞。");
            ExportFps = Config.Bind("AutoExport", "Fps", 60,
                "录制/导出帧率。");
            ExportOutfit = Config.Bind("AutoExport", "Outfit", -1,
                "切换到第几套预设服装（对应角色卡里的 coordinate 槽位，实测 0~6）。"
                + "-1 = 不改变。注意切套装会把体型冲掉，插件会自动写回。");
            ExportClothesParts = Config.Bind("AutoExport", "ClothesParts", "",
                "各部件脱衣状态，按 ChaFileDefine.ClothesKind 的顺序（KKS 实测 9 个："
                + "top,bot,bra,shorts,gloves,panst,socks,shoes_inner,shoes_outer），"
                + "逗号分隔。取值 -1 = 不改，0 = 穿，1/2 = 半脱，3 = 脱。"
                + "留空 = 全部不改。例：0,0,3,3,-1,-1,-1,-1,-1");
                        ExportResizeWidth = Config.Bind("AutoExport", "ResizeWidth", 0,
                "输出宽度（0 = 用游戏当前窗口尺寸；要和高度一起填）。");
            ExportResizeHeight = Config.Bind("AutoExport", "ResizeHeight", 0,
                "输出高度（0 = 用游戏当前窗口尺寸）。");
            // 泛光/暗角强度归 ReShade 面板，插件不配、也不写预设
            ExportMerge = Config.Bind("AutoExport", "Merge", true,
                "全部录完后把各段合并成一个 mp4。");
            ExportKeepSegments = Config.Bind("AutoExport", "KeepSegments", true,
                "保留每张场景卡单独的片段。");
            ExportResume = Config.Bind("AutoExport", "Resume", true,
                "续导：开跑前找上一次没跑完的 segments_* 目录，已经导出的卡直接跳过，"
                + "合并时把它们按顺序带上。崩溃/手动停止后重启游戏再点导出，就从断点继续。");
            ExportWatchPython = Config.Bind("AutoExport", "WatchPython", "",
                "外部监控脚本用哪个 Python。留空 = 自动找 pythonw.exe / python.exe，"
                + "再退回 %LOCALAPPDATA%\\Python\\bin、C:\\Python3xx 等常见目录。");
            ExportStartupDelay = Config.Bind("AutoExport", "StartupDelay", 60,
                "等 Studio 启动完成的**上限**（秒）。正常情况下插件一收到 KKAPI 的 "
                + "SceneLoad 事件就开跑，用不到这个值；只有拿不到事件时才等满再带警告继续。");
            ExportUncapFps = Config.Bind("AutoExport", "UncapFps", true,
                "逐帧录制时关掉垂直同步、放开帧率上限，让引擎尽快出帧。"
                + "关掉就按显示器刷新率走（更稳但更慢）。");

            // 路径类配置自愈：BepInEx 读 cfg 会把 \a \b 之类当转义吃掉，
            // 这里就地修好并统一存成 /。
            MigratePath("FemaleCard", ExportFemaleCard);
            MigratePath("SubCards", ExportSubCards);
            MigratePath("OutputDir", ExportOutputDir);
            MigratePath("SceneDir", ExportSceneDir);


            // 逐个类打补丁：某个目标方法在这个版本里不存在（KK/KKS 的 PE 版本差异）
            // 只让那一组失效，不要把整个插件的补丁都带崩。
            var harmony = new Harmony(GUID);
            TryPatch(harmony, typeof(HeightLockPatches), "身高锁");
            TryPatch(harmony, typeof(BodyPreservePatches), "换人保留体型");
            TryPatch(harmony, typeof(ScenePathPatches), "场景卡路径记录");
            // 单独装：它按方法名找游戏的 SaveScene，找不到只告警（不影响别的功能）
            GameSaveSuppress.Install(harmony);

            Logger.LogInfo($"{PluginName} v{Version} loaded, bone: {BoneName.Value}, mode: {LockMode.Value}, enabled: {Enabled.Value}");
        }

        /// <summary>路径类配置自愈：把被 cfg 转义破坏的路径修好，并统一存成 /。</summary>
        private static void MigratePath(string name, ConfigEntry<string> entry)
        {
            try
            {
                string old = entry.Value ?? "";
                string fix = PathFix.ToConfig(old);
                if (string.Equals(fix, old, StringComparison.Ordinal)) return;
                entry.Value = fix;
                Log.LogInfo("[路径修复] " + name + " 里有被转义吃掉的字符，已还原为：" + fix);
            }
            catch (Exception e)
            {
                Log.LogWarning("[路径修复] " + name + " 失败：" + e.Message);
            }
        }

        /// <summary>单独给一个补丁类打补丁，失败只影响这一组功能。</summary>
        private static void TryPatch(Harmony harmony, Type patchType, string label)
        {
            try
            {
                harmony.PatchAll(patchType);
                Log.LogInfo($"{PluginName}: 补丁已应用 —— {label}");
            }
            catch (Exception e)
            {
                Log.LogWarning($"{PluginName}: 补丁失败 —— {label}：{e.Message}");
            }
        }

        private void Start()
        {
            StudioSaveLoadApi.SceneLoad += OnSceneLoad;
            // 同一个事件也用来判断「Studio 启动完成」：订阅要早，否则会漏掉默认场景那次
            AutoExport.HookSceneLoadEvent();
            ConfigPanel.Init(this);
        }

        private void OnDestroy()
        {
            StudioSaveLoadApi.SceneLoad -= OnSceneLoad;
            ConfigPanel.Dispose();
        }

        private void Update()
        {
            // 导出中按 ESC = 暂停 / 继续（ReShade 通路下面板是隐藏的，这是唯一能随时按的刹车）
            AutoExport.TickPauseKey();

            if (ToggleKey.Value.IsDown())
            {
                Enabled.Value = !Enabled.Value;
                Logger.LogMessage($"{PluginName}: {(Enabled.Value ? "enabled" : "disabled")}");
            }

            if (ReplaceKey.Value.IsDown())
            {
                Logger.LogMessage($"{PluginName}: manual character replace triggered");
                SceneReplacer.ReplaceAllCharacters();
            }

            // 场景卡：O 上一张 / P 下一张 / Ctrl+S 覆盖保存。
            // 导出中一律不响应，否则会把流水线的场景换掉。
            if (!AutoExport.Running)
            {
                if (PrevSceneKey.Value.IsDown()) ScenePlayerModule.LoadPrevScene();
                if (NextSceneKey.Value.IsDown()) ScenePlayerModule.LoadNextScene();
                if (OverwriteSceneKey.Value.IsDown()) SceneSaver.OverwriteCurrent(this);
            }

            // 批量导出窗口没有快捷键了，只从工具栏按钮 / 本工具箱按钮打开
        }

        private void LateUpdate()
        {
            // VideoExport 的限长参数全是私有字段，这里定期兜底找它的实例
            AutoExport.TickVideoExport();
            // 加载场景期间把时间轴按住：它一开播就暂停，最多走一两帧
            AutoExport.TickTimelineHold();
            // 身高锁：动画写完骨骼之后、VideoExport 截帧之前压回去
            AutoExport.BodySnap.TickHeight();
            // 外部监控脚本的命令通道（状态文件 / stop_after_card / 快照续导）
            AutoExport.TickExternal();
        }

        private void OnGUI()
        {
            // 实时淡入淡出的黑场必须先画：它就是要留在画面上的东西
            AutoExport.DrawFadeOverlay();
            // 同上：ReShade 实时通路会把界面录进视频，导出期间一律不画
            if (AutoExport.SuppressGui) return;
            ConfigPanel.OnGUI();
        }

        private void OnSceneLoad(object sender, SceneLoadEventArgs args)
        {
            if (!Enabled.Value) return;
            if (args.Operation != SceneOperationKind.Load) return;

            // 场景工具:去无用球体 / 去码(独立开关,与角色替换互不影响)
            if (AutoRemoveSpheres.Value)
                SceneTools.RemoveUselessSpheres();
            if (AutoDecensor.Value)
                SceneTools.DecensorScene();

            // 刷新场景播放器列表(更新当前场景索引)
            ScenePlayerModule.RefreshSceneList();

            if (!AutoReplaceOnLoad.Value) return;

            // 场景加载后角色需要几帧才完全构建,延迟执行
            Logger.LogMessage($"{PluginName}: scene loaded, will replace characters by sex");
            SceneReplacer.ScheduleReplace(this, args.LoadedObjects);
        }
    }
}
