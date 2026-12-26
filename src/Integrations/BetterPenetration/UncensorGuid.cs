using System;
using System.Collections;

namespace KKPEHeightLock
{
    internal static class UncensorGuid
    {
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
            return match;
        }
    }
}
