using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace KKPEHeightLock
{
    public static partial class AutoExport
    {
        // ======================================================== 单张场景卡
        private delegate void StringSink(string value);

        /// <summary>
        /// 单张卡的总调度：只负责建目录、按顺序跑阶段、把结果交回去。
        /// 具体每一步在 Pipeline/ 下的各个 ICardStage 里；阶段之间通过 CardContext 传值。
        /// </summary>
        private static IEnumerator ExportOne(ExportOptions o, string scenePath,
                                             string segRoot, int index, int attempt, StringSink done)
        {
            done(null);
            var c = new CardContext(o, scenePath, segRoot, index, attempt);
            if (!c.PrepareSegDir()) yield break;

            for (int i = 0; i < CardPipeline.Stages.Length; i++)
            {
                if (c.Aborted) break;
                IEnumerator stage = CardPipeline.Stages[i].Run(c);
                while (stage.MoveNext()) yield return stage.Current;
            }

            if (!string.IsNullOrEmpty(c.Result)) done(c.Result);
        }


        // ======================================================== 场景加载
        private static bool _sceneLoadFired;

        /// <summary>本次加载是否已经收到 KKAPI 的 SceneLoad（「卡读完了」的唯一权威信号）。</summary>
        internal static bool SceneLoadFired { get { return _sceneLoadFired; } }

        /// <summary>本次进程里 SceneLoad 触发过几次。Studio 启动时会载入默认场景，
        /// 那一次也算，所以「> 0」就等于「Studio 已经把初始场景读完了」。</summary>
        private static int _sceneLoadCount;

        /// <summary>
        /// 订阅 KKAPI 的「场景加载完成」事件 —— Studio 自己认为这张卡读完了的唯一权威信号。
        /// </summary>
        internal static void HookSceneLoadEvent()
        {
            _sceneLoadFired = false;
            try
            {
                KKAPI.Studio.SaveLoad.StudioSaveLoadApi.SceneLoad -= OnKkapiSceneLoad;
                KKAPI.Studio.SaveLoad.StudioSaveLoadApi.SceneLoad += OnKkapiSceneLoad;
            }
            catch (Exception e) { Log("[场景] 订阅 SceneLoad 失败：" + e.Message); }
        }

        /// <summary>KKAPI 的 SceneLoad 回调。</summary>
        private static void OnKkapiSceneLoad(object sender, KKAPI.Studio.SaveLoad.SceneLoadEventArgs e)
        {
            _sceneLoadFired = true;
            _sceneLoadCount++;
        }

        internal static IEnumerator LoadScene(string path, Action<bool> done)
        {
            done(false);
            Studio.Studio studio = null;
            try { studio = UnityEngine.Object.FindObjectOfType<Studio.Studio>(); }
            catch (Exception) { }
            if (studio == null)
            {
                Log("找不到 Studio 实例");
                yield break;
            }

            // 换场景前先把动画停掉：Timeline 一直跑会占着主线程，加载协程容易卡住
            ScenePlayerModule.TimelinePause();

            IEnumerator inner = null;
            try { inner = studio.LoadSceneCoroutine(path); }
            catch (Exception e) { Log("LoadSceneCoroutine 异常：" + e.Message); }

            bool failed = false;
            if (inner != null)
            {
                // 手动 MoveNext：加载协程里一旦有插件抛异常，交给 Unity 调度会把整条链掐掉，
                // 我们就永远等不到结束。
                while (true)
                {
                    bool moved;
                    try { moved = inner.MoveNext(); }
                    catch (Exception e)
                    {
                        Log("加载过程中异常：" + e.Message);
                        failed = true;
                        break;
                    }
                    if (!moved) break;
                    yield return inner.Current;
                }
            }
            else
            {
                try { studio.LoadScene(path); }
                catch (Exception e) { Log("LoadScene 异常：" + e.Message); failed = true; }
            }

            if (!failed)
            {
                // 这里不 Seek(0)：hold 已经把时间轴按在开头，再 Seek 反而会造成瞬移
                ScenePlayerModule.TimelinePause();
                done(true);
            }
        }
    }
}
