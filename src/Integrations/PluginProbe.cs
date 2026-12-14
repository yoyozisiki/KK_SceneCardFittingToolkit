using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace KKPEHeightLock
{
    /// <summary>
    /// 启动时把「我们能靠上的第三方集成」逐个验一遍，一行一个打日志。
    ///
    /// 目的是把「私有字段改名 / 插件没装 / 版本不兼容」这类问题提前到启动时暴露，
    /// 而不是跑完一张卡才发现 Configure 返回 false。这里只做探测与报告，
    /// 不改变任何功能路径 —— 各集成自己仍然会在用时安全降级。
    /// </summary>
    internal static class PluginProbe
    {
        private static bool _done;

        internal static bool VideoExport { get; private set; }
        internal static bool MaterialEditor { get; private set; }
        internal static bool Timeline { get; private set; }
        internal static bool Kkpe { get; private set; }
        internal static bool ReShade { get; private set; }
        internal static bool BetterPenetration { get; private set; }

        internal static void Run()
        {
            if (_done) return;
            _done = true;

            VideoExport = ProbeVideoExport();
            MaterialEditor = ProbeMaterialEditor();
            Timeline = ProbeTimeline();
            Kkpe = ProbeKkpe();
            ReShade = ProbeReShade();
            BetterPenetration = ProbeBetterPenetration();

            if (!VideoExport)
                AutoExport.Log("[集成] VideoExport 不可用 → 批量导出无法开始（录制通路没了）");
            if (!Timeline)
                AutoExport.Log("[集成] Timeline 不可用 → 时长退回下限，短卡循环补齐");
            if (!Kkpe)
                AutoExport.Log("[集成] KKPE 不可用 → 碰撞体误吸附修复、身高锁都会跳过");
            if (!BetterPenetration)
                AutoExport.Log("[集成] BetterPenetration 不可用 → 出片/存卡前不刷新 Auto-Target");
            if (!ReShade)
                AutoExport.Log("[集成] ReShade 不可用 → 成片没有泛光/暗角（不影响导出）");
        }

        // ---------------------------------------------------------------- VideoExport

        /// <summary>关键私有字段一个都不能少：Binding 本身就要求这三个存在，缺一个必然录不了。</summary>
        private static readonly string[] VeRequired =
            { "_limitDuration", "_selectedLimitDuration", "_limitDurationNumber", "_outputFolder", "_isRecording" };

        private static readonly string[] VeMethods = { "RecordVideo", "StopRecording" };

        private static bool ProbeVideoExport()
        {
            Assembly a = FindAssembly("VideoExport");
            Type t = a != null ? SafeType(a, "VideoExport.VideoExport") : null;
            if (t == null)
            {
                AutoExport.Log("[集成] VideoExport：没找到（未安装或未加载）");
                return false;
            }

            var missing = new List<string>();
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            for (int i = 0; i < VeRequired.Length; i++)
                if (t.GetField(VeRequired[i], inst) == null) missing.Add(VeRequired[i]);
            for (int i = 0; i < VeMethods.Length; i++)
                if (t.GetMethod(VeMethods[i], inst) == null) missing.Add(VeMethods[i] + "()");

            if (missing.Count > 0)
            {
                AutoExport.Log("[集成] VideoExport " + Ver(a) + "：字段/方法对不上 → " + string.Join("、", missing.ToArray())
                    + "（大概率是版本不兼容，录制会失败）");
                return false;
            }
            AutoExport.Log("[集成] VideoExport " + Ver(a) + "：可用");
            return true;
        }

        // ---------------------------------------------------------------- MaterialEditor

        private static bool ProbeMaterialEditor()
        {
            bool ok = MaterialEditorBridge.Probe();
            Assembly a = FindAssembly("MaterialEditor");
            if (!ok)
            {
                // 启动这一刻插件可能还没把控制器/CopyData 建好，桥在真正用到时会重新初始化，
                // 所以这里只说「没就绪」，不说「坏了」。
                AutoExport.Log("[集成] MaterialEditor：启动时还没就绪（用到时会重新尝试）"
                    + "；若一直如此，全局皮肤只能按 shader 名硬换，贴图不会跟着走");
                return false;
            }
            AutoExport.Log("[集成] MaterialEditor " + Ver(a) + "：可用");
            return true;
        }

        // ---------------------------------------------------------------- Timeline

        private static bool ProbeTimeline()
        {
            Assembly a = FindAssembly("Timeline");
            if (a == null)
            {
                AutoExport.Log("[集成] Timeline：没找到（未安装或未加载）");
                return false;
            }
            AutoExport.Log("[集成] Timeline " + Ver(a) + "：可用");
            return true;
        }

        // ---------------------------------------------------------------- KKPE

        /// <summary>KKS 侧的程序集叫 KKSPE（KK 侧才叫 HSPE/KPLE）。</summary>
        private static bool ProbeKkpe()
        {
            Assembly a = FindAssembly("KKSPE") ?? FindAssembly("KKPE");
            if (a == null)
            {
                AutoExport.Log("[集成] KKPE：没找到（未安装或未加载）");
                return false;
            }
            bool colliders = SafeType(a, "HSPE.AMModules.CollidersEditor") != null;
            AutoExport.Log("[集成] KKPE " + Ver(a) + (colliders
                ? "：可用"
                : "：可用，但没有 CollidersEditor → 碰撞体误吸附修复会跳过"));
            return true;
        }

        // ---------------------------------------------------------------- BetterPenetration

        /// <summary>只认 Studio 侧的控制器：出片和存卡用的都是它的 Auto-Target。</summary>
        private static bool ProbeBetterPenetration()
        {
            Assembly a = FindAssembly("KKS_Studio_BetterPenetration") ?? FindAssembly("KK_Studio_BetterPenetration");
            if (a == null)
            {
                AutoExport.Log("[集成] BetterPenetration：没找到（未安装或未加载）");
                return false;
            }
            if (!BpAutoTarget.Available)
            {
                AutoExport.Log("[集成] BetterPenetration " + PluginVersion(a) + "：版本对不上（控制器/属性找不到）→ 自动刷新跳过");
                return false;
            }
            AutoExport.Log("[集成] BetterPenetration " + PluginVersion(a) + "：可用（出片/存卡前会刷新 Auto-Target）");
            return true;
        }

        /// <summary>
        /// 打 [BepInPlugin] 里写的版本（BP 官方 5.x 是 5.1.x，我们自编的 4.5.5.0 也是这个值）。
        /// 程序集版本对我们自己编的 dll 是 1.0.0.0，没有参考意义。
        /// </summary>
        private static string PluginVersion(Assembly a)
        {
            try
            {
                foreach (var at in a.GetCustomAttributes(false))
                {
                    if (at == null || at.GetType().Name != "BepInPlugin") continue;
                    var p = at.GetType().GetProperty("Version");
                    string v = p != null ? p.GetValue(at, null) as string : null;
                    if (!string.IsNullOrEmpty(v)) return "v" + v;
                }
            }
            catch (Exception) { }
            return Ver(a);
        }

        // ---------------------------------------------------------------- ReShade
        /// <summary>ReShade 是原生注入，不在 BepInEx 插件表里：只看它那两个文件在不在。</summary>
        private static bool ProbeReShade()
        {
            try
            {
                string root = BepInEx.Paths.GameRootPath;
                bool dll = File.Exists(Path.Combine(root, "dxgi.dll"))
                           || File.Exists(Path.Combine(root, "d3d11.dll"));
                bool ini = File.Exists(Path.Combine(root, "ReShade.ini"));
                if (dll && ini)
                {
                    AutoExport.Log("[集成] ReShade：可用（泛光/暗角由它实时出）");
                    return true;
                }
                AutoExport.Log("[集成] ReShade：不完整（dxgi=" + dll + "，ReShade.ini=" + ini + "）→ 成片没有泛光/暗角");
                return false;
            }
            catch (Exception) { return false; }
        }

        // ---------------------------------------------------------------- 公用

        private static Assembly FindAssembly(string name)
        {
            var asms = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < asms.Length; i++)
            {
                try
                {
                    if (string.Equals(asms[i].GetName().Name, name, StringComparison.OrdinalIgnoreCase))
                        return asms[i];
                }
                catch (Exception) { }
            }
            return null;
        }

        private static Type SafeType(Assembly a, string fullName)
        {
            try { return a.GetType(fullName, false); }
            catch (Exception) { return null; }
        }

        private static string Ver(Assembly a)
        {
            if (a == null) return "";
            try
            {
                var v = a.GetName().Version;
                return v != null ? "v" + v.ToString(3) : "";
            }
            catch (Exception) { return ""; }
        }
    }
}
