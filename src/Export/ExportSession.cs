using System.Collections.Generic;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 一次导出（含预览、续导）的**全部可变状态**。
    ///
    /// 以前这些是 AutoExport 上的一堆 static 字段，跨批次只能靠 Finish() 逐个手工清零，
    /// 漏一个就带病进下一轮（典型：上一轮暂停标记没清，下一轮第一张卡直接判成"被打断"）。
    /// 现在开始一次导出就 `new ExportSession()` 整个换掉，不需要记住有哪些字段。
    ///
    /// 界面照旧只读 `AutoExport.Xxx`（那些是转发到这里的属性），UI 不用认识这个类。
    /// </summary>
    internal sealed class ExportSession
    {
        // ---- 运行标志
        public bool Running;
        public bool CancelRequested;
        public bool PreviewMode;
        public bool Paused;

        /// <summary>本轮录制是被「暂停」打断的（区别于出错/用户停止）。</summary>
        public bool PauseInterrupt;

        /// <summary>导出中是否隐藏本插件界面（ReShade 通路会把 IMGUI 录进去）。</summary>
        public bool SuppressGui;

        /// <summary>加载场景期间按住时间轴。</summary>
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
