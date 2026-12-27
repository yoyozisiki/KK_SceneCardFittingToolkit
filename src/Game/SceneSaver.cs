using System;
using System.Collections;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace KKPEHeightLock
{
    internal enum SceneLoadOrigin { Studio, Shortcut, Panel, Pipeline }

    /// <summary>备份当前场景并覆盖保存。</summary>
    public static class SceneSaver
    {
        /// <summary>最近一次加载（或被游戏加载）的场景卡全路径。</summary>
        public static string CurrentPath { get; private set; }

        // 与当前场景绑定，不能在异步加载入口返回时就恢复自动处理。
        internal static SceneLoadOrigin Origin { get; private set; }

        internal static void ClearCurrent()
        {
            ScenePlayerModule.ResetShortcuts();
            _revision++;
            CameraBlur.Restore();
            CurrentPath = null;
            Origin = SceneLoadOrigin.Studio;
        }

        /// <summary>在这个时间点之前，拦掉游戏自带的存档（它把 Ctrl+S 也绑成了存场景）。</summary>
        internal static float SuppressGameSaveUntil;
        internal static bool Saving { get; private set; }
        private static int _revision;
        internal static int Revision => _revision;

        internal static void NoteLoaded(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (!File.Exists(path)) return;
                _revision++;
                CameraBlur.Restore();
                CurrentPath = Path.GetFullPath(path);
                Origin = ScenePlayerModule.StartingLoad;
                if (Origin == SceneLoadOrigin.Studio || Origin == SceneLoadOrigin.Pipeline) ScenePlayerModule.ResetShortcuts();
                SceneUncensorFix.Begin(CurrentPath, Origin);
            }
            catch (Exception) { }
        }

        /// <summary>覆盖保存当前场景卡。路径未知时只告警，不乱写。</summary>
        public static void OverwriteCurrent(MonoBehaviour host, bool backup = true)
        {
            try
            {
                string path = CurrentPath;
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    KKPEHeightLockPlugin.Log.LogWarning(
                        "覆盖保存：还不知道当前场景卡路径（用工具箱加载过一次，或上一张/下一张之后就有了），已跳过");
                    return;
                }
                if (host == null) return;
                // 按键当帧就把游戏的存档压住：游戏的 Update 可能比我们早跑，
                // 只在自己存完之后再设标记已经晚了
                SuppressGameSaveUntil = Time.realtimeSinceStartup + 0.6f;
                if (Saving || ScenePlayerModule.Switching)
                {
                    KKPEHeightLockPlugin.Log.LogWarning("场景切换或保存中，跳过覆盖保存");
                    return;
                }
                ScenePlayerModule.CancelQueuedLoads();
                host.StartCoroutine(OverwriteCo(path, backup, _revision));
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("覆盖保存启动失败：" + e.Message);
            }
        }

        private static IEnumerator OverwriteCo(string path, bool backup, int revision)
        {
            Saving = true;
            try
            {
                var steps = SaveSteps(path, backup);
                // 外部读卡即使重载同一路径也要让旧保存任务失效。
                while (revision == _revision && !ScenePlayerModule.Switching && steps.MoveNext())
                    yield return steps.Current;
            }
            finally { Saving = false; }
        }

        private static IEnumerator SaveSteps(string path, bool backup)
        {
            // 缩略图取的是当前渲染画面：必须等这一帧画完再存，否则成品卡面是黑的/上一帧
            yield return new WaitForEndOfFrame();

            var studio = Singleton<Studio.Studio>.Instance;
            if (studio == null || studio.sceneInfo == null)
            {
                KKPEHeightLockPlugin.Log.LogWarning("覆盖保存：拿不到 Studio / sceneInfo，已跳过");
                yield break;
            }

            string bak = path + ".bak";
            if (backup)
            {
                try { File.Copy(path, bak, true); }
                catch (Exception e)
                {
                    KKPEHeightLockPlugin.Log.LogWarning("覆盖保存：备份失败（" + e.Message + "），已中止；先关掉占用该文件的程序再试");
                    yield break;
                }
            }

            // Auto-Target 是跟着角色卡数据落盘的：Off 一旦存进去，下次打开就是错的姿态。
            // 存之前先按手动切换的顺序刷一遍（切第 3/4 项再切回来），留几帧再存。
            if (BpAutoTarget.Available)
            {
                IEnumerator bp = null;
                try { bp = BpAutoTarget.RefreshCo(); }
                catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("[BP] 存卡前刷新失败：" + e.Message); }
                if (bp != null)
                {
                    while (true)
                    {
                        bool moved;
                        try { moved = bp.MoveNext(); }
                        catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("[BP] 存卡前刷新中断：" + e.Message); break; }
                        if (!moved) break;
                        yield return bp.Current;
                    }
                }
                for (int f = 0; f < 4; f++) yield return null;
            }

            int objs = 0;
            try
            {
                if (studio.dicObjectCtrl != null)
                {
                    foreach (var kv in studio.dicObjectCtrl)
                    {
                        if (kv.Value == null) continue;
                        kv.Value.OnSavePreprocessing();
                        objs++;
                    }
                }
                studio.sceneInfo.cameraSaveData = studio.cameraCtrl.Export();
                studio.sceneInfo.Save(path);
                KKPEHeightLockPlugin.Log.LogMessage(
                    "覆盖保存完成：" + path + $"（{objs} 个对象"
                    + (backup ? "，原文件已备份为 *.png.bak" : "") + "）");
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("覆盖保存失败：" + e);
            }
        }
    }

    /// <summary>
    /// 记录当前场景卡路径：游戏没暴露「当前文件」字段，
    /// 只能在加载入口打点（工具箱自己加载走的也是这两个方法）。
    /// </summary>
    public static class ScenePathPatches
    {
        [HarmonyPatch(typeof(Studio.Studio), "LoadScene", new Type[] { typeof(string) })]
        [HarmonyPrefix]
        private static void LoadScenePrefix(string __0)
        {
            SceneSaver.NoteLoaded(__0);
        }

        [HarmonyPatch(typeof(Studio.Studio), "LoadSceneCoroutine", new Type[] { typeof(string) })]
        [HarmonyPrefix]
        private static void LoadSceneCoroutinePrefix(string __0)
        {
            SceneSaver.NoteLoaded(__0);
        }
    }

    /// <summary>
    /// 游戏把 Ctrl+S 也绑成了「保存场景」（弹另存为窗口）。我们自己覆盖保存的那一下
    /// 要把游戏自带的存档拦掉，否则一次按键存两遍、还多出个窗口。
    /// </summary>
    public static class GameSaveSuppress
    {
        /// <summary>找到游戏的 SaveScene 挂 Prefix。找不到只告警，不影响别的功能。</summary>
        internal static void Install(Harmony harmony)
        {
            try
            {
                MethodInfo target = null;
                var methods = AccessTools.GetDeclaredMethods(typeof(Studio.Studio));
                for (int i = 0; i < methods.Count; i++)
                {
                    if (methods[i].Name != "SaveScene") continue;
                    target = methods[i];
                    break;
                }
                if (target == null)
                {
                    KKPEHeightLockPlugin.Log.LogWarning(
                        "[覆盖保存] 没找到 Studio.Studio.SaveScene，拦不住游戏自带的 Ctrl+S；"
                        + "请把 F1 → ScenePlayer → OverwriteSceneKey 换成别的组合键");
                    return;
                }
                var prefix = new HarmonyMethod(
                    typeof(GameSaveSuppress).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic));
                harmony.Patch(target, prefix, null);
                KKPEHeightLockPlugin.Log.LogInfo(
                    "[覆盖保存] 已接管 " + target.DeclaringType + "." + target.Name
                    + "：自己存完的那一下不再弹游戏自带的存档窗口");
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("[覆盖保存] 拦游戏自带存档失败：" + e.Message);
            }
        }

        private static bool Prefix()
        {
            if (Time.realtimeSinceStartup >= SceneSaver.SuppressGameSaveUntil) return true;
            KKPEHeightLockPlugin.Log.LogMessage(
                "覆盖保存：拦掉游戏自带的存档（同一下按键不再存第二遍）");
            return false;
        }
    }
}
