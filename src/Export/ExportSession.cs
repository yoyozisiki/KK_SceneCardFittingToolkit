using System.Collections.Generic;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>每轮导出或预览独立的运行状态。</summary>
    internal sealed class ExportSession
    {
        // ---- 运行标志
        internal readonly CardDistribution Distribution = new CardDistribution();
        internal string FirstSubCard;
        public bool Running;
        public bool CancelRequested;
        public bool PreviewMode;
        public bool Paused;

        /// <summary>本轮录制是被「暂停」打断的（区别于出错/用户停止）。</summary>
        public bool PauseInterrupt;

        /// <summary>导出中是否隐藏本插件界面（ReShade 通路会把 IMGUI 录进去）。</summary>
        public bool SuppressGui;

        /// <summary>准备期间按需保持时间轴暂停。</summary>
        public bool HoldTimeline;

        // ---- 进度
        public int CurrentIndex;
        public int TotalCount;
        public string CurrentSceneName = "";
        public string Phase = "";
        public float Progress;

        // ---- 结果
        public readonly List<string> Segments = new List<string>();
        public readonly List<string> Failures = new List<string>();
        public string MergedOutput;

        // ---- 日志环形缓冲
        public readonly List<string> Log = new List<string>();
        public readonly object LogLock = new object();

        /// <summary>跑这次导出的 MonoBehaviour（协程宿主）。</summary>
        public MonoBehaviour Host;

        // ---- 外部监控（Python）通道
        public string OutputRoot = "";
        public string SegRoot = "";
        public bool RestartRequested;
        public bool ExternalStopped;
        public string ExternalStopReason = "";

        /// <summary>收尾：只清「这一轮在跑」的标志，保留结果给界面看。</summary>
        public void ClearRunState()
        {
            Running = false;
            CancelRequested = false;
            PreviewMode = false;
            Paused = false;
            PauseInterrupt = false;
            SuppressGui = false;
            HoldTimeline = false;
        }
    }
}
