using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;

namespace KKPEHeightLock
{
    /// <summary>
    /// 单张场景卡处理过程中各阶段共享的东西：路径、开关算出来的中间量、算好的帧数。
    /// 阶段之间只通过它交换数据，谁也不用认识谁。
    /// </summary>
    internal sealed class CardContext
    {
        internal readonly ExportOptions Options;
        internal readonly string ScenePath;
        internal readonly string SegRoot;
        internal readonly int Index;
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
        internal HashSet<int> Revealed;
        internal bool DidReplace;

        /// <summary>场景刚读完时拍的景深快照：换人/驱动时间轴会让焦距跟着 FOV 变。</summary>
        internal PostProcessingDof.Snapshot Dof;

        // ---- 计时/录制/收尾之间传的参数
        internal float TimelineSeconds;
        internal bool Loop;
        internal float ContentSeconds;
        internal float TotalSeconds;
        internal int ExpectFrames;
        internal int FadeFrames;
        internal string BeforeMp4;
        internal bool RealtimeFade;

        internal CardContext(ExportOptions o, string scenePath, string segRoot, int index, int attempt)
        {
            Options = o;
            ScenePath = scenePath;
            SegRoot = segRoot;
            Index = index;
            Attempt = attempt;
            Tag = "s" + index.ToString("000") + "_" + Files.Safe(Path.GetFileNameWithoutExtension(scenePath));
        }

        /// <summary>
        /// 建本段的片段目录。被暂停打断后重录时换个目录（_r2、_r3…）：VideoExport 收尾时
        /// 还在用旧目录，不能删，换个新的最干净。预览不录制，不需要建目录。
        /// </summary>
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

    /// <summary>
    /// 阶段的固定顺序。加一个准备步骤 = 新增一个阶段类再挂进这张表，主流程不动。
    /// 顺序本身就是业务时序：加载 → 换人换装 → 姿态 → 碰撞体 → 清场 → 皮肤 → 计时 → 录制 → 收尾，
    /// 每一步都依赖前一步的结果（材质、骨骼、材质重建次数），不要凭喜好调换。
    /// </summary>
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
