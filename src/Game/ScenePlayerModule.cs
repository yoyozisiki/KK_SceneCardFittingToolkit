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

        internal static void LoadAdjacentShortcut(bool next)
        {
            if (StudioSaveLoadApi.LoadInProgress || StudioSaveLoadApi.ImportInProgress) return;
            try
            {
                string current = SceneSaver.CurrentPath;
                string path = SceneNavigation.Adjacent(current, current == null ? CurrentSceneDir() : null, next);
                if (path != null) LoadScene(path, true);
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("ScenePlayer.LoadAdjacentShortcut error: " + e);
            }
        }

        // 加载入口的 Harmony Prefix 同步读取来源。场景本身的标记由 SceneSaver 保留到下次加载。
        internal static bool StartingShortcut { get; private set; }

        /// <summary>加载场景文件。</summary>
        public static void LoadScene(string path)
        {
            LoadScene(path, false);
        }

        private static void LoadScene(string path, bool shortcut)
        {
            try
            {
                if (!File.Exists(path)) return;
                var studio = Singleton<Studio.Studio>.Instance;
                if (studio == null) return;
                KKPEHeightLockPlugin.Log.LogMessage($"ScenePlayer: loading {path}");
                IEnumerator coroutine;
                StartingShortcut = shortcut;
                try
                {
                    SceneSaver.NoteLoaded(path);
                    // 走 Studio 原生协程，保留 JetPack 等插件的 VR 恢复补丁。
                    coroutine = studio.LoadSceneCoroutine(path);
                    if (coroutine == null)
                    {
                        studio.LoadScene(path);
                        return;
                    }
                }
                finally { StartingShortcut = false; }
                KKPEHeightLockPlugin.Instance.StartCoroutine(coroutine);
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("ScenePlayer.LoadScene error: " + e);
            }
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
