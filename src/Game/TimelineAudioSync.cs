using System;
using System.Reflection;
using BepInEx.Bootstrap;
using UnityEngine;

namespace KKPEHeightLock
{
    // Read Timeline after Update. Hermes already advances audio normally, but its
    // continuous playback loop does not seek a paused source when scrubbing.
    internal static class TimelineAudioSync
    {
        private static object manager;
        private static Func<bool> hasAudio;
        private static Action<float> seek;
        private static Action<float, bool> sync;
        private static float retryAt, last, nextCheck;
        private static bool ready, playing;
        internal static string Status { get; private set; } = "";

        internal static void Reset()
        {
            manager = null;
            hasAudio = null;
            seek = null;
            sync = null;
            ready = false;
            retryAt = 0;
            Status = "";
        }

        private static T Bind<T>(object instance, string name) where T : class
        {
            return (T)(object)Delegate.CreateDelegate(typeof(T), instance, name);
        }

        internal static void Tick()
        {
            if (!Cfg.Enabled.Value || !Cfg.TimelineAudioSync.Value)
            {
                if (manager != null || Status.Length != 0) Reset();
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (now < retryAt) return;
            try
            {
                if (manager == null)
                {
                    if (!Chainloader.PluginInfos.TryGetValue("org.fox.thebirdofhermes", out var info) || !info.Instance)
                    {
                        Status = "未加载 The Bird of Hermes";
                        retryAt = now + 3f;
                        return;
                    }
                    var plugin = info.Instance;
                    manager = plugin.GetType().GetProperty("TrackManager")?.GetValue(plugin, null);
                    if (manager == null) throw new MissingMemberException("TrackManager");
                    hasAudio = Bind<Func<bool>>(manager, "get_HasAudio");
                    seek = Bind<Action<float>>(manager, "SeekAll");
                    sync = Bind<Action<float, bool>>(manager, "SyncAllPlayback");
                }
                if (!hasAudio())
                {
                    ready = false;
                    Status = "当前场景无 Hermes 音轨";
                    return;
                }
                float t = ScenePlayerModule.TimelineTime;
                bool play = ScenePlayerModule.TimelinePlaying;
                bool jump = !ready || play != playing || t < last ||
                    (!play && t != last) || t - last > Time.deltaTime + 0.05f;
                if (jump) seek(t);
                if (jump || (play && now >= nextCheck))
                {
                    sync(t, play);
                    nextCheck = now + 0.25f;
                    Status = play ? "播放同步中" : "已同步暂停位置";
                }
                last = t;
                playing = play;
                ready = true;
            }
            catch (Exception e)
            {
                Reset();
                retryAt = now + 10f;
                Status = "音频同步不可用";
                AutoExport.Log("[音频同步] " + e.Message);
            }
        }
    }
}
