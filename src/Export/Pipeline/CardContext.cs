using System;
using System.Collections;
using System.IO;

namespace KKPEHeightLock
{
    /// <summary>保存单张卡在各阶段间传递的数据。</summary>
    internal sealed class CardContext
    {
        internal readonly ExportOptions Options;
        internal readonly string ScenePath;
        internal readonly string SegRoot;
        internal readonly int Attempt;
        internal readonly string Tag;

        /// <summary>本段的片段目录（预览为空）。</summary>
        internal string SegDir;

        /// <summary>被某个阶段判定「这张卡不做了」，后面的阶段一律跳过。</summary>
        internal bool Aborted;

        /// <summary>成功时的返回（成片路径 / "preview"），失败留空。</summary>
        internal string Result;

        // ---- 准备阶段算出来的，后面几个阶段要用
        internal bool ClampLight;
        internal bool DidReplace;
        internal readonly System.Collections.Generic.List<UnityEngine.Renderer> HiddenItemRenderers =
            new System.Collections.Generic.List<UnityEngine.Renderer>();
        internal Studio.OCIChar SingleReplacement;
        internal Action RestoreBpLinks;
        internal readonly System.Collections.Generic.List<LimbFit> Limbs = new System.Collections.Generic.List<LimbFit>();
        internal readonly System.Collections.Generic.HashSet<Studio.OCIChar> HiddenTongues = new System.Collections.Generic.HashSet<Studio.OCIChar>();
        internal readonly System.Collections.Generic.List<Studio.OCIChar> HiddenTeeth = new System.Collections.Generic.List<Studio.OCIChar>();
        internal readonly System.Collections.Generic.List<ContactFit> Contacts = new System.Collections.Generic.List<ContactFit>();
        internal readonly System.Collections.Generic.List<ArmFit> Arms = new System.Collections.Generic.List<ArmFit>();

        /// <summary>场景刚读完时拍的景深快照：换人/驱动时间轴会让焦距跟着 FOV 变。</summary>
        internal PostProcessingDof.Snapshot Dof;

        internal RecordingTiming Timing;
        internal string BeforeMp4;

        internal CardContext(ExportOptions o, string scenePath, string segRoot, int index, int attempt)
        {
            Options = o;
            ScenePath = scenePath;
            SegRoot = segRoot;
            Attempt = attempt;
            Tag = "s" + index.ToString("000") + "_" + Files.Safe(Path.GetFileNameWithoutExtension(scenePath));
        }

        /// <summary>重录使用独立目录，避免与上次编码冲突。</summary>
        internal bool PrepareSegDir()
        {
            if (Options.PreviewOnly) return true;
            SegDir = Path.Combine(SegRoot, Attempt > 0 ? (Tag + "_r" + (Attempt + 1)) : Tag);
            try { Directory.CreateDirectory(SegDir); return true; }
            catch (Exception e) { AutoExport.Log("建片段目录失败：" + e.Message); return false; }
        }
    }

    /// <summary>单张卡流水线的一个阶段：一次 Run 就是一段协程。</summary>
    internal interface ICardStage
    {
        IEnumerator Run(CardContext c);
    }

    /// <summary>按依赖顺序执行，预览在 SkinStage 结束。</summary>
    internal static class CardPipeline
    {
        internal static readonly ICardStage[] Stages =
        {
            new LoadCardStage(),
            new ReplaceCharactersStage(),
            new ClothesStage(),
            new PoseStage(),
            new SkirtColliderStage(),
            new SceneCleanupStage(),
            new SkinStage(),
            new TimingStage(),
            new CaptureStage(),
            new FinalizeStage()
        };
    }
}
