using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 录制阶段 1/3：算时长、把参数写进 VideoExport。
    ///
    /// 限长用「帧数」模式：我们自己逐帧定位时间轴，VideoExport 只管数够帧数收尾，
    /// 这样成片帧数和时间轴严格对齐，不会因为掉帧而变速。
    /// </summary>
    internal sealed class TimingStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            ExportOptions o = c.Options;

            // content = max(卡里的 Timeline 秒数, MinSeconds)
            //   * 有 Timeline 且比下限长 → 按 Timeline 录
            //   * 没 Timeline / 比下限短 → 录 MinSeconds（短卡循环补齐）
            //
            // Timeline 秒数优先从场景卡文件读（不用加载场景也准），读不到再问运行时插件。
            // 只看运行时的 duration 不行：没有时间轴时它不是 0 而是默认 10 秒，
            // 会把静态卡录成 10 秒静止画面。
            float minSec = Mathf.Max(0.5f, o.MinSeconds);
            float tlSec = 0f;
            string tlFrom = null;

            var cardTl = TimelineReader.Read(c.ScenePath);
            if (cardTl != null && cardTl.Seconds > 0.01f)
            {
                tlSec = cardTl.Seconds;
                tlFrom = "卡片文件";
            }
            else
            {
                float liveDur = ScenePlayerModule.TimelineDuration;
                bool tlHasContent = ScenePlayerModule.TimelineHasContent;
                float scale = Time.timeScale > 0.01f ? Time.timeScale : 1f;
                if (tlHasContent && liveDur > 0.01f)
                {
                    tlSec = liveDur / scale;
                    tlFrom = "运行时·倍速 " + scale.ToString("0.##");
                }
            }

            float content = Mathf.Max(tlSec, minSec);
            bool loop = tlSec > 0.01f && tlSec < minSec - 0.001f;

            // 头尾各多录 FadeSeconds 秒（时间轴照常往前跑），录的时候用黑场压掉，
            // 正片一秒不少、动作也不定格。
            float pad = o.FadePad;
            float total = content + pad;
            int expectFrames = Mathf.Max(1, Mathf.RoundToInt(total * o.Fps));
            string tail = (pad > 0 ? $" + 头尾各 {o.FadeSeconds:0.##}s 淡入淡出" : "")
                        + $" = {total:0.##}s / {expectFrames} 帧";
            if (tlSec <= 0.01f)
                AutoExport.Log($"没有 Timeline → 按 {content:0.##}s 录" + tail);
            else if (loop)
                AutoExport.Log($"Timeline {tlSec:0.##}s（{tlFrom}）短于下限 {minSec:0.##}s → 循环补齐到 "
                    + $"{content:0.##}s" + tail);
            else
                AutoExport.Log($"Timeline {tlSec:0.##}s（{tlFrom}）→ 正片 {content:0.##}s" + tail);

            c.TimelineSeconds = tlSec;
            c.Loop = loop;
            c.ContentSeconds = content;
            c.TotalSeconds = total;
            c.ExpectFrames = expectFrames;

            // 先等 VideoExport 空下来：上一张卡如果是被暂停打断的，ffmpeg 还在收尾，
            // 这时写参数/开录会被拒掉。
            if (VeCtl.IsRecording || VeCtl.IsGenerating)
            {
                AutoExport.SetPhase("等上一个片段收尾…");
                float busy = Time.realtimeSinceStartup + 60f;
                while ((VeCtl.IsRecording || VeCtl.IsGenerating) && Time.realtimeSinceStartup < busy)
                    yield return new WaitForSeconds(0.2f);
            }

            AutoExport.SetPhase("配置 VideoExport…");
            if (!VeCtl.Configure(o, c.SegDir, expectFrames, loop))
            {
                AutoExport.Log("[失败] VideoExport 参数写入失败，跳过这张");
                c.Aborted = true;
                yield break;
            }
            yield return null;
            AutoExport.LogCamera("开录前");
            if (AutoExport.CameraInsideCharacter())
                AutoExport.Log("[警告] 相机贴在角色身上（<0.35m），这张卡的相机可能没被应用，成片会糊满身体");

            // 开录前最后一次暂停检查：参数都写好了但还没按录制键，暂停在这里不损失任何东西
            while (AutoExport.Paused && !AutoExport.CancelRequested) yield return null;
            if (AutoExport.CancelRequested) { AutoExport.HoldTimeline = false; c.Aborted = true; yield break; }
        }
    }

    /// <summary>
    /// 录制阶段 2/3：开录 + 逐帧驱时间轴。
    /// 黑场必须在 Record() 之前压上：VideoExport 从按下录制那一帧就开始采。
    /// </summary>
    internal sealed class CaptureStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            ExportOptions o = c.Options;

            AutoExport.SetPhase("出帧中…");
            // 换场景/换人都会新建 Canvas 和组件，开录前再清一次
            if (o.RealtimeFx) CinemaMode.Enforce();
            string before = VeCtl.SnapshotNewestMp4(c.SegDir);
            bool rtFade = o.RealtimeFade;   // 淡入淡出在屏上做，不走 ffmpeg
            c.BeforeMp4 = before;
            c.RealtimeFade = rtFade;

            // 时间轴继续保持按住，开录后才由 CaptureFrames 放行；全程不做 Seek。
            ScenePlayerModule.TimelinePause();
            AutoExport.HoldTimeline = false;
            if (rtFade) FadeOverlay.Set(1f);

            VeCtl.Record();
            // 等第一帧真正被采集（避开 ffmpeg 启动抖动）
            float waitStart = Time.realtimeSinceStartup;
            while (VeCtl.CurrentFrame < 1 && VeCtl.IsRecording
                   && Time.realtimeSinceStartup - waitStart < 15f)
                yield return new WaitForEndOfFrame();
            if (!VeCtl.IsRecording)
            {
                AutoExport.Log("[失败] 录制没有启动（VideoExport 拒绝开始）");
                c.Aborted = true;
                yield break;
            }

            int fps = Mathf.Max(1, o.Fps);
            int fadeFrames = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(0f, o.FadeSeconds) * fps),
                                         0, Mathf.Max(0, c.ExpectFrames / 2));
            c.FadeFrames = fadeFrames;
            AutoExport.Log($"逐帧渲染：{c.TotalSeconds:0.##}s × {fps}fps = {c.ExpectFrames} 帧"
                + $"（正片 {c.ContentSeconds:0.##}s，时间轴 {c.TimelineSeconds:0.##}s"
                + $"{(c.Loop ? "，循环补齐" : "")}，头尾各 {fadeFrames} 帧淡入淡出）");

            // 开录这一刻清掉暂停标记：等待期间按下的暂停已经在这里兑现了，
            // 之后再按 ESC 才是打断这张卡。
            AutoExport.PauseInterrupt = false;
            IEnumerator cap = AutoExport.CaptureFrames(o, c.TimelineSeconds, c.Loop,
                                                      c.ExpectFrames, fadeFrames, rtFade);
            while (cap.MoveNext()) yield return cap.Current;

            if (o.RealtimeFx) CinemaMode.RestoreImgui();   // 录完立刻还原，别拖累下一张卡

            // 暂停打断：视频是半截的，上层会丢掉它并重录这张卡
            if (AutoExport.PauseInterrupt)
            {
                AutoExport.HoldTimeline = false;
                AutoExport.SetPhase("已暂停：按 ESC 继续");
                AutoExport.Log("[暂停] 这张卡没录完，半成品将被丢弃并重录");
                c.Aborted = true;
                yield break;
            }
        }
    }

    /// <summary>
    /// 录制阶段 3/3：等 ffmpeg 收尾 → 定稿确认 → 改名成本段的最终文件。
    /// 不跑 ffmpeg 后期：泛光/暗角由 ReShade 实时出、淡入淡出是录制时盖的黑场，
    /// 两样都已经在画面里，重编码只会掉画质。
    /// </summary>
    internal sealed class FinalizeStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            int gotFrames = VeCtl.CurrentFrame;
            AutoExport.Log($"采集结束：{gotFrames} 帧（目标 {c.ExpectFrames}）");
            if (gotFrames < c.ExpectFrames)
                AutoExport.Log($"[警告] 少采了 {c.ExpectFrames - gotFrames} 帧，成片会比预期短"
                    + "（通常是渲染卡住或 VideoExport 提前收尾）");

            // 判据是「mp4 结构完整 + 大小稳定」：VideoExport 的 _generatingVideo /
            // IsFFmpegProcessRunning 在编码刚开始时还是 false，靠它们会立刻返回。
            AutoExport.SetPhase("等待编码收尾…");
            float encStart = Time.realtimeSinceStartup;
            string raw = null;
            bool reported = false;
            long lastSize = -1;
            int stable = 0;
            while (Time.realtimeSinceStartup - encStart < 1800f)
            {
                raw = VeCtl.FindOutput(c.SegDir, c.BeforeMp4);
                if (raw != null)
                {
                    long size = Files.Size(raw);

                    if (size > 0 && size == lastSize) stable++;
                    else stable = 0;
                    lastSize = size;

                    // 首选判据：mp4 结构完整 + 大小 1 秒没变；兜底：大小 10 秒没变。
                    // 不用「ffmpeg 进程在不在」当兜底 —— faststart 收尾阶段进程已退出、
                    // 文件却还在重写。
                    bool finalized = Files.IsMp4Finalized(raw);
                    if (size > 0 && finalized && stable >= 5) break;
                    if (size > 0 && !finalized && stable >= 50)
                    {
                        AutoExport.Log("[提示] 10 秒没有新数据且 mp4 结构不完整，按大小稳定判定编码结束");
                        break;
                    }
                }
                else if (!reported && Time.realtimeSinceStartup - encStart > 20f)
                {
                    reported = true;
                    AutoExport.Log("[诊断] 20 秒还没等到视频文件，片段目录内容：");
                    try
                    {
                        foreach (var f in Directory.GetFileSystemEntries(c.SegDir))
                            AutoExport.Log("  · " + Path.GetFileName(f));
                    }
                    catch (Exception e) { AutoExport.Log("  （列不出来：" + e.Message + "）"); }
                }
                yield return new WaitForSeconds(0.2f);
            }

            // 定稿确认（并且重新锁定文件）：VideoExport 混流成功后会把原始文件删掉、
            // 只留 final_<时间>.mp4，所以每轮都要重新找当前最新的 mp4，不能抱着旧路径。
            float settleEnd = Time.realtimeSinceStartup + 20f;
            long settleLast = -1;
            int settleOk = 0;
            while (Time.realtimeSinceStartup < settleEnd)
            {
                var cur = VeCtl.FindOutput(c.SegDir, c.BeforeMp4);
                if (!string.IsNullOrEmpty(cur) && File.Exists(cur))
                {
                    long sz = Files.Size(cur);
                    bool ok = sz > 0 && Files.IsMp4Finalized(cur) && sz == settleLast;
                    settleOk = ok ? settleOk + 1 : 0;
                    settleLast = sz;
                    raw = cur;
                    if (settleOk >= 4) break;
                }
                else
                {
                    settleOk = 0;
                    settleLast = -1;
                }
                yield return new WaitForSeconds(0.2f);
            }

            // 最后再锁一次：混流刚完成的一瞬间，文件名会从 <时间>.mp4 变成 final_<时间>.mp4
            var latest = VeCtl.FindOutput(c.SegDir, c.BeforeMp4);
            if (!string.IsNullOrEmpty(latest) && File.Exists(latest) && Files.Size(latest) > 0
                && !string.Equals(latest, raw, StringComparison.OrdinalIgnoreCase))
            {
                AutoExport.Log("已锁定混流后的文件：" + Path.GetFileName(latest)
                    + (string.IsNullOrEmpty(raw) ? "" : "（原 " + Path.GetFileName(raw) + " 已不在）"));
                raw = latest;
            }
            else if (!string.IsNullOrEmpty(latest) && File.Exists(latest) && Files.Size(latest) > 0)
                raw = latest;

            if (string.IsNullOrEmpty(raw) || !File.Exists(raw))
            {
                AutoExport.Log("[失败] 没找到 VideoExport 的输出文件");
                c.Aborted = true;
                yield break;
            }

            long rawLen = Files.Size(raw);
            if (settleOk < 4)
                AutoExport.Log("[警告] 20 秒内文件一直没定稿（大小 " + rawLen + " 字节），后面可能出错");
            AutoExport.Log("原始片段：" + Path.GetFileName(raw) + "（" + Files.Human(rawLen) + "）");
            if (rawLen < 2048)
                AutoExport.Log("[警告] 原始片段异常小（" + rawLen + " 字节），VideoExport 可能没正常编码");

            string finalPath = Path.Combine(c.SegRoot, c.Tag + ".mp4");
            Files.TryMove(raw, finalPath);

            if (!File.Exists(finalPath))
            {
                AutoExport.Log("[失败] 片段文件没有生成：" + finalPath);
                c.Aborted = true;
                yield break;
            }

            // 中间帧（BMP/PNG 序列）一张都几 MB，整段能吃掉几个 GB —— 成片出来就清掉
            AutoExport.CleanupFrames(c.SegDir);
            c.Result = finalPath;
        }
    }
}
