using System;
using System.Collections;
using System.IO;
using System.Diagnostics;
using UnityEngine;

namespace KKPEHeightLock
{
    public static partial class AutoExport
    {
        /// <summary>
        /// 逐帧出片：把时间轴放出来，让它按 Time.captureFramerate 的固定步长往前走，
        /// VideoExport 每渲染一帧采一帧。
        ///
        /// 录制过程中不碰时间轴（唯一例外是短卡循环回绕）—— 每帧 Seek 会把骨骼摆到绝对
        /// 位置，动态骨骼惯性归零，表现就是头发炸开。头尾淡入淡出只盖黑场，时间轴照常走。
        /// </summary>
        private static IEnumerator CaptureFrames(ExportOptions o, float tlSec, bool loop,
                                                 int totalFrames, int fadeFrames, bool rtFade)
        {
            int fps = Mathf.Max(1, o.Fps);

            // 把 deltaTime 钉死成 1/fps：物理、动骨、表情插值都按固定步长走，
            // 渲染快慢不再影响画面内容。
            float oldScale = Time.timeScale;
            int oldTarget = Application.targetFrameRate;
            int oldVSync = QualitySettings.vSyncCount;
            Time.captureFramerate = fps;
            Time.timeScale = 1f;
            if (o.UncapFps)
            {
                Application.targetFrameRate = -1;
                QualitySettings.vSyncCount = 0;
            }

            try
            {
                // 开录前已经 Seek(0) + Pause 过，这里只负责放行
                if (tlSec > 0.01f) ScenePlayerModule.TimelinePlay();

                // 循环判据用时间轴自己的原始 duration / playbackTime（和 TL LOOP 一致）
                float dur = 0f;
                if (loop)
                {
                    try { dur = ScenePlayerModule.TimelineDuration; } catch (Exception) { }
                }

                for (int i = 0; i < totalFrames; i++)
                {
                    // 暂停：立刻收尾。ffmpeg 管道接不回去，上层会把这段半成品丢掉重录
                    if (Paused)
                    {
                        _pauseInterrupt = true;
                        Log($"暂停在 {i}/{totalFrames} 帧，这张卡将重录");
                        break;
                    }

                    // 短卡循环：播到末尾就回 0 重来。判据和旧脚本的 TL LOOP 完全相同
                    // （!isPlaying，或 playbackTime 已经到 duration - 0.02）。
                    if (loop && dur > 0.05f)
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
                if (_pauseInterrupt)
                {
                    try { VeCtl.Stop(); } catch (Exception) { }
                }
            }
            finally
            {
                // 这几项是全进程共享的，必须还原，否则录完之后整个 Studio 都不对劲
                Time.captureFramerate = 0;
                Time.timeScale = oldScale;
                Application.targetFrameRate = oldTarget;
                QualitySettings.vSyncCount = oldVSync;
            }
        }

        /// <summary>删掉本段落的中间帧目录（VideoExport 写在 &lt;片段&gt;/frames 下）。</summary>
        private static void CleanupFrames(string segDir)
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
