using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 准备阶段 1/6：把场景卡读进 Studio，并让画面停住等我们处理。
    /// 加载期间必须按住时间轴（见内联注释），这是整条流水线最容易踩坑的一步。
    /// </summary>
    internal sealed class LoadCardStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            // 暂停中就先别开工（ESC 随时可能被按下）
            while (AutoExport.Paused && !AutoExport.CancelRequested) yield return null;
            if (AutoExport.CancelRequested) { c.Aborted = true; yield break; }

            AutoExport.SetPhase("加载场景：" + AutoExport.CurrentSceneName);
            AutoExport.HookSceneLoadEvent();
            // 必须在加载前就按住时间轴：卡一读完 Timeline 会自动开播，
            // 事后再 Seek(0) 会让骨骼瞬移、动态骨骼炸开。
            AutoExport.HoldTimeline = true;
            bool loadOk = false;
            IEnumerator load = AutoExport.LoadScene(c.ScenePath, delegate(bool ok) { loadOk = ok; });
            while (load.MoveNext()) yield return load.Current;
            if (!loadOk)
            {
                AutoExport.HoldTimeline = false;
                AutoExport.Log("[失败] 场景加载没成功，跳过这张");
                c.Aborted = true;
                yield break;
            }

            // 加载协程返回 ≠ Studio 已经把卡吃下去了。KKAPI 的 SceneLoad 就是权威信号，
            // 只留 30 秒超时当保险，真没等到就带警告往下走，绝不卡死。
            AutoExport.SetPhase("等待场景载入…");
            float loadT0 = Time.realtimeSinceStartup;
            float waitLoad = loadT0 + 30f;
            while (!AutoExport.SceneLoadFired && Time.realtimeSinceStartup < waitLoad)
                yield return null;

            if (AutoExport.SceneLoadFired)
                AutoExport.Log("场景已载入，开始处理");
            else
                AutoExport.Log("[警告] 30 秒内没等到 KKAPI 的 SceneLoad 事件，继续处理（这张卡可能没真正载入）");

            // 事件之后贴图/模型还要一点时间上屏，固定给 2 秒，再等相机停稳
            yield return new WaitForSeconds(2f);
            IEnumerator settle = AutoExport.WaitCameraSettle(8f);
            while (settle.MoveNext()) yield return settle.Current;

            // 加载完把动画按住：换角色期间画面不动。这里不 Seek(0) —— hold 已经按在开头，
            // 再 Seek 一次就是把骨骼拉回去的瞬移。
            ScenePlayerModule.TimelinePause();
            for (int f = 0; f < 10; f++) yield return null;

            // 此刻还什么都没改：把景深参数拍一份（换人/驱动时间轴会让焦距按 FOV 重算）
            c.Dof = PostProcessingDof.Capture();
        }
    }

    /// <summary>
    /// 准备阶段 2/6：换人 + 换装。
    /// 先压角色光照（材质要被全局皮肤换掉才需要防过曝），再按性别换角色。
    /// </summary>
    internal sealed class ReplaceCharactersStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            ExportOptions o = c.Options;

            // 只压 CameraLightCtrl 里那盏角色灯（KKUSS/KKUTS 材质几乎只吃它），不动场景灯光。
            // 只在应用了全局皮肤卡时才做：材质被换过才需要防过曝，否则保留场景原亮度。
            c.ClampLight = o.ClampCharLight > 0f && !string.IsNullOrEmpty(o.GlobalSkinCard);
            if (c.ClampLight)
            {
                AutoExport.SetPhase("限制角色光照…");
                try { SceneTools.ClampCharacterLighting(o.ClampCharLight); }
                catch (Exception e) { AutoExport.Log("角色光照封顶失败：" + e.Message); }
                yield return null;
            }

            // 主卡换第一个显示角色，其余显示角色按次卡列表；隐藏角色一律用主卡。
            // 前后关系靠这个集合识别，替换和服装都用它（TimelineReader 有缓存）。
            c.Revealed = TimelineReader.ReadRevealedObjects(c.ScenePath);
            bool hasMain = !string.IsNullOrEmpty(o.FemaleCard);
            bool hasSubs = o.SubCards != null && o.SubCards.Count > 0;
            if (o.ReplaceFemale && (hasMain || hasSubs))
            {
                AutoExport.SetPhase("替换 female：主卡 " + (hasMain ? AutoExport.NameOf(o.FemaleCard, false) : "（无）")
                    + " / 次卡 " + (hasSubs ? o.SubCards.Count + " 张" : "（无）"));
                IEnumerator rep = AutoExport.ReplaceFemale(o, c.Revealed);
                while (rep.MoveNext()) yield return rep.Current;
                c.DidReplace = true;
            }
            else if (o.ReplaceFemale)
            {
                AutoExport.Log("[提示] 勾了「替换 female」但主卡和次卡都没选，跳过替换");
            }

            // 停止：替换阶段被中断后，后面这些准备步骤一律不再做
            if (AutoExport.CancelRequested) { AutoExport.HoldTimeline = false; c.Aborted = true; yield break; }
        }
    }

    /// <summary>准备阶段 3/6：服装预设 + 部件三态（放在换人之后，体型已落定，所以先存后还）。</summary>
    internal sealed class ClothesStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            AutoExport.SetPhase("设置服装…");
            IEnumerator cloth = AutoExport.ApplyClothes(c.Options);
            while (cloth.MoveNext()) yield return cloth.Current;

            if (AutoExport.CancelRequested) { AutoExport.HoldTimeline = false; c.Aborted = true; yield break; }
        }
    }

    /// <summary>
    /// 准备阶段 4/6：应用时间轴姿态 + 关掉 KKPE 的「自动吸附新动骨」。
    ///
    /// 顺序：换人、体型、服装、饰品每一项都会重建网格或改骨骼，所以姿态必须放最后。
    /// ChangeChara 返回时骨架是角色卡的默认姿态，直接开录的话 Play 那一下骨骼瞬移到
    /// 时间轴姿态，动态骨骼惯性会炸开。
    /// </summary>
    internal sealed class PoseStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            if (!c.DidReplace) yield break;

            AutoExport.SetPhase("应用时间轴姿态…");
            AutoExport.HoldTimeline = false;
            ScenePlayerModule.TimelineSeek(0f);
            ScenePlayerModule.TimelinePlay();
            for (int f = 0; f < 3; f++) yield return null;
            ScenePlayerModule.TimelinePause();
            AutoExport.HoldTimeline = true;

            AutoExport.Log($"[时序] 换人+换装完成 → 应用姿态"
                + $"（时间轴 {ScenePlayerModule.TimelineTime:0.###}s，"
                + $"播放中={Yn(ScenePlayerModule.TimelinePlaying)}）");

            // 换人后新饰品/衣服的动骨会被自动登记进碰撞体影响列表 → 头发被吸进脸。
            // 角色重建后可能又冒出新的，这里再补关一次。
            AutoExport.SetPhase("修复碰撞体误吸附饰品…");
            try { ColliderBindingFix.DisableAutoAttachNewBones(); }
            catch (Exception) { }
            yield return null;

            // 上面只是不让「新动骨再被自动登记」；场景里已经登记好的那份绑定还在。
            // 这里把衣服动骨上引用的外部碰撞体摘掉（J694 那类独立道具）：
            // 动骨保持启用、照常摆动，角色自身的碰撞体保留 → 不穿模、不冻结、不动 male。
            AutoExport.SetPhase("断开衣服动骨的外部碰撞体…");
            try { AutoExport.DetachClothColliders(); }
            catch (Exception e) { AutoExport.Log("[提示] 摘除衣服外部碰撞体绑定失败：" + e.Message); }
            yield return null;
        }

        private static string Yn(bool b) { return b ? "开" : "关"; }
    }

    /// <summary>
    /// 准备阶段 4b/6：裙子/腿穿模 —— 放大角色自身的骨盆/大腿/小腿碰撞体半径。
    ///
    /// 放在姿态之后：换人、体型、换装都已落定，碰撞体该多大就多大；再往后才是等物理稳定，
    /// 裙摆有足够时间被新的半径推开。倍率 1.0 = 完全不碰。
    /// </summary>
    internal sealed class SkirtColliderStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            ExportOptions o = c.Options;
            float factor = o.SkirtColliderScale;
            if (factor <= 1.0001f) yield break;      // 默认不开

            AutoExport.SetPhase("放大腿部碰撞体（防裙子穿模）…");
            try
            {
                int n = AutoExport.ScaleBodyColliders(factor, o.SkirtColliderBones);
                if (n > 0)
                    AutoExport.Log($"[穿模] 碰撞体半径 ×{factor:0.##}，改了 {n} 个 → 裙摆按新半径重新贴合");
            }
            catch (Exception e)
            {
                AutoExport.Log("[穿模] 放大碰撞体失败：" + e.Message);
            }
            yield return null;
        }
    }

    /// <summary>
    /// 准备阶段 5/6：场景级清场 —— 去球、去码、去遮挡物、再压一次灯、抑过曝、male 半透明。
    /// 顺序不能乱：换 shader 会重置材质状态，去码必须在前、male 透明必须靠后。
    /// </summary>
    internal sealed class SceneCleanupStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            ExportOptions o = c.Options;

            // 这一张卡的「该藏」清单从这里开始记（去球/去遮挡/去码各自往里登记）
            SceneTools.ClearSuppressed();

            if (o.RemoveSpheres)
            {
                AutoExport.SetPhase("去无用球体…");
                try { SceneTools.RemoveUselessSpheres(); }
                catch (Exception e) { AutoExport.Log("去球体失败：" + e.Message); }
                yield return null;
            }

            // 泛光挂在相机上，换场景会重建相机，所以每张卡都做一次
            if (o.RemoveBloom)
            {
                AutoExport.SetPhase("去泛光…");
                try { SceneTools.RemoveBloom(); }
                catch (Exception e) { AutoExport.Log("去泛光失败：" + e.Message); }
                yield return null;
            }
            if (o.Decensor)
            {
                AutoExport.SetPhase("去马赛克…");
                try { SceneTools.DecensorScene(); }
                catch (Exception e) { AutoExport.Log("去码失败：" + e.Message); }
                yield return null;

                // 去码只管材质，碰不到独立摆放的胶囊遮挡和 Studio Text 的文字对象，
                // 这两类同样会挡镜头，一起清掉。
                AutoExport.SetPhase("去遮挡物…");
                try { SceneTools.RemoveObstructions(); }
                catch (Exception e) { AutoExport.Log("去遮挡物失败：" + e.Message); }
                yield return null;
            }

            // 换人/换装后 CameraLightCtrl 会 Reflect() 把场景里保存的光照重新应用，
            // 之前压下去的值会被盖回 1.2 那种。
            if (c.ClampLight)
            {
                AutoExport.SetPhase("再次限制角色光照…");
                try { SceneTools.ClampCharacterLighting(o.ClampCharLight); }
                catch (Exception e) { AutoExport.Log("角色光照再次封顶失败：" + e.Message); }
                yield return null;
            }

            // 只作用于 shader 为 KKUSSitem 的衣物/饰品材质；放在换人/换装之后，
            // 这时材质才是最终那套。不动 Addcolor（作者调过的配色）。
            if (o.MinShadowPower > 0f)
            {
                AutoExport.SetPhase("抑制过曝（ShadowPower）…");
                try { SceneTools.ClampKkussOverexposure(o.MinShadowPower); }
                catch (Exception e) { AutoExport.Log("过曝抑制失败：" + e.Message); }
                yield return null;
            }

            // 放在去码之后：换 shader 会重置材质状态，先做完别的再动它。
            // 总开关关掉时完全不碰 male 的材质，透明度数值保留。
            if (!o.MaleAlphaEnabled)
            {
                AutoExport.Log("[male] 半透明未启用，跳过（male 材质保持原样）");
            }
            else if (o.MaleAlpha > 0f && o.MaleAlpha < 0.999f)
            {
                AutoExport.SetPhase("male 半透明…");
                try { SceneTools.ApplyMaleTransparency(o.MaleAlpha); }
                catch (Exception e) { AutoExport.Log("male 半透明失败：" + e.Message); }
                yield return null;
            }

            // 最后一步：把 [KeepVisible] 里点名的东西强行打开（连被关掉的父级文件夹）。
            // 要压在去码/去球之后，否则刚打开又被那两步关回去。
            int shown = 0;
            try { shown = SceneTools.KeepVisibleObjects(); }
            catch (Exception e) { AutoExport.Log("[提示] 强制显示失败：" + e.Message); }
            if (shown > 0) yield return null;

            // 时间轴里「先藏、后面再打开」的轨道：被规则挡掉的部件不许它放出来。
            // 只在开录前静音一次，录制过程中不再逐帧干预。
            try
            {
                int muted = TimelineVisibility.MuteSuppressed();
                if (muted > 0)
                    AutoExport.Log($"[时间轴] 已静音 {muted} 条「显示」轨道"
                        + $"（本卡该藏 {SceneTools.SuppressedCount} 个对象）");
            }
            catch (Exception e) { AutoExport.Log("[提示] 静音时间轴显示轨道失败：" + e.Message); }
        }
    }

    /// <summary>
    /// 准备阶段 6/6：全局皮肤 + 物理稳定 + 收尾补一笔皮肤。
    ///
    /// 皮肤必须放在所有角色/材质操作的最后：换人、换装、光照、过曝、male 半透明都会重建
    /// 或改写材质，写在前面的会被盖回去。而 ReloadNoAsync / MaterialEditor 的持久化材质
    /// 还会在后续帧再重建一次，所以隔两帧补写、等完物理稳定再补写。
    /// </summary>
    internal sealed class SkinStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            ExportOptions o = c.Options;
            bool hasSkin = !string.IsNullOrEmpty(o.GlobalSkinCard);

            if (hasSkin)
            {
                AutoExport.SetPhase("应用全局皮肤…");
                try { SkinMaterialCache.ApplyToAll(o.GlobalSkinCard); }
                catch (Exception e) { AutoExport.Log("应用全局皮肤失败：" + e.Message); }

                yield return null;
                yield return null;
                try { SkinMaterialCache.ApplyToAll(o.GlobalSkinCard, true); }
                catch (Exception e) { AutoExport.Log("应用全局皮肤（二次）失败：" + e.Message); }
                yield return null;
            }

            // 等物理稳定：上面每一步都会重建网格或改骨骼，全部改完 → 让动骨静下来 → 开录
            if (c.DidReplace)
            {
                float settleSec = 3f;
                try { settleSec = Mathf.Max(0f, Cfg.ExportReplaceSettle.Value); }
                catch (Exception) { }
                // 预览只看效果、不录制：不必等动骨稳定，省掉最后那几秒
                if (o.PreviewOnly) settleSec = 0f;
                if (settleSec > 0f)
                {
                    AutoExport.SetPhase("等物理稳定 " + settleSec.ToString("0.#") + "s…");
                    yield return new WaitForSeconds(settleSec);
                }
                AutoExport.Log(o.PreviewOnly
                    ? "[时序] 全部准备完成 → 预览不录制，不等物理稳定，直接交回画面"
                    : $"[时序] 全部准备完成（换人/换装/碰撞体/去码）→ 等物理稳定 {settleSec:0.#}s → 开录");
            }

            // 动骨稳定期间材质可能被 MaterialEditor 的持久化数据重建过一次，
            // 这里补最后一笔，保证开录时用的就是模板材质。
            if (hasSkin)
            {
                try { SkinMaterialCache.ApplyToAll(o.GlobalSkinCard, true); }
                catch (Exception e) { AutoExport.Log("应用全局皮肤（收尾）失败：" + e.Message); }
                yield return null;
                yield return null;
            }

            // 放到最后：上面每一次换人/换材质（ReloadNoAsync）都会让 BP 从卡数据里重读
            // Auto-Target，早刷会被覆盖回 Off。刷完留几帧让节点约束把骨骼拖到位。
            // 景深先还原：BP 的刷新要按当前画面判断，焦距不对会让选中目标偏。
            if (c.Dof.Ok)
            {
                try { PostProcessingDof.Apply(c.Dof); }
                catch (Exception e) { AutoExport.Log("[后期] 还原景深失败：" + e.Message); }
            }
            if (BpAutoTarget.Available)
            {
                AutoExport.SetPhase("刷新 Auto-Target…");
                IEnumerator bp = null;
                try { bp = BpAutoTarget.RefreshCo(); }
                catch (Exception e) { AutoExport.Log("[BP] 启动刷新失败：" + e.Message); }
                if (bp != null)
                {
                    while (true)
                    {
                        bool moved;
                        try { moved = bp.MoveNext(); }
                        catch (Exception e) { AutoExport.Log("[BP] 刷新失败：" + e.Message); break; }
                        if (!moved) break;
                        yield return bp.Current;
                    }
                }
                for (int f = 0; f < 4; f++) yield return null;
            }

            // 预览到此为止：替换/换装/姿态/碰撞体/去码都做完了，直接交回画面。
            if (o.PreviewOnly)
            {
                AutoExport.HoldTimeline = false;            // 放开时间轴，用户可以自己播着看
                try { ScenePlayerModule.TimelinePause(); } catch (Exception) { }
                AutoExport.Log("[预览] 场景已按导出流程完成替换（未录制）");
                AutoExport.SetPhase("预览完成：可以手动播放检查效果");
                c.Result = "preview";
                c.Aborted = true;
                yield break;
            }
        }
    }
}
