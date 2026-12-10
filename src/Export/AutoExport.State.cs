using System;
using System.Collections.Generic;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 批量导出的对外状态：进度、成片/失败清单、日志环形缓冲、阶段文案。
    /// 界面只读这里，流水线只管写。
    /// </summary>
    public static partial class AutoExport
    {
        public static int CurrentIndex { get; private set; }
        public static int TotalCount { get; private set; }
        public static string CurrentSceneName { get; private set; }
        public static string Phase { get; private set; }
        public static float Progress { get; private set; }

        /// <summary>本次运行的成片（按场景顺序）。</summary>
        public static readonly List<string> Segments = new List<string>();
        /// <summary>本次运行失败的场景与原因。</summary>
        public static readonly List<string> Failures = new List<string>();
        /// <summary>最近一条合并好的成片。</summary>
        public static string MergedOutput { get; private set; }

        private static readonly List<string> _log = new List<string>();
        private static readonly object _logLock = new object();

        public static List<string> LogLines
        {
            get { lock (_logLock) return new List<string>(_log); }
        }

        private static MonoBehaviour _host;

        internal static void Log(string msg)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
            lock (_logLock)
            {
                _log.Add(line);
                if (_log.Count > 400) _log.RemoveRange(0, _log.Count - 400);
            }
            KKPEHeightLockPlugin.Log.LogMessage("[导出] " + msg);
        }

        private static void SetPhase(string p)
        {
            Phase = p;
            KKPEHeightLockPlugin.Log.LogMessage("[导出] " + p);
        }

    }
}
