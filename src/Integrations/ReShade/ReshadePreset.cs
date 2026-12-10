using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace KKPEHeightLock
{
    /// <summary>
    /// ReShade 预设只读探针：导出前把「开了哪些效果、本插件那几个参数」打进日志。
    /// 绝不写预设 —— 写了会把手调的值冲掉（导出改窗口尺寸时 ReShade 会重读预设）。
    /// </summary>
    public static class ReshadePreset
    {
        // ============================================================ ReShade

        /// <summary>ReShade 真正会读的预设文件：以 ReShade.ini 里的 PresetPath 为准，取不到再退回默认名。</summary>
        private static string ResolveReshadePresetPath()
        {
            string root = BepInEx.Paths.GameRootPath;
            string fallback = Path.Combine(root, "KK_BloomVignette.ini");
            try
            {
                string ini = Path.Combine(root, "ReShade.ini");
                if (!File.Exists(ini)) return fallback;
                string[] lines = File.ReadAllLines(ini);
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (!t.StartsWith("PresetPath=", StringComparison.OrdinalIgnoreCase)) continue;
                    string v = t.Substring("PresetPath=".Length).Trim();
                    if (v.Length == 0) break;
                    if (v.StartsWith(".\\", StringComparison.Ordinal)) v = v.Substring(2);
                    else if (v.StartsWith("./", StringComparison.Ordinal)) v = v.Substring(2);
                    if (!Path.IsPathRooted(v)) v = Path.Combine(root, v);
                    return v;
                }
            }
            catch (Exception) { }
            return fallback;
        }
        // ---- ReShade 效果名 / technique 名（只用来读预设、写日志）
        private const string FxEffect = "KK_BloomVignette.fx";
        private const string FxTech = "KK_BloomVignette@" + FxEffect;

        /// <summary>
        /// 导出前只读看一眼 ReShade 预设：启用了哪些效果、本插件那几个参数是多少，打进日志。
        /// 绝不写预设文件 —— 写了会把手调的值冲掉（导出改窗口尺寸时 ReShade 会重读预设）。
        /// </summary>
        public static void Inspect()
        {
            try
            {
                string path = ResolveReshadePresetPath();
                if (!File.Exists(path))
                {
                    AutoExport.Log("[ReShade] 没找到预设文件：" + path
                        + "（效果完全按 ReShade 当前状态走，本插件只读不写）");
                    return;
                }

                string techniques = null;
                string section = null;
                var vals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in File.ReadAllLines(path))
                {
                    string t = raw.Trim();
                    if (t.Length == 0) continue;
                    if (t[0] == '[' && t[t.Length - 1] == ']')
                    {
                        section = t.Substring(1, t.Length - 2);
                        continue;
                    }
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = t.Substring(0, eq).Trim();
                    string v = t.Substring(eq + 1).Trim();

                    if (section == null || section.Length == 0)
                    {
                        if (k.Equals("Techniques", StringComparison.OrdinalIgnoreCase)) techniques = v;
                    }
                    else if (section.Equals(FxEffect, StringComparison.OrdinalIgnoreCase))
                    {
                        vals[k] = v;
                    }
                }

                // 用户多半用自己的预设，这里只报「开了哪些效果」，不因为没勾本插件那个效果就报警
                var names = new List<string>();
                if (!string.IsNullOrEmpty(techniques))
                {
                    foreach (var item in techniques.Split(','))
                    {
                        string it = item.Trim();
                        if (it.Length == 0) continue;
                        int at = it.IndexOf('@');
                        names.Add(at > 0 ? it.Substring(0, at) : it);
                    }
                }

                AutoExport.Log("[ReShade] 当前预设：" + Path.GetFileName(path)
                    + "，启用 " + names.Count + " 个效果"
                    + (names.Count > 0 ? "：" + JoinHead(names, 8) : "（空预设）"));

                bool techOn = !string.IsNullOrEmpty(techniques)
                              && techniques.IndexOf(FxTech, StringComparison.OrdinalIgnoreCase) >= 0;

                if (techOn)
                    AutoExport.Log("[ReShade] 本插件的 KK_BloomVignette 也开着：阈值=" + GetVal(vals, "BloomThreshold")
                        + " 泛光=" + GetVal(vals, "BloomIntensity")
                        + " 半径=" + GetVal(vals, "BloomRadius")
                        + " 暗角=" + GetVal(vals, "VignetteStrength")
                        + "（ReShade 面板里的当前值，本插件只读不写）");
                else
                    AutoExport.Log("[ReShade] 当前预设没启用 KK_BloomVignette（泛光/暗角），成片就按你在 ReShade 面板里"
                        + "勾上的效果录；想用插件的泛光/暗角，在 Home 面板里手动勾一下即可。");
            }
            catch (Exception e)
            {
                AutoExport.Log("[ReShade] 读预设失败：" + e.Message + "（不影响导出，效果按 ReShade 当前状态走）");
            }
        }

        /// <summary>把前 n 个效果名拼成一行（多了用「等」收尾），日志别太长。</summary>
        private static string JoinHead(List<string> names, int n)
        {
            var sb = new StringBuilder();
            int show = Math.Min(n, names.Count);
            for (int i = 0; i < show; i++)
            {
                if (i > 0) sb.Append("、");
                sb.Append(names[i]);
            }
            if (names.Count > show) sb.Append(" 等");
            return sb.ToString();
        }

        private static string GetVal(Dictionary<string, string> vals, string key)
        {
            string v;
            return vals.TryGetValue(key, out v) ? v : "?";
        }
    }
}
