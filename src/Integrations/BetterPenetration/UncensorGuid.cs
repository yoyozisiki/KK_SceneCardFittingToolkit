using System;
using System.Collections;

namespace KKPEHeightLock
{
    internal static class UncensorGuid
    {
        // 只在约束明确依赖 BP 目标骨时使用。优先保留本机安装的精确型号。
        internal static string BodyForTarget(IDictionary installed, string saved, string sceneBody = null)
        {
            if (installed == null || (saved != null && installed.Contains(saved))) return null;
            var match = Correction(installed, "BodyGUID", saved, false);
            if (match != null) return match;
            string model;
            switch (saved?.ToLowerInvariant())
            {
                case "bp.profundis_nt": model = "BP.profundis"; break;
                case "bp.sac_innie":
                case "bp.sac_innie_nt":
                case "bp.sac_clit2": model = "BP.innie"; break;
                case null:
                case "": model = sceneBody; break;
                default: return null;
            }
            return model != null && installed.Contains(model) ? model : null;
        }

        // null 表示原值保持不变。已指定但未安装的模型不能被默认值覆盖。
        internal static string Correction(IDictionary installed, string field, object raw, bool maleWithTarget)
        {
            if (raw != null && !(raw is string)) return null;
            var saved = raw as string;
            if (string.IsNullOrWhiteSpace(saved))
                return maleWithTarget && field == "PenisGUID" && installed.Contains("BP_SoS") ? "BP_SoS" : null;
            if (installed.Contains(saved)) return null;

            string match = null;
            foreach (var key in installed.Keys)
            {
                if (!(key is string id) || !string.Equals(id, saved, StringComparison.OrdinalIgnoreCase)) continue;
                if (match != null) return null;
                match = id;
            }
            if (match == null && maleWithTarget && field == "PenisGUID" &&
                string.Equals(saved, "BP.SAC.Dong", StringComparison.OrdinalIgnoreCase) &&
                installed.Contains("BP.SAC_Dong")) return "BP.SAC_Dong";
            return match;
        }
    }
}
