using System;
using System.Collections.Generic;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 批量导出的对外状态：进度、成片/失败清单、日志环形缓冲、阶段文案。
    /// 界面只读这里，流水线只管写；真正的存储体是 ExportSession（每次导出换一个）。
    /// </summary>
    public static partial class AutoExport
    {
        private static ExportSession _s = new ExportSession();

        internal static ExportSession Session { get { return _s; } }

        /// <summary>开始新一轮：整份状态换新，上一轮的标记/结果一次性丢干净。</summary>
        private static ExportSession BeginSession(MonoBehaviour host)
        {
            _s = new ExportSession { Host = host };
            return _s;
        }

        public static int CurrentIndex
        {
            get { return _s.CurrentIndex; }
            private set { _s.CurrentIndex = value; }
        }

        public static int TotalCount
        {
            get { return _s.TotalCount; }
            private set { _s.TotalCount = value; }
        }

        public static string CurrentSceneName
        {
            get { return _s.CurrentSceneName; }
            private set { _s.CurrentSceneName = value; }
        }

        public static string Phase
        {
            get { return _s.Phase; }
            private set { _s.Phase = value; }
        }

        public static float Progress
        {
            get { return _s.Progress; }
            private set { _s.Progress = value; }
        }

        /// <summary>本次运行的成片（按场景顺序）。</summary>
        public static List<string> Segments { get { return _s.Segments; } }

        /// <summary>本次运行失败的场景与原因。</summary>
        public static List<string> Failures { get { return _s.Failures; } }

        /// <summary>最近一条合并好的成片。</summary>
        public static string MergedOutput
        {
            get { return _s.MergedOutput; }
            private set { _s.MergedOutput = value; }
        }

        public static List<string> LogLines
        {
            get { lock (_s.LogLock) return new List<string>(_s.Log); }
        }

        /// <summary>协程宿主（MonoBehaviour）。</summary>
        private static MonoBehaviour Host { get { return _s.Host; } }

        internal static void Log(string msg)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
            lock (_s.LogLock)
            {
                _s.Log.Add(line);
                if (_s.Log.Count > 400) _s.Log.RemoveRange(0, _s.Log.Count - 400);
            }
            KKPEHeightLockPlugin.Log.LogMessage("[导出] " + msg);
        }

        internal static void SetPhase(string p)
        {
            _s.Phase = p;
            KKPEHeightLockPlugin.Log.LogMessage("[导出] " + p);
        }
    }
}
