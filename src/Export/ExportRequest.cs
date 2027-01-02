using System;
using System.Collections.Generic;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>从当前配置和选卡结果构建导出参数。</summary>
    public static class ExportRequest
    {
        /// <summary>按当前配置组一份导出参数。scenes = 场景卡绝对路径，顺序即成片顺序。</summary>
        public static ExportOptions Build(List<string> scenes)
        {
            var o = new ExportOptions();
            if (scenes != null) o.Scenes.AddRange(scenes);

            o.FemaleCard = CardPool.Main;
            o.SubCards = new List<string>(CardPool.Subs);
            o.SubRandom = CardPool.RandomOrder;
            o.ReplaceFemale = Cfg.ExportReplaceFemale.Value;
            o.ReplaceHidden = Cfg.ExportReplaceHidden.Value;

            o.ShapeFromScene = Cfg.ExportShapeFromScene.Value;
            o.LimbRetarget = Cfg.LimbRetarget.Value;
            o.CheckArmFlip = Cfg.ExportArmCheck.Value;
            o.TestContactFit = Cfg.TestContactFit.Value;
            o.HeadContactDistance = Cfg.HeadContactDistance.Value;
            o.PelvisContactDistance = Cfg.PelvisContactDistance.Value;
            o.InheritHiddenTeeth = Cfg.InheritHiddenTeeth.Value;
            o.BustFromScene = Cfg.ExportBustFromScene.Value;
            o.BoneFromScene = Cfg.ExportBoneFromScene.Value;
            o.LockHeight = Cfg.ExportLockHeight.Value;

            o.Outfit = Cfg.ExportOutfit.Value;
            o.ClothesParts = (int[])ClothesPartSettings.Values.Clone();
            if (o.ClothesParts.Length == 9) o.ClothesParts[7] = o.ClothesParts[8];

            o.Decensor = Cfg.ExportDecensor.Value;
            o.RemoveSpheres = Cfg.ExportRemoveSpheres.Value;
            o.RemoveBloom = Cfg.ExportRemoveBloom.Value;
            o.MaleAlpha = Cfg.ExportMaleAlpha.Value;
            o.MaleAlphaEnabled = Cfg.ExportMaleAlphaEnabled.Value;
            o.ClampCharLight = Cfg.ExportClampCharLight.Value;
            o.SkirtColliderScale = Mathf.Max(1f, Cfg.ExportSkirtColliderScale.Value);
            o.SkirtColliderBones = Cfg.ExportSkirtColliderBones.Value;
            o.ReuseOriginalSkin = Cfg.ExportOriginalSkin.Value;
            o.GlobalSkinCard = o.ReuseOriginalSkin ? "" : ResolveUserDataPath(PathFix.Read(Cfg.ExportGlobalSkinCard.Value));
            o.MinSeconds = Cfg.ExportMinSeconds.Value;
            o.FadeSeconds = Cfg.ExportFadeSeconds.Value;
            o.TimelineSpeed = Mathf.Clamp(Cfg.ExportTimelineSpeed.Value, 0.1f, 4f);
            o.MinCharLight = Cfg.ExportMinCharLight.Value;
            o.ModMapLightMax = Cfg.ExportModMapLightMax.Value;
            o.AuditSkin = Cfg.ExportAuditSkin.Value;
            o.PartColors = Array.ConvertAll(Cfg.PartColors, c => c.Value);
            o.PartCards = Array.ConvertAll(Cfg.PartCards, c => c.Value);
            o.ShoeLegSkin = Cfg.ExportShoeLegSkin.Value;
            o.WaistAlpha = Mathf.Clamp01(Cfg.ExportWaistAlpha.Value);
            o.H265 = Cfg.ExportH265.Value;
            o.Fps = Mathf.Clamp(Cfg.ExportFps.Value, 1, 240);
            o.ResizeWidth = Mathf.Max(0, Cfg.ExportResizeWidth.Value);
            o.ResizeHeight = Mathf.Max(0, Cfg.ExportResizeHeight.Value);
            o.OutputDir = SceneCatalog.ResolveDir(PathFix.Read(Cfg.ExportOutputDir.Value));
            o.Merge = Cfg.ExportMerge.Value;
            o.KeepSegments = Cfg.ExportKeepSegments.Value;
            o.UncapFps = Cfg.ExportUncapFps.Value;

            // 后期只剩 ReShade 一条路：泛光/暗角在 present 之后加，
            // 只有 KKReshade 的共享内存通路能抓到（代价是用不了零拷贝）。
            // 强度不在这里传：ReShade 面板里是什么就是什么，插件不碰预设。
            o.RealtimeFx = true;
            o.ScreenshotPluginIndex = 2;
            return o;
        }

        /// <summary>配置里的皮肤卡路径：相对路径按 UserData 根解析。</summary>
        private static string ResolveUserDataPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            try
            {
                if (System.IO.Path.IsPathRooted(p)) return p;
                return System.IO.Path.Combine(BepInEx.Paths.GameRootPath, "UserData", p);
            }
            catch (Exception) { return p; }
        }

        /// <summary>组参数并开跑。返回 false = 没启动（没勾卡 / VideoExport 没就绪）。</summary>
        public static bool Start(List<string> scenes)
        {
            bool ok = AutoExport.Start(KKPEHeightLockPlugin.Instance, Build(scenes));
            // 这一批的清单留着：分几次导的时候点「上次勾选」就能原样恢复
            if (ok) SceneCatalog.SaveQueue(scenes);
            return ok;
        }

        /// <summary>
        /// 预览：同样的参数，只走替换流程不录制（不需要 VideoExport）。
        /// </summary>
        public static bool StartPreview(List<string> scenes)
        {
            return StartPreview(scenes, forceFemale: false);
        }

        internal static bool StartPreview(List<string> scenes, bool forceFemale)
        {
            var o = Build(scenes);
            if (forceFemale) o.ReplaceFemale = true;
            o.PreviewOnly = true;
            return AutoExport.StartPreview(KKPEHeightLockPlugin.Instance, o);
        }
    }
}
