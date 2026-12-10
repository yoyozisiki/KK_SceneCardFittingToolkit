using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 导出任务的外部监视通道（Python 脚本随插件一起部署）。
    ///
    /// 分工：
    ///   · 插件只负责「报进度 + 听标志」：把当前卡/总数/已完成/pid/输出目录写进
    ///     BepInEx/config/kk_export_status.json，把队列写进 kk_export_queue.txt；
    ///   · 点「开始导出」时插件自己拉起 watch/export_watch.py，导出结束 Python 自行退出；
    ///   · Python 负责内存监控、任务快照、重启游戏、续导，插件不再自己判断内存。
    ///
    /// 指令（Python 写 kk_export_command.txt，一行 action=xxx）：
    ///   memory_low  内存不足：插件只置标志，等当前这张录完、在卡间停手
    ///   resume      按快照续导（snapshot=<文件>）
    ///   cancel      立即停止
    ///   status      让插件重写一次状态
    /// </summary>
    public static partial class AutoExport
    {
        private const int Protocol = 2;
        private const string StatusName = "kk_export_status.json";
        private const string QueueName = "kk_export_queue.txt";
        private const string CommandName = "kk_export_command.txt";
        private const string WatchLockName = "kk_export_watch.pid";
        private const string WatchDirName = "kk_scenecardfittingtoolkit_watch";

        private static string StatusPath { get { return Path.Combine(BepInEx.Paths.ConfigPath, StatusName); } }
        private static string QueuePath { get { return Path.Combine(BepInEx.Paths.ConfigPath, QueueName); } }
        private static string CommandPath { get { return Path.Combine(BepInEx.Paths.ConfigPath, CommandName); } }
        private static string LockPath { get { return Path.Combine(BepInEx.Paths.ConfigPath, WatchLockName); } }

        private static int _statusSeq;
        private static float _lastExternalTick = -10f;
        private static float _nextResumeTry;
        private static bool _statusInit;

        private static bool RestartRequested
        {
            get { return _s.RestartRequested; }
            set { _s.RestartRequested = value; }
        }

        private static string OutputRoot
        {
            get { return _s.OutputRoot; }
            set { _s.OutputRoot = value ?? ""; }
        }

        private static string SegRootPath
        {
            get { return _s.SegRoot; }
            set { _s.SegRoot = value ?? ""; }
        }

        internal static void SetOutputRoots(string root, string segRoot)
        {
            OutputRoot = root;
            SegRootPath = segRoot;
        }

        /// <summary>本轮是否在卡间提前收尾（不合并、不删分段，等 Python 重启续导）。</summary>
        internal static bool StoppedForResume
        {
            get { return _s.ExternalStopped; }
        }

        // ============================================================ 拉起 Python
        /// <summary>
        /// 开始导出时调用：启动随插件部署的 watch/export_watch.py。
        /// 已经有一个活着就跳过（游戏重启后续导时，上一轮的 Python 还在跑）。
        /// </summary>
        internal static void StartWatch()
        {
            try
            {
                int oldPid = ReadLock();
                if (oldPid > 0 && PidAlive(oldPid))
                {
                    Log("[监控] 已有监控进程在跑（pid=" + oldPid + "），不重复启动");
                    return;
                }

                string dir = Path.Combine(PluginDir(), WatchDirName);
                string script = Path.Combine(dir, "export_watch.py");
                if (!File.Exists(script))
                {
                    Log("[监控] 找不到 " + script + "，本次不启用外部监控");
                    return;
                }

                string exe = "";
                try { exe = Process.GetCurrentProcess().MainModule.FileName; } catch (Exception) { }
                if (string.IsNullOrEmpty(exe))
                    exe = Path.Combine(BepInEx.Paths.GameRootPath, "CharaStudio.exe");

                string args = Quote(script)
                    + " --status " + Quote(StatusPath)
                    + " --queue " + Quote(QueuePath)
                    + " --command " + Quote(CommandPath)
                    + " --lock " + Quote(LockPath)
                    + " --pid " + Process.GetCurrentProcess().Id
                    + " --exe " + Quote(exe)
                    + " --game-root " + Quote(BepInEx.Paths.GameRootPath);

                List<string> candidates = new List<string>();
                try
                {
                    string custom = (Cfg.ExportWatchPython.Value ?? "").Trim();
                    if (custom.Length > 0) candidates.Add(custom);
                }
                catch (Exception) { }
                candidates.Add("pythonw.exe");
                candidates.Add("python.exe");
                foreach (string p in KnownPythonPaths())
                    if (!candidates.Contains(p)) candidates.Add(p);

                Exception last = null;
                for (int i = 0; i < candidates.Count; i++)
                {
                    try
                    {
                        var psi = new ProcessStartInfo(candidates[i], args);
                        psi.UseShellExecute = false;
                        psi.CreateNoWindow = true;
                        psi.WorkingDirectory = BepInEx.Paths.GameRootPath;
                        Process.Start(psi);
                        Log("[监控] 已启动 " + candidates[i] + " " + script);
                        return;
                    }
                    catch (Exception e) { last = e; }
                }
                Log("[监控] 启动失败：找不到 Python（可在 cfg 里填 WatchPython 绝对路径）。"
                    + (last != null ? last.Message : ""));
            }
            catch (Exception e) { Log("[监控] 启动异常：" + e.Message); }
        }

        /// <summary>常见 Python 安装位置（游戏进程的 PATH 往往没有用户目录）。</summary>
        private static List<string> KnownPythonPaths()
        {
            var list = new List<string>();
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string[] dirs = new string[]
                {
                    Path.Combine(local, "Python", "bin"),
                    Path.Combine(local, "Programs", "Python"),
                    Path.Combine(roaming, "Python"),
                    Path.Combine(user, "AppData", "Local", "Programs", "Python"),
                    "C:\\Python314", "C:\\Python313", "C:\\Python312", "C:\\Python311",
                };
                for (int i = 0; i < dirs.Length; i++)
                {
                    string d = dirs[i];
                    if (!Directory.Exists(d)) continue;
                    string pw = Path.Combine(d, "pythonw.exe");
                    if (File.Exists(pw)) list.Add(pw);
                    string p = Path.Combine(d, "python.exe");
                    if (File.Exists(p)) list.Add(p);
                    // Programs\Python\Python3xx\ 这一层
                    try
                    {
                        string[] subs = Directory.GetDirectories(d, "Python3*");
                        Array.Sort(subs, StringComparer.OrdinalIgnoreCase);
                        for (int k = subs.Length - 1; k >= 0; k--)
                        {
                            string p2 = Path.Combine(subs[k], "pythonw.exe");
                            if (File.Exists(p2)) list.Add(p2);
                        }
                    }
                    catch (Exception) { }
                }
                string pyw = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "pyw.exe");
                if (File.Exists(pyw)) list.Add(pyw);
                string py = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "py.exe");
                if (File.Exists(py)) list.Add(py);
            }
            catch (Exception) { }
            return list;
        }

        private static string PluginDir()
        {
            try
            {
                string p = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(p)) return Path.GetDirectoryName(p);
            }
            catch (Exception) { }
            return BepInEx.Paths.PluginPath;
        }

        private static string Quote(string s)
        {
            return "\"" + (s ?? "").Replace("\"", "\\\"") + "\"";
        }

        private static int ReadLock()
        {
            try
            {
                if (!File.Exists(LockPath)) return 0;
                int pid;
                return int.TryParse(File.ReadAllText(LockPath).Trim(), out pid) ? pid : 0;
            }
            catch (Exception) { return 0; }
        }

        private static bool PidAlive(int pid)
        {
            try { return Process.GetProcessById(pid) != null; }
            catch (Exception) { return false; }
        }

        // ============================================================ 命令
        /// <summary>由 LateUpdate 调用：0.4 秒读一次命令文件。</summary>
        internal static void TickExternal()
        {
            float now = Time.realtimeSinceStartup;
            if (now - _lastExternalTick < 0.4f) return;
            _lastExternalTick = now;

            try
            {
                if (!_statusInit)
                {
                    _statusInit = true;
                    WriteStatus(Running ? "running" : "idle");
                }

                string path = CommandPath;
                if (!File.Exists(path)) return;
                string txt = File.ReadAllText(path);
                if (string.IsNullOrEmpty(txt)) { DeleteCommand(path, txt); return; }

                var kv = ParseLines(txt);
                string action = kv.ContainsKey("action") ? kv["action"] : "";
                if (action == "resume" && now < _nextResumeTry) return;

                bool keep = false;
                if (action == "memory_low")
                {
                    // 只置标志：当前这张照常录完，卡间才停手
                    if (Running && !PreviewMode && !RestartRequested)
                    {
                        RestartRequested = true;
                        Log("[监控] 收到内存不足标志：当前卡片录完后停在卡间，交给 Python 重启续导");
                        WriteStatus("running", "restart_pending");
                    }
                }
                else if (action == "resume")
                {
                    keep = !StartFromSnapshot(kv.ContainsKey("snapshot") ? kv["snapshot"] : "");
                    if (keep) _nextResumeTry = now + 2f;
                }
                else if (action == "cancel")
                {
                    Cancel();
                }
                else if (action == "status")
                {
                    WriteStatus(Running ? "running" : "idle");
                }
                else
                {
                    Log("[监控] 未知命令：" + action);
                }
                if (!keep) DeleteCommand(path, txt);
            }
            catch (Exception e) { Log("[监控] 命令处理失败：" + e.Message); }
        }

        /// <summary>卡与卡之间问一次：Python 是否已经报过内存不足。</summary>
        internal static bool ConsumeRestartFlag()
        {
            if (!RestartRequested) return false;
            RestartRequested = false;
            return true;
        }

        /// <summary>停在卡间：状态写 stopped，不合并、不删分段。</summary>
        internal static void OnStoppedBetweenCards(string reason)
        {
            _s.ExternalStopped = true;
            _s.ExternalStopReason = reason ?? "";
            SetPhase("内存不足：已停在两张卡之间，等待重启后续导");
            WriteStatus("stopped", _s.ExternalStopReason);
        }

        private static bool StartFromSnapshot(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    Log("[监控] 续导快照不存在：" + path);
                    return false;
                }
                if (Running)
                {
                    Log("[监控] 正在导出，忽略续导命令");
                    return true;
                }
                var lines = File.ReadAllLines(path);
                var scenes = new List<string>();
                string outputDir = "";
                foreach (string raw in lines)
                {
                    string line = (raw ?? "").Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    if (line.StartsWith("scene=", StringComparison.OrdinalIgnoreCase))
                    {
                        string p = line.Substring(6).Trim();
                        if (p.Length > 0 && File.Exists(p)) scenes.Add(p);
                    }
                    else if (line.StartsWith("outputDir=", StringComparison.OrdinalIgnoreCase))
                        outputDir = line.Substring(10).Trim();
                }
                if (scenes.Count == 0)
                {
                    Log("[监控] 快照里没有可用场景卡：" + path);
                    return false;
                }

                ExportOptions o = ExportRequest.Build(scenes);
                // 目录可能还不存在：RunBatch 建 segments_* 时会一起建出来
                if (outputDir.Length > 0) o.OutputDir = outputDir;
                bool ok = Start(KKPEHeightLockPlugin.Instance, o);
                if (ok) SceneCatalog.SaveQueue(scenes);
                WriteStatus(ok ? "running" : "idle", ok ? "" : "resume_waiting");
                Log("[监控] 快照续导 " + scenes.Count + " 张：" + (ok ? "已启动" : "还没就绪，稍后重试"));
                return ok;
            }
            catch (Exception e)
            {
                Log("[监控] 续导失败：" + e.Message);
                WriteStatus("idle", "resume_error");
                return false;
            }
        }

        /// <summary>命令执行完就删；删前比对内容，避免误删 Python 刚写的新命令。</summary>
        private static void DeleteCommand(string path, string expected)
        {
            try
            {
                if (!File.Exists(path)) return;
                if (File.ReadAllText(path) != expected) return;
                File.Delete(path);
            }
            catch (Exception) { }
        }

        // ============================================================ 状态
        /// <summary>先写临时文件再覆盖，Python 不会读到半截 JSON。</summary>
        internal static void WriteStatus(string state, string reason = "")
        {
            try
            {
                int seq = ++_statusSeq;
                bool restart = RestartRequested || (_s.ExternalStopped && _s.ExternalStopReason == "memory");
                var sb = new StringBuilder();
                sb.Append("{\"protocol\":").Append(Protocol)
                  .Append(",\"seq\":").Append(seq)
                  .Append(",\"ts\":\"").Append(Escape(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))).Append('"')
                  .Append(",\"pid\":").Append(Process.GetCurrentProcess().Id)
                  .Append(",\"state\":\"").Append(Escape(state ?? "")).Append('"')
                  .Append(",\"reason\":\"").Append(Escape(reason ?? "")).Append('"')
                  .Append(",\"phase\":\"").Append(Escape(Phase ?? "")).Append('"')
                  .Append(",\"current\":").Append(CurrentIndex)
                  .Append(",\"total\":").Append(TotalCount)
                  .Append(",\"completed\":").Append(Segments.Count)
                  .Append(",\"failed\":").Append(Failures.Count)
                  .Append(",\"scene\":\"").Append(Escape(CurrentSceneName ?? "")).Append('"')
                  .Append(",\"outputRoot\":\"").Append(Escape(_s.OutputRoot)).Append('"')
                  .Append(",\"segRoot\":\"").Append(Escape(_s.SegRoot)).Append('"')
                  .Append(",\"restart\":").Append(restart ? 1 : 0)
                  .Append(",\"running\":").Append(Running ? 1 : 0)
                  .Append(",\"paused\":").Append(Paused ? 1 : 0)
                  .Append("}\n");
                string tmp = StatusPath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                File.Copy(tmp, StatusPath, true);
            }
            catch (Exception) { }
        }

        /// <summary>开跑时落一份完整队列，Python 写快照要用。</summary>
        internal static void WriteQueue(List<string> scenes)
        {
            try
            {
                var sb = new StringBuilder("# kk_export_queue v1\n");
                if (scenes != null)
                    for (int i = 0; i < scenes.Count; i++) sb.Append(scenes[i]).Append('\n');
                File.WriteAllText(QueuePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception e) { Log("[监控] 写队列失败：" + e.Message); }
        }

        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' || c == '"') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static Dictionary<string, string> ParseLines(string txt)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] lines = (txt ?? "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim('\r', '\n').Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return d;
        }
    }
}
