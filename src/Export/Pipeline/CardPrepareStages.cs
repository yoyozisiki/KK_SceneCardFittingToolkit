using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>加载场景，保持时间轴暂停。</summary>
    internal sealed class LoadCardStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            // 暂停中就先别开工（ESC 随时可能被按下）
            while (AutoExport.Paused && !AutoExport.CancelRequested) yield return null;
            if (AutoExport.CancelRequested) { c.Aborted = true; yield break; }

            AutoExport.SetPhase("加载场景：" + AutoExport.CurrentSceneName);
            AutoExport.HookSceneLoadEvent();
            var options = c.Options;
            bool replacing = options.ReplaceFemale && (!string.IsNullOrEmpty(options.FemaleCard)
                || (options.SubCards != null && options.SubCards.Count > 0));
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

            // 读卡中点停止，等 Studio 完成读卡后直接交回原场景。
            if (AutoExport.CancelRequested) { AutoExport.HoldTimeline = false; c.Aborted = true; yield break; }

            ScenePlayerModule.TimelinePause();
            if (replacing)
            {
                // Timeline 会沿用上一张卡的播放位置，先归零再等 IK 和动骨更新。
                float before = ScenePlayerModule.TimelineTime;
                if (ScenePlayerModule.TimelineHasContent) ScenePlayerModule.TimelineSeek(0f);
                AutoExport.Log($"[时序] 换人前复位 t={before:F6} → {ScenePlayerModule.TimelineTime:F6}");
                for (int f = 0; f < 10; f++) yield return null;
            }

            // 事件之后贴图/模型还要一点时间上屏，固定给 2 秒，再等相机停稳
            yield return new WaitForSeconds(2f);
            IEnumerator settle = AutoExport.WaitCameraSettle(8f);
            while (settle.MoveNext()) yield return settle.Current;

            for (int f = 0; f < 10; f++) yield return null;

            // 此刻还什么都没改：把景深参数拍一份（换人/驱动时间轴会让焦距按 FOV 重算）
            c.Dof = PostProcessingDof.Capture();
        }
    }

    /// <summary>限制角色灯亮度并替换角色。</summary>
    internal sealed class ReplaceCharactersStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            // 等待相机期间也可能已停止，不再进入换人前的碰撞体处理。
            if (AutoExport.CancelRequested) { AutoExport.HoldTimeline = false; c.Aborted = true; yield break; }
            ExportOptions o = c.Options;

            c.ClampLight = o.ModMapLightMax > 0f || (o.HasSkin
                && (o.ClampCharLight > 0f || o.MinCharLight > 0f));
            if (c.ClampLight)
            {
                AutoExport.SetPhase("限制光照…");
                try { SceneTools.ApplyLightLimits(o); }
                catch (Exception e) { AutoExport.Log("光照调整失败：" + e.Message); }
                yield return null;
            }

            bool hasMain = !string.IsNullOrEmpty(o.FemaleCard);
            bool hasSubs = o.SubCards != null && o.SubCards.Count > 0;
            if (o.ReplaceFemale && (hasMain || hasSubs))
            {
                AutoExport.SetPhase("替换 female：主卡 " + (hasMain ? AutoExport.NameOf(o.FemaleCard, false) : "（无）")
                    + " / 次卡 " + (hasSubs ? o.SubCards.Count + " 张" : "（无）"));
                IEnumerator rep = AutoExport.ReplaceFemale(c);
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

    /// <summary>应用服装预设和部件状态。</summary>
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

    /// <summary>应用起始姿态并清理服装碰撞体引用。</summary>
    internal sealed class PoseStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            if (!c.DidReplace) yield break;

            SceneVisibility.ApplyTeeth(c.HiddenTeeth);
            c.RestoreBpLinks?.Invoke();
            AutoExport.SetPhase("按起始帧校准姿态…");
            if (c.Limbs.Count > 0 || c.Arms.Count > 0 || c.Contacts.Count > 0)
            {
                // Compare rendered bones only after outfit and IK have settled.
                for (int f = 0; f < 5; f++) yield return null;
                yield return new WaitForEndOfFrame();
                foreach (var contact in c.Contacts) contact.Apply();
                if (c.Contacts.Count > 0)
                {
                    for (int f = 0; f < 3; f++) yield return null;
                    yield return new WaitForEndOfFrame();
                    bool retry = false;
                    foreach (var contact in c.Contacts) retry |= contact.RetryConstrainedAnchor();
                    if (retry)
                    {
                        for (int f = 0; f < 5; f++) yield return null;
                        yield return new WaitForEndOfFrame();
                    }
                    foreach (var contact in c.Contacts) contact.Verify();
                }
                if (c.Limbs.Count > 0)
                {
                    for (int f = 0; f < 3; f++) yield return null;
                    yield return new WaitForEndOfFrame();
                    foreach (var limb in c.Limbs) limb.Install();
                    yield return null;
                    yield return new WaitForEndOfFrame();
                }
                foreach (var arm in c.Arms) arm.Check();
                yield return null;
            }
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
            ColliderBindingFix.DetachNewPivots(c.NewPivotCandidates);
            // 动骨保持启用、照常摆动，角色自身的碰撞体保留 → 不穿模、不冻结、不动 male。
            AutoExport.SetPhase("断开衣服动骨的外部碰撞体…");
            try { AutoExport.DetachClothColliders(); }
            catch (Exception e) { AutoExport.Log("[提示] 摘除衣服外部碰撞体绑定失败：" + e.Message); }
            yield return null;
        }

        private static string Yn(bool b) { return b ? "开" : "关"; }
    }

    /// <summary>调整角色腿部碰撞体半径。</summary>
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

    /// <summary>清理场景并静音被隐藏对象的显隐轨道。</summary>
    internal sealed class SceneCleanupStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            ExportOptions o = c.Options;

            // 这一张卡的「该藏」清单从这里开始记（去球/去遮挡/去码各自往里登记）
            SceneTools.ClearSuppressed();
            try { SceneTools.HideConfiguredItems(); }
            catch (Exception e) { AutoExport.Log("[部件隐藏] " + e.Message); }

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

            // 换装可能重新应用场景中的灯光。
            if (c.ClampLight)
            {
                AutoExport.SetPhase("再次限制光照…");
                try { SceneTools.ApplyLightLimits(o); }
                catch (Exception e) { AutoExport.Log("光照再次调整失败：" + e.Message); }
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

    /// <summary>应用皮肤，等待物理稳定，恢复景深并刷新 BP。</summary>
    internal sealed class SkinStage : ICardStage
    {
        public IEnumerator Run(CardContext c)
        {
            ExportOptions o = c.Options;
            bool hasSkin = o.ReuseOriginalSkin ? c.OriginalSkins.Count > 0 : o.HasSkin;

            if (hasSkin)
            {
                AutoExport.SetPhase("应用全局皮肤…");
                try { SkinMaterialCache.Apply(c); }
                catch (Exception e) { AutoExport.Log("应用全局皮肤失败：" + e.Message); }

                yield return null;
                yield return null;
                try { SkinMaterialCache.Apply(c); }
                catch (Exception e) { AutoExport.Log("应用全局皮肤（二次）失败：" + e.Message); }
                yield return null;
            }

            if (c.SingleReplacement != null && !AutoExport.CancelRequested)
            {
                var repair = BpAutoTarget.RepairPair(Singleton<Studio.Studio>.Instance, c.SingleReplacement);
                while (repair.MoveNext()) yield return repair.Current;
            }

            // 导出须在等待物理稳定之前复位。预览在全部处理结束后才复位。
            if (c.DidReplace && !o.PreviewOnly) ResetTimeline();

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
                try { SkinMaterialCache.Apply(c); }
                catch (Exception e) { AutoExport.Log("应用全局皮肤（收尾）失败：" + e.Message); }
                yield return null;
                yield return null;
            }

            PostProcessingDof.Apply(c.Dof);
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

            if (o.PreviewOnly && c.DidReplace)
            {
                var refresh = BpAutoTarget.RefreshSharedTargets();
                while (refresh.MoveNext()) yield return refresh.Current;
            }
            if (c.ClampLight) SceneTools.ApplyLightLimits(o);
            try { SceneTools.ApplyOutfitMaterials(o); }
            catch (Exception e) { AutoExport.Log("[服装材质] " + e.Message); }
            SceneVisibility.ApplyTeeth(c.HiddenTeeth);
            if (o.PreviewOnly && c.DidReplace)
            {
                yield return new WaitForEndOfFrame();
                ResetTimeline();
                for (int f = 0; f < 10; f++) yield return null;
            }
            if (c.DidReplace)
            {
                ColliderBindingFix.DetachNewPivots(c.NewPivotCandidates);
                SceneVisibility.ApplyItems(c.HiddenItemRenderers);
                SceneVisibility.OrderCameraFrame(Singleton<Studio.Studio>.Instance);
                SceneVisibility.ApplyTongues(c.HiddenTongues);
            }
            else SceneVisibility.RestoreScene(Singleton<Studio.Studio>.Instance);
            if (o.AuditSkin)
            {
                yield return new WaitForEndOfFrame();
                try { SkinExposure.Check(c.ScenePath); }
                catch (Exception e) { AutoExport.Log("[肤色] 无法采样：" + e.Message); }
            }

            if (o.PreviewOnly)
            {
                AutoExport.HoldTimeline = false;            // 放开时间轴，用户可以自己播着看
                try { ScenePlayerModule.TimelinePause(); } catch (Exception) { }
                if (!o.AuditSkin) yield return new WaitForEndOfFrame();
                AutoExport.Log("[预览] 场景已按导出流程完成替换（未录制）");
                AutoExport.SetPhase("预览完成：可以手动播放检查效果");
                c.Result = "preview";
                c.Aborted = true;
                yield break;
            }
        }

        private static void ResetTimeline()
        {
            if (!ScenePlayerModule.TimelineHasContent || AutoExport.CancelRequested) return;
            float before = ScenePlayerModule.TimelineTime;
            ScenePlayerModule.TimelinePause();
            ScenePlayerModule.TimelineSeek(0f);
            AutoExport.Log($"[时序] 替换末尾复位 t={before:F6} → {ScenePlayerModule.TimelineTime:F6}");
        }
    }
}
