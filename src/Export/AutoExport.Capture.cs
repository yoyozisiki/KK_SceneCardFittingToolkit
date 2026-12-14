using System;
using System.Collections;
using System.IO;
using System.Diagnostics;
using UnityEngine;

namespace KKPEHeightLock
{
    public static partial class AutoExport
    {
        // 仅在短卡循环时 Seek，保留动骨惯性。
        internal static IEnumerator CaptureFrames(ExportOptions o, RecordingTiming timing,
                                                  int fadeFrames, bool rtFade, float previousStep)
        {
            int totalFrames = timing.Frames;
            float oldScale = Time.timeScale;
            int oldTarget = Application.targetFrameRate;
            int oldVSync = QualitySettings.vSyncCount;
            // 改变模拟步长，保留卡片的 timeScale 轨道和编码帧率。
            Time.captureDeltaTime = timing.Step;
            if (oldScale <= 0.0001f) Time.timeScale = 1f;
            if (o.UncapFps)
            {
                Application.targetFrameRate = -1;
                QualitySettings.vSyncCount = 0;
            }

            try
            {
                // 开录前已经 Seek(0) + Pause 过，这里只负责放行
                if (timing.TimelineSeconds > 0f) ScenePlayerModule.TimelinePlay();

                // 循环判据用时间轴自己的原始 duration / playbackTime（和 TL LOOP 一致）
                float dur = 0f;
                if (timing.Loop)
                {
                    try { dur = ScenePlayerModule.TimelineDuration; } catch (Exception) { }
                }

                for (int i = 0; i < totalFrames; i++)
                {
                    // 暂停：立刻收尾。ffmpeg 管道接不回去，上层会把这段半成品丢掉重录
                    if (Paused || CancelRequested)
                    {
                        PauseInterrupt = true;
                        Log($"暂停在 {i}/{totalFrames} 帧，这张卡将重录");
                        break;
                    }

                    if (timing.Loop && dur > 0.05f)
                    {
                        if (!ScenePlayerModule.TimelinePlaying
                            || ScenePlayerModule.TimelineTime >= dur - 0.02f)
                        {
                            ScenePlayerModule.TimelineSeek(0f);
                            ScenePlayerModule.TimelinePlay();
                        }
                    }

                    if (rtFade && fadeFrames > 0)
                    {
                        if (i < fadeFrames)
                            FadeOverlay.Set(1f - i / (float)fadeFrames);
                        else if (i >= totalFrames - fadeFrames)
                            FadeOverlay.Set((i - (totalFrames - fadeFrames) + 1) / (float)fadeFrames);
                        else
                            FadeOverlay.Set(0f);
                    }

                    // 等这一帧真的被采走：VideoExport 每渲染一帧 +1，凑够 totalFrames 收尾。
                    int target = i + 1;
                    float guard = Time.realtimeSinceStartup + 10f;
                    while (VeCtl.IsRecording && VeCtl.CurrentFrame < target
                           && Time.realtimeSinceStartup < guard)
                        yield return new WaitForEndOfFrame();
                    if (!VeCtl.IsRecording) break;
                }

                ScenePlayerModule.TimelinePause();
                FadeOverlay.Set(0f);
                // 被打断时把 VideoExport 也停掉：它那边的 ffmpeg 管道必须收尾，
                // 不然下一张卡开录会抢同一个输出目录。
                if (PauseInterrupt)
                {
                    try { VeCtl.Stop(); } catch (Exception) { }
                }
            }
            finally
            {
                // 这几项是全进程共享的，必须还原，否则录完之后整个 Studio 都不对劲
                Time.captureDeltaTime = previousStep;
                Time.timeScale = oldScale;
                Application.targetFrameRate = oldTarget;
                QualitySettings.vSyncCount = oldVSync;
            }
        }

        /// <summary>删掉本段落的中间帧目录（VideoExport 写在 &lt;片段&gt;/frames 下）。</summary>
        internal static void CleanupFrames(string segDir)
        {
            try
            {
                string frames = Path.Combine(segDir, "frames");
                if (Directory.Exists(frames))
                {
                    Directory.Delete(frames, true);
                    Log("已清理中间帧：" + frames);
                }

                // VideoExport 的原始 mp4 已经移走、frames 也清了，空的片段目录留着只是碍眼
                if (Directory.Exists(segDir))
                {
                    bool empty = true;
                    try
                    {
                        foreach (var _ in Directory.GetFileSystemEntries(segDir)) { empty = false; break; }
                    }
                    catch (Exception) { empty = false; }
                    if (empty)
                    {
                        try { Directory.Delete(segDir, false); }
                        catch (Exception) { }
                    }
                }
            }
            catch (Exception e) { Log("[警告] 清理中间帧失败：" + e.Message); }
        }

    }
}
