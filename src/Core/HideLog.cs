using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;

namespace KKPEHeightLock
{
    /// <summary>
    /// 「谁被藏了、为什么」的专用日志。
    ///
    /// 为什么不走 BepInEx 日志：这台机器的 `BepInEx.cfg` 里 `[Logging.Disk] Enabled = false`，
    /// 磁盘日志整个是关的，插件写的东西根本落不了盘（也没有 LogOutput.log）。
    /// 这里自己写一个小文件，每次去球/去遮挡/去码覆盖一次，最多 200 行。
    ///
    /// 文件：BepInEx/config/kk_scenecardfittingtoolkit_hide.log
    /// </summary>
    internal static class HideLog
    {
        private const int MaxLines = 200;

        private static readonly List<string> _lines = new List<string>();
        private static string _title;

        internal static string FilePath
        {
            get
            {
                try { return Path.Combine(Paths.ConfigPath, "kk_scenecardfittingtoolkit_hide.log"); }
                catch (Exception) { return "kk_scenecardfittingtoolkit_hide.log"; }
            }
        }

        /// <summary>开始一段记录：清空上一段的内存缓冲。</summary>
        internal static void Begin(string title)
        {
            _title = title;
            _lines.Clear();
        }

        /// <summary>追加一行（超过上限就不再追加）。</summary>
        internal static void Add(string line)
        {
            if (_lines.Count >= MaxLines) return;
            _lines.Add(line);
        }

        /// <summary>落盘：整段覆盖写。</summary>
        internal static void Flush()
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("# ").Append(_title ?? "").Append('\n');
                sb.Append("# ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append('\n');
                for (int i = 0; i < _lines.Count; i++) sb.Append(_lines[i]).Append('\n');
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception) { }
        }
    }
}
