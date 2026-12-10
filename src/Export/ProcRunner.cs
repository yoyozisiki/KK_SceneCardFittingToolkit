using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 外部进程调用（目前只有 ffmpeg 合并）：起进程、异步收 stderr、按帧轮询退出。
    /// 协程在主线程跑，所以绝不能用 WaitForExit。
    /// </summary>
    internal static class ProcRunner
    {
        public static string Ffmpeg()
        {
            try
            {
                string dir = Path.Combine(Path.Combine(BepInEx.Paths.PluginPath, "VideoExport"), "ffmpeg");
                string a = Path.Combine(dir, "ffmpeg-64.exe");
                if (File.Exists(a)) return a;
                string b = Path.Combine(dir, "ffmpeg.exe");
                if (File.Exists(b)) return b;
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>
        /// 起一个后台进程并等它退出。Unity 的协程在主线程跑，这里用 Process 的
        /// 异步读 + 每帧轮询，避免 WaitForExit 把主线程卡死（导出时游戏还在渲染）。
        /// </summary>
        public static IEnumerator Run(string exe, string args, Action<bool> done)
        {
            done(false);
            System.Diagnostics.Process p = null;
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardError = true;
                psi.RedirectStandardOutput = true;
                p = System.Diagnostics.Process.Start(psi);
            }
            catch (Exception e)
            {
                AutoExport.Log("启动 ffmpeg 失败：" + e.Message);
                yield break;
            }

            var err = new StringBuilder();
            try
            {
                p.ErrorDataReceived += delegate(object s, System.Diagnostics.DataReceivedEventArgs e)
                {
                    if (!string.IsNullOrEmpty(e.Data)) lock (err) err.AppendLine(e.Data);
                };
                p.BeginErrorReadLine();
                p.BeginOutputReadLine();
            }
            catch (Exception) { }

            float start = Time.realtimeSinceStartup;
            while (!p.HasExited)
            {
                if (Time.realtimeSinceStartup - start > 3600f)
                {
                    try { p.Kill(); } catch (Exception) { }
                    AutoExport.Log("ffmpeg 超时，已强制结束");
                    yield break;
                }
                yield return null;
            }

            int code = 0;
            try { code = p.ExitCode; } catch (Exception) { }
            if (code != 0)
            {
                string msg;
                lock (err) msg = err.ToString();
                msg = msg.Trim();
                if (msg.Length > 800) msg = msg.Substring(msg.Length - 800);
                AutoExport.Log("ffmpeg 返回 " + code + (msg.Length > 0 ? "：" + msg : "（没有输出）"));
            }
            try { p.Dispose(); } catch (Exception) { }
            done(code == 0);
        }

        public static string Quote(string s) { return "\"" + s + "\""; }
    }
}
