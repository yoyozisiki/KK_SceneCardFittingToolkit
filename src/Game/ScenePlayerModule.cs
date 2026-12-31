using System;
using System.Collections;
using System.IO;
using KKAPI.Studio.SaveLoad;

namespace KKPEHeightLock
{
    /// <summary>
    /// 场景播放器：场景浏览/上下一张/加载/删除（自然排序）、随机替换角色、
    /// 角色快速编辑、Timeline 控制、FSS 子场景切换。
    /// </summary>
    public static partial class ScenePlayerModule
    {
        // 场景列表状态
        private static System.Collections.Generic.List<string> _sceneFiles = new System.Collections.Generic.List<string>();
        private static int _sceneIndex = -1;
        private static bool _scenesLoaded;

        // FSS 状态
        private static System.Collections.Generic.List<Studio.OCIChar> _fssChars = new System.Collections.Generic.List<Studio.OCIChar>();
        private static int _fssIndex = -1;

        private static string _sceneSubdir = ""; // 当前场景子目录(相对 SceneDir)

        /// <summary>面板的浏览范围。快捷键仅在尚未加载场景时使用这个目录。</summary>
        private static string CurrentSceneDir()
        {
            string baseDir = ResolvePath(Cfg.SceneDir.Value);
            if (string.IsNullOrEmpty(_sceneSubdir)) return baseDir;
            return System.IO.Path.Combine(baseDir, _sceneSubdir);
        }

        /// <summary>子目录显示名。</summary>
        public static string SceneSubdirLabel()
        {
            return string.IsNullOrEmpty(_sceneSubdir) ? L10n.T("根目录") : _sceneSubdir;
        }

        internal static void InvalidateSceneList()
        {
            _scenesLoaded = false;
            _sceneIndex = -1;
        }

        /// <summary>面板的浏览和随机加载仍包含子目录。</summary>
        public static void RefreshSceneList()
        {
            try
            {
                _sceneFiles.Clear();
                _sceneIndex = -1;
                string dir = CurrentSceneDir();
                if (!Directory.Exists(dir)) return;

                // 递归扫描，用户场景常分散在分类子目录里
                _sceneFiles.AddRange(Directory.GetFiles(Path.GetFullPath(dir), "*.png", SearchOption.AllDirectories));
                SceneNavigation.SortNatural(_sceneFiles);
                _scenesLoaded = true;

                // 不同目录可以有同名卡。当前卡不在面板范围时，不选中其他文件。
                _sceneIndex = _sceneFiles.FindIndex(f =>
                    string.Equals(f, SceneSaver.CurrentPath, StringComparison.OrdinalIgnoreCase));
                KKPEHeightLockPlugin.Log.LogMessage($"ScenePlayer: found {_sceneFiles.Count} scenes in {dir}");
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("ScenePlayer.RefreshSceneList error: " + e);
            }
        }

        // 输入只提交指令。由 Update 串行启动加载，避免在事件回调中重入 Studio。
        private static readonly System.Collections.Generic.Queue<bool> Directions =
            new System.Collections.Generic.Queue<bool>();
        private static string _panelPath;
        private static SceneLoadOrigin _panelOrigin;
        private static bool _resumeTimeline;
        private static bool _waitingStudio;
        private static System.Xml.XmlNode _pendingTracks;
        private static int _deadline;
        private static int _fallbackUntil;
        private static bool _tracksObserved;

        internal static bool Switching => _waitingStudio || _pendingTracks != null ||
            UnityEngine.Time.frameCount < _fallbackUntil || StudioSaveLoadApi.LoadInProgress ||
            StudioSaveLoadApi.ImportInProgress;

        internal static void CancelQueuedLoads()
        {
            Directions.Clear();
            _panelPath = null;
        }

        internal static void ResetShortcuts()
        {
            CancelQueuedLoads();
            _resumeTimeline = false;
            _waitingStudio = false;
            _pendingTracks = null;
            _tracksObserved = false;
            _fallbackUntil = 0;
            _deadline = 0;
        }

        // Timeline 延迟处理同一个 XML 节点。只认当前节点，忽略旧场景或导入的回调。
        internal static class TrackEvents
        {
            [HarmonyLib.HarmonyPrefix]
            [HarmonyLib.HarmonyPatch(typeof(Timeline.Timeline), "SceneLoad", new[] { typeof(string), typeof(System.Xml.XmlNode) })]
            private static void Scheduled(string __0, System.Xml.XmlNode __1)
            {
                if (string.IsNullOrEmpty(__0)) return;
                _pendingTracks = __1;
                _tracksObserved = true;
                _fallbackUntil = 0;
                _deadline = UnityEngine.Time.frameCount + 120;
            }

            [HarmonyLib.HarmonyPostfix]
            [HarmonyLib.HarmonyPatch(typeof(Timeline.Timeline), "SceneLoad", new[] { typeof(System.Xml.XmlNode),
                typeof(System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<int, Studio.ObjectCtrlInfo>>) })]
            private static void Ready(System.Xml.XmlNode __0)
            {
                if (ReferenceEquals(__0, _pendingTracks)) _pendingTracks = null;
            }
        }

        internal static void StudioLoaded()
        {
            _waitingStudio = false;
            // 兼容没有提供上述两个方法的 Timeline 版本。
            if (_pendingTracks == null && !_tracksObserved)
            {
                _fallbackUntil = UnityEngine.Time.frameCount + 22;
            }
            _tracksObserved = false;
        }

        internal static void TickShortcuts()
        {
            if (AutoExport.Running || StudioSaveLoadApi.ImportInProgress)
            {
                ResetShortcuts();
                return;
            }
            if (StudioSaveLoadApi.LoadInProgress) return;
            if (_waitingStudio || _pendingTracks != null)
            {
                if (UnityEngine.Time.frameCount < _deadline) return;
                KKPEHeightLockPlugin.Log.LogWarning("场景或时间轴未确认加载完成，已取消待执行切卡");
                ResetShortcuts();
                return;
            }
            if (UnityEngine.Time.frameCount < _fallbackUntil || SceneSaver.Saving) return;
            _deadline = 0;
            if (_resumeTimeline)
            {
                _resumeTimeline = false;
                if (!TimelinePlaying) TimelinePlay();
            }
            if (_panelPath == null && Directions.Count == 0) return;
            try
            {
                string path = _panelPath;
                var origin = _panelOrigin;
                if (path == null)
                {
                    origin = SceneLoadOrigin.Shortcut;
                    string current = SceneSaver.CurrentPath;
                    path = SceneNavigation.Adjacent(current, current == null ? CurrentSceneDir() : null, Directions.Dequeue());
                    if (path != null && Cfg.ShortcutReplaceFemale.Value)
                    {
                        ExportRequest.StartPreview(new System.Collections.Generic.List<string> { path }, forceFemale: true);
                        return;
                    }
                }
                _panelPath = null;
                if (path == null) return;
                if (!File.Exists(path)) throw new FileNotFoundException("找不到场景卡", path);
                if (TimelinePlaying)
                {
                    _resumeTimeline = KeepPlayback();
                    TimelinePause();
                }
                _waitingStudio = true;
                _fallbackUntil = 0;
                _deadline = UnityEngine.Time.frameCount + 120;
                KKPEHeightLockPlugin.Log.LogMessage($"ScenePlayer: loading {path}");
                IEnumerator coroutine = BeginLoad(path, origin);
                if (coroutine != null) KKPEHeightLockPlugin.Instance.StartCoroutine(coroutine);
            }
            catch (Exception e)
            {
                bool resume = _resumeTimeline;
                ResetShortcuts();
                if (resume && !TimelinePlaying) TimelinePlay();
                KKPEHeightLockPlugin.Log.LogWarning("ScenePlayer.LoadScene error: " + e);
            }
        }

        internal static bool KeepPlayback()
        {
            // Timeline 的 Yes / No 自行处理播放；Ignore 沿用切卡前的状态。
            try
            {
                var config = HarmonyLib.AccessTools.Property(typeof(Timeline.Timeline), "ConfigAutoplay")
                    ?.GetValue(null, null) as BepInEx.Configuration.ConfigEntryBase;
                return config == null || string.Equals(config.BoxedValue.ToString(), "Ignore", StringComparison.Ordinal);
            }
            catch (Exception) { return true; }
        }

        internal static void LoadAdjacentShortcut(bool next)
        {
            if (AutoExport.Running || StudioSaveLoadApi.ImportInProgress) return;
            Directions.Enqueue(next);
        }

        // 加载入口的 Harmony Prefix 同步读取来源。场景本身的标记由 SceneSaver 保留到下次加载。
        internal static SceneLoadOrigin StartingLoad { get; private set; }

        // O/P、面板和预览/导出用同一入口。只在调用 Studio 时声明来源，
        // 异步阶段由 SceneSaver 保留，预览结束也不应切回全局身高锁。
        internal static IEnumerator BeginLoad(string path, SceneLoadOrigin origin)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("找不到场景卡", path);
            var studio = Singleton<Studio.Studio>.Instance;
            if (studio == null) throw new InvalidOperationException("找不到 Studio 实例");

            var previous = StartingLoad;
            StartingLoad = origin;
            try
            {
                SceneSaver.NoteLoaded(path);
                // 保留 JetPack 等插件对 Studio 原生协程的补丁。
                var coroutine = studio.LoadSceneCoroutine(path);
                if (coroutine == null && !studio.LoadScene(path))
                    throw new InvalidOperationException("Studio 未能载入场景卡：" + path);
                return coroutine;
            }
            finally { StartingLoad = previous; }
        }

        /// <summary>面板读卡后可执行面板指定的自动操作。</summary>
        public static void LoadScene(string path)
        {
            QueueScene(path, SceneLoadOrigin.Panel);
        }

        internal static void QueueScene(string path, SceneLoadOrigin origin)
        {
            if (AutoExport.Running || StudioSaveLoadApi.ImportInProgress) return;
            CancelQueuedLoads();
            _panelOrigin = origin;
            _panelPath = path;
        }

        /// <summary>加载上一场景。</summary>
        public static void LoadPrevScene()
        {
            EnsureScenes();
            if (_sceneFiles.Count == 0) return;
            _sceneIndex = _sceneIndex <= 0 ? _sceneFiles.Count - 1 : _sceneIndex - 1;
            LoadScene(_sceneFiles[_sceneIndex]);
        }

        /// <summary>加载下一场景。</summary>
        public static void LoadNextScene()
        {
            EnsureScenes();
            if (_sceneFiles.Count == 0) return;
            _sceneIndex = (_sceneIndex + 1) % _sceneFiles.Count;
            LoadScene(_sceneFiles[_sceneIndex]);
        }

        /// <summary>随机加载一个场景(排除当前,场景多时避免连续相同)。</summary>
        public static void RandomScene()
        {
            EnsureScenes();
            if (_sceneFiles.Count == 0) return;
            int idx = UnityEngine.Random.Range(0, _sceneFiles.Count);
            if (_sceneFiles.Count > 1 && idx == _sceneIndex)
                idx = (idx + 1) % _sceneFiles.Count;
            _sceneIndex = idx;
            LoadScene(_sceneFiles[_sceneIndex]);
        }

        /// <summary>删除当前场景文件(可选加载下一个)。</summary>
        public static void DeleteCurrentScene(bool loadNext)
        {
            try
            {
                if (_sceneIndex < 0 || _sceneIndex >= _sceneFiles.Count) return;
                string path = _sceneFiles[_sceneIndex];
                if (System.IO.File.Exists(path))
                    System.IO.File.Delete(path);
                KKPEHeightLockPlugin.Log.LogMessage($"ScenePlayer: deleted {path}");
                _sceneFiles.RemoveAt(_sceneIndex);
                if (loadNext && _sceneFiles.Count > 0)
                {
                    _sceneIndex = _sceneIndex % _sceneFiles.Count;
                    LoadScene(_sceneFiles[_sceneIndex]);
                }
                else if (_sceneFiles.Count == 0)
                {
                    _sceneIndex = -1;
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("ScenePlayer.DeleteCurrentScene error: " + e);
            }
        }

        private static void EnsureScenes()
        {
            if (!_scenesLoaded) RefreshSceneList();
        }
    }
}
