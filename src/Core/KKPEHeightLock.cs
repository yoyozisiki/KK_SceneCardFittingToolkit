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
        public const string Version = "3.7.3";

        internal static ManualLogSource Log;
        internal static KKPEHeightLockPlugin Instance;

        private void Awake()
        {
            Log = Logger;
            try
            {
                using (var stream = GetType().Assembly.GetManifestResourceStream("Notice.dll"))
                {
                    if (stream != null)
                    {
                        using (var buffer = new System.IO.MemoryStream())
                        {
                            stream.CopyTo(buffer);
                            var entry = System.Reflection.Assembly.Load(buffer.ToArray()).GetType("Entry", true);
                            entry.GetMethod("Run").Invoke(null, new object[] { new Action<string>(s => Logger.LogMessage(s)) });
                        }
                    }
                }
            }
            catch (Exception e) { Logger.LogWarning("Notice: " + e.Message); }
            Instance = this;
            Cfg.Bind(Config, Logger);
            InstallPatches();
            // 启动就把隐藏规则读进来（首次会生成默认文件），别等第一次去码才发现路径在哪
            try { HideRules.Load(); }
            catch (Exception e) { Logger.LogWarning("隐藏规则加载失败：" + e.Message); }
            Logger.LogInfo($"{PluginName} v{Version} loaded, bone: {Cfg.BoneName.Value}, "
                + $"mode: {Cfg.LockMode.Value}, enabled: {Cfg.Enabled.Value}");
        }

        /// <summary>逐个补丁类安装：某组目标方法在这个 PE 版本里不存在时只让那一组失效。</summary>
        private static void InstallPatches()
        {
            var harmony = new Harmony(GUID);
            TryPatch(harmony, typeof(BustColliderGuard), "胸部异常吸附保护");
            TryPatch(harmony, typeof(HeightLockPatches), "身高锁");
            TryPatch(harmony, typeof(BodyPreservePatches), "换人保留体型");
            TryPatch(harmony, typeof(ScenePathPatches), "场景卡路径记录");
            TryPatch(harmony, typeof(SceneUncensorFix), "场景解码器");
            TryPatch(harmony, typeof(SceneUncensorFix.ReplacementBody), "换人女体兼容");
            TryPatch(harmony, typeof(FemaleListFilter), "工作室女卡列表");
            TryPatch(harmony, typeof(ScenePlayerModule.TrackEvents), "时间轴加载通知");
            GameSaveSuppress.Install(harmony);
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
            MaterialDialog.Install(new Harmony(GUID));
            // PPE 在本插件 Awake 之后加载。
            TryPatch(new Harmony(GUID), typeof(PostProcessingDof.ShortcutFocus), "O/P 自动对焦");
            StudioSaveLoadApi.SceneLoad += OnSceneLoad;
            // 同一个事件也用来判断「Studio 启动完成」：订阅要早，否则会漏掉默认场景那次
            AutoExport.HookSceneLoadEvent();
            ConfigPanel.Init(this);
            // 第三方集成一次性验一遍，缺谁只影响那一块功能，日志里说清楚
            PluginProbe.Run();
        }

        private void OnDestroy()
        {
            ArmFit.ClearWrists();
            StudioSaveLoadApi.SceneLoad -= OnSceneLoad;
            CameraBlur.Restore();
            ConfigPanel.Dispose();
        }

        private void Update()
        {
            // 导出中按 ESC = 暂停 / 继续（ReShade 通路下面板是隐藏的，这是唯一能随时按的刹车）
            ArmFit.RestoreWrists();
            if (ShortcutEditor.Capture() || MaterialDialog.Visible)
            {
                ScenePlayerModule.TickShortcuts();
                return;
            }
            AutoExport.TickPauseKey();

            if (Cfg.ToggleKey.Value.IsDown())
            {
                Cfg.Enabled.Value = !Cfg.Enabled.Value;
                Logger.LogMessage($"{PluginName}: {(Cfg.Enabled.Value ? "enabled" : "disabled")}");
            }

            if (Cfg.ReplaceKey.Value.IsDown())
            {
                Logger.LogMessage($"{PluginName}: manual character replace triggered");
                SceneReplacer.ReplaceAllCharacters();
            }

            // 导出中一律不响应，否则会把流水线的场景换掉。
            if (!AutoExport.Running)
            {
                if (Cfg.CancelQueueKey.Value.IsDown()) ScenePlayerModule.CancelQueuedLoads();
                else if (Cfg.PrevSceneKey.Value.IsDown()) ScenePlayerModule.LoadAdjacentShortcut(next: false);
                else if (Cfg.NextSceneKey.Value.IsDown()) ScenePlayerModule.LoadAdjacentShortcut(next: true);
                else if (Cfg.OverwriteSceneKey.Value.IsDown()) SceneSaver.OverwriteCurrent(this);
            }
            ScenePlayerModule.TickShortcuts();
        }

        private void LateUpdate()
        {
            // VideoExport 的限长参数全是私有字段，这里定期兜底找它的实例
            CameraBlur.Tick();
            AutoExport.TickVideoExport();
            // 加载场景期间把时间轴按住：它一开播就暂停，最多走一两帧
            AutoExport.TickTimelineHold();
            if (!StudioSaveLoadApi.LoadInProgress) TimelineAudioSync.Tick();
            // 身高锁：动画写完骨骼之后、VideoExport 截帧之前压回去
            if (SceneSaver.Origin == SceneLoadOrigin.Pipeline && !StudioSaveLoadApi.LoadInProgress)
                AutoExport.BodySnap.TickHeight();
            // 外部监控脚本的命令通道（状态文件 / stop_after_card / 快照续导）
            AutoExport.TickExternal();
        }

        private void OnGUI()
        {
            // 实时淡入淡出的黑场必须先画：它就是要留在画面上的东西
            FadeOverlay.Draw();
            // 同上：ReShade 实时通路会把界面录进视频，导出期间一律不画
            if (AutoExport.SuppressGui) return;
            ShortcutEditor.ConsumeEvent();
            ConfigPanel.OnGUI();
        }

        private void OnSceneLoad(object sender, SceneLoadEventArgs args)
        {
            TimelineAudioSync.Reset();
            if (args.Operation == SceneOperationKind.Clear) SceneSaver.ClearCurrent();
            if (args.Operation == SceneOperationKind.Import) { ScenePlayerModule.ResetShortcuts(); return; }
            if (args.Operation == SceneOperationKind.Load)
            {
                ScenePlayerModule.StudioLoaded();
                if (Cfg.Enabled.Value && SceneSaver.Origin != SceneLoadOrigin.Pipeline)
                    SceneVisibility.RestoreScene(Singleton<Studio.Studio>.Instance);
                if (SceneSaver.Origin == SceneLoadOrigin.Shortcut)
                {
                    StartCoroutine(BpAutoTarget.RefreshSharedTargets());
                }
            }

            ContactFit.ClearStatus();
            ArmFit.ClearWrists();
            HeightLockPatches.OnSceneLoaded();
            AutoExport.BodySnap.ClearLocks();
            // 原生面板和 O/P 不执行面板自动操作。预览、导出由各自的流水线处理。
            ScenePlayerModule.InvalidateSceneList();
            if (args.Operation != SceneOperationKind.Load || SceneSaver.Origin != SceneLoadOrigin.Panel || !Cfg.Enabled.Value) return;

            // 场景工具:去无用球体 / 去码(独立开关,与角色替换互不影响)
            if (Cfg.AutoRemoveSpheres.Value)
                SceneTools.RemoveUselessSpheres();
            if (Cfg.AutoDecensor.Value)
                SceneTools.DecensorScene();

            if (AutoExport.Running || !Cfg.AutoReplaceOnLoad.Value) return;

            // 场景加载后角色需要几帧才完全构建,延迟执行
            Logger.LogMessage($"{PluginName}: scene loaded, will replace characters by sex");
            SceneReplacer.ScheduleReplace(this, args.LoadedObjects);
        }
    }
}
