// 本目录不参与编译（csproj 只收 src/**），留档备查。
// 要重新启用自测：把本文件加回工程，并恢复 AutoTestCards 等配置项、
// 以及原 AutoExport.Diag.cs 的内存采样辅助（LiveMB / CsvRow / GpuSample 等）。

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 自测模式：配置了 AutoTestCards 就自动开跑一批、把诊断数据写文件、然后退出游戏。
    ///
    /// 目的：内存问题不能靠"猜 + 用户手动操作"。用同一批卡、同一套参数跑两组
    /// （开/关全局皮肤），把「已用 / 存活 / Mono 堆 / 工作集 / 对象计数」写到
    /// BepInEx/config/autotest_&lt;tag&gt;.log，再在外面用脚本对比。
    /// 结果目录单独放 UserData/VideoExport/SelfTest/&lt;tag&gt;，不会污染正式批次的续导。
    /// </summary>
    public static partial class AutoExport
    {
        private static bool _selfTestArmed;
        private static string _selfTestTag;
        private static float _selfTestQuitAt;
        private static bool _selfTestQuitCalled;
        private static readonly List<string> _selfTestDiag = new List<string>();

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern void ExitProcess(uint code);

        internal static void TickSelfTest()
        {
            // 收尾：结果文件已经落盘，先请游戏正常退出；Studio 有时不认 Application.Quit，
            // 6 秒后还没退就直接 ExitProcess —— 自测是无人值守的，不能挂在"关不掉"上。
            if (_selfTestQuitAt > 0f)
            {
                float now = Time.realtimeSinceStartup;
                if (!_selfTestQuitCalled && now >= _selfTestQuitAt)
                {
                    _selfTestQuitCalled = true;
                    try { Application.Quit(); } catch (Exception) { }
                }
                if (_selfTestQuitCalled && now >= _selfTestQuitAt + 6f)
                {
                    _selfTestQuitAt = 0f;
                    try { ExitProcess(0); } catch (Exception) { }
                }
                return;
            }

            if (_selfTestArmed || Running) return;

            int n;
            try { n = KKPEHeightLockPlugin.AutoTestCards.Value; }
            catch (Exception) { return; }
            if (n <= 0) return;

            // 等 Studio / 主相机 / VideoExport 都就绪，否则 Start 会直接返回 false
            try
            {
                if (Camera.main == null) return;
                if (UnityEngine.Object.FindObjectOfType<Studio.Studio>() == null) return;
                if (!VeCtl.Ready) return;
            }
            catch (Exception) { return; }

            _selfTestArmed = true;

            string tag;
            try { tag = (KKPEHeightLockPlugin.AutoTestTag.Value ?? "").Trim(); }
            catch (Exception) { tag = ""; }
            if (tag.Length == 0) tag = DateTime.Now.ToString("MMdd_HHmmss");
            _selfTestTag = tag;

            string dir;
            try { dir = KKPEHeightLockPlugin.AutoTestDir.Value ?? ""; }
            catch (Exception) { dir = ""; }

            var scenes = CollectScenes(dir, n);
            if (scenes.Count == 0)
            {
                Log("[自测] 没找到可用的场景卡：" + dir);
                WriteSelfTestResult("场景卡数量为 0，dir=" + dir, false);
                _selfTestTag = null;
                _selfTestQuitAt = Time.realtimeSinceStartup + 5f;
                return;
            }

            // 诊断必须每张都打
            try { KKPEHeightLockPlugin.ExportDiagMemory.Value = 1; } catch (Exception) { }
            BeginCsv(Path.Combine(BepInEx.Paths.ConfigPath, "autotest_" + SafeTag(tag) + ".csv"));

            DumpUndoApi();

            // 模式二：只测 ChangeChara —— 不换场景、不录制，把「Studio 换人本身」单独拎出来量
            string mode = "";
            try { mode = (KKPEHeightLockPlugin.AutoTestMode.Value ?? "").Trim(); }
            catch (Exception) { }
            if (mode.Equals("charchange", StringComparison.OrdinalIgnoreCase))
            {
                StartCharChangeTest(scenes, n);
                return;
            }
            // 模式三：走完整换人流程但不录制（不要 VideoExport），只量内存
            if (mode.Equals("norecord", StringComparison.OrdinalIgnoreCase))
            {
                var host = KKPEHeightLockPlugin.Instance;
                if (host != null) host.StartCoroutine(NoRecordLoop(scenes, n));
                return;
            }

            var o = ExportRequest.Build(scenes);
            o.Merge = false;
            o.KeepSegments = true;
            o.OutputDir = Path.Combine(UserData.Path, "VideoExport", "SelfTest", SafeTag(tag));

            Log($"[自测] tag={tag}，{scenes.Count} 张，输出 {o.OutputDir}");
            Log($"[自测] 皮肤卡={(string.IsNullOrEmpty(o.GlobalSkinCard) ? "（关）" : o.GlobalSkinCard)}"
                + $"，{o.Fps}fps，{o.ResizeWidth}x{o.ResizeHeight}，去码={Yn(o.Decensor)}，去球={Yn(o.RemoveSpheres)}");

            if (!Start(KKPEHeightLockPlugin.Instance, o))
            {
                WriteSelfTestResult("Start() 返回 false（VideoExport 未就绪？）", false);
                _selfTestTag = null;
                _selfTestQuitAt = Time.realtimeSinceStartup + 5f;
            }
        }

        /// <summary>自测批次结束时调用：先静置几轮完整 GC 观察回落，再写结果、退出。</summary>
        private static void SelfTestFinish()
        {
            if (_selfTestTag == null) return;
            var host = KKPEHeightLockPlugin.Instance;
            if (host != null) _host.StartCoroutine(SelfTestSettle(host));
        }

        /// <summary>
        /// 静置观察：连续 6 轮「GC + 终结器 + GC」，每秒一轮。
        /// 如果 MonoUsed 会往下掉，说明前面读到的是"还没被收掉的垃圾"；
        /// 一直不掉，才是活对象或收不走的空洞。
        /// </summary>
        private static IEnumerator SelfTestSettle(MonoBehaviour host)
        {
            for (int i = 0; i < 6; i++)
            {
                try { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
                catch (Exception) { }
                yield return new WaitForSeconds(1f);

                long gpuDed = -1, gpuSha = -1;
                GpuSample(out gpuDed, out gpuSha);
                string line = $"[诊断] 静置#{i + 1} MonoUsed={LiveMB()}MB MonoHeap={MonoHeapMB()}MB"
                    + $" 私有={PrivateMB()}MB 显存={gpuDed}MB 游戏内已用={HeapMB()}MB";
                Log(line);
                SelfTestCollect(line);
            }
            WriteSelfTestResult("", true);
            _selfTestTag = null;
            _selfTestQuitAt = Time.realtimeSinceStartup + 3f;
        }

        private static void WriteSelfTestResult(string note, bool ok)
        {
            string tag = _selfTestTag ?? "manual";
            string path = Path.Combine(BepInEx.Paths.ConfigPath, "autotest_" + SafeTag(tag) + ".log");
            var sb = new StringBuilder();
            sb.AppendLine("# 自测结果 tag=" + tag + "  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("# 成功=" + ok + (string.IsNullOrEmpty(note) ? "" : "  备注=" + note));
            sb.AppendLine("# 场景卡=" + TotalCount + " 张，片段=" + Segments.Count + "，失败=" + Failures.Count);
            for (int i = 0; i < Failures.Count; i++) sb.AppendLine("# 失败：" + Failures[i]);
            sb.AppendLine("# ------------------------------------------------------------");
            for (int i = 0; i < _selfTestDiag.Count; i++) sb.AppendLine(_selfTestDiag[i]);
            try { File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false)); }
            catch (Exception e) { Log("[自测] 写结果失败：" + e.Message); }
            Log("[自测] 结果写入 " + path);
            _selfTestDiag.Clear();
        }

        /// <summary>诊断行同时留一份给自测结果文件。</summary>
        private static void SelfTestCollect(string line)
        {
            if (_selfTestTag == null) return;
            _selfTestDiag.Add(line);
        }

        private static string SafeTag(string s)
        {
            if (string.IsNullOrEmpty(s)) return "run";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            }
            return sb.ToString();
        }

        /// <summary>按和场景列表一致的顺序（先子目录、再文件名自然排序）取前 n 张。</summary>
        private static List<string> CollectScenes(string dir, int n)
        {
            var list = new List<string>();
            int skip = 0;
            try { skip = Math.Max(0, KKPEHeightLockPlugin.AutoTestSkip.Value); }
            catch (Exception) { }
            try
            {
                string root = SceneCatalog.ResolveDir(dir);
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                {
                    Log("[自测] 目录不存在：" + dir);
                    return list;
                }
                var rows = new List<KeyValuePair<string, string>>();   // rel + 全路径
                foreach (string f in Directory.GetFiles(root, "*.png", SearchOption.AllDirectories))
                {
                    string rel = Path.GetDirectoryName(f) ?? "";
                    if (rel.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        rel = rel.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                    rows.Add(new KeyValuePair<string, string>(rel, f));
                }
                rows.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b)
                {
                    int c = string.Compare(a.Key ?? "", b.Key ?? "", StringComparison.OrdinalIgnoreCase);
                    if (c != 0) return c;
                    return NaturalSort.Compare(Path.GetFileNameWithoutExtension(a.Value),
                                              Path.GetFileNameWithoutExtension(b.Value));
                });
                for (int i = skip; i < rows.Count && list.Count < n; i++) list.Add(rows[i].Value);
            }
            catch (Exception e) { Log("[自测] 扫目录失败：" + e.Message); }
            return list;
        }

        // ================================================================ 只测 ChangeChara
        /// <summary>
        /// 只加载一次场景，然后反复 `OCIChar.ChangeChara` 换卡，每次换完做完整 GC 再量。
        /// 目的是把「Studio 换人」从"我们的换人/换装/录制流水线"里单独拎出来：
        /// 如果这样也涨，就与场景加载、录制、我们的后处理都无关。
        /// </summary>
        private static void StartCharChangeTest(List<string> scenes, int n)
        {
            var host = KKPEHeightLockPlugin.Instance;
            if (host == null) return;
            host.StartCoroutine(CharChangeLoop(scenes, n));
        }

        private static IEnumerator CharChangeLoop(List<string> scenes, int n)
        {
            DumpMeApi();
            string scene = scenes[0];
            Log($"[自测-换人] 只加载一张场景：{Path.GetFileName(scene)}，换人 {n} 次");
            BeginCsv(Path.Combine(BepInEx.Paths.ConfigPath, "autotest_charchange.csv"));

            bool ok = false;
            IEnumerator load = LoadScene(scene, delegate(bool r) { ok = r; });
            while (load.MoveNext()) yield return load.Current;
            for (int f = 0; f < 30; f++) yield return null;
            if (!ok) { Log("[自测-换人] 场景加载失败"); FinishSelfTestQuiet(); yield break; }

            // 卡池：用配置里的次卡（同一个池子，顺序取）
            var pool = new List<string>();
            try { pool.AddRange(CardPool.Subs); } catch (Exception) { }
            pool.RemoveAll(delegate(string p) { return string.IsNullOrEmpty(p) || !File.Exists(p); });
            if (pool.Count == 0 && scenes.Count > 1) pool.AddRange(scenes);
            if (pool.Count == 0) { Log("[自测-换人] 没有可用的角色卡"); FinishSelfTestQuiet(); yield break; }

            var females = CollectFemales();
            if (females.Count == 0) { Log("[自测-换人] 场景里没有 female"); FinishSelfTestQuiet(); yield break; }
            var oci = females[0];

            // 先量一次基线
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Log($"[诊断] 换人#0 基线 MonoUsed={LiveMB()}MB MonoHeap={MonoHeapMB()}MB 私有={PrivateMB()}MB");
            CsvRow(0, HeapMB(), LiveMB(), LiveMB(), MonoHeapMB(), PrivateMB(), WorkingSetMB(), 0, 0, -1, -1);

            for (int i = 1; i <= n; i++)
            {
                string card = pool[(i - 1) % pool.Count];
                MaterialSpy.Begin();
                try { oci.ChangeChara(card); }
                catch (Exception e) { Log("[自测-换人] ChangeChara 失败：" + e.Message); }
                for (int f = 0; f < 20; f++) yield return null;
                string spy = MaterialSpy.End();

                int undo = UndoTrim.Clear();
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();

                int used = LiveMB();
                int heap = MonoHeapMB();
                long priv = PrivateMB();
                long ws = WorkingSetMB();
                long sysUsed = -1, sysLimit = -1;
                SystemCommitMB(out sysUsed, out sysLimit);
                long gpuDed = -1, gpuSha = -1;
                GpuSample(out gpuDed, out gpuSha);
                string line = $"[诊断] 换人#{i} MonoUsed={used}MB MonoHeap={heap}MB 私有={priv}MB"
                    + $" 撤销={undo} ChaControl={Count<ChaControl>()} Material={Count<Material>()}"
                    + $" Texture2D={Count<Texture2D>()} {MeStats(oci != null ? oci.charInfo.transform : null)}"
                    + $" 系统提交={sysUsed}/{sysLimit}MB 显存共享={gpuSha}MB GC={GcMode()}"
                    + $" | 材质:{spy}";
                Log(line);
                SelfTestCollect(line);
                CsvRow(i, HeapMB(), used, used, heap, priv, ws, 0, 0, -1, -1);
            }

            Log($"[自测-换人] 完成：{n} 次 ChangeChara");
            FinishSelfTestQuiet();
        }

        private static void FinishSelfTestQuiet()
        {
            WriteSelfTestResult("charchange", true);
            _selfTestTag = null;
            _selfTestQuitAt = Time.realtimeSinceStartup + 3f;
        }

        // ================================================================ 只换人不录制
        /// <summary>
        /// 完整走「加载场景 → 换角色 → 换装/体型/去码」但不录制的流程（PreviewOnly），
        /// 每张卡做完标准清理再量内存。用来把 VideoExport 这个变量彻底拿掉。
        /// </summary>
        private static IEnumerator NoRecordLoop(List<string> scenes, int n)
        {
            BeginCsv(Path.Combine(BepInEx.Paths.ConfigPath, "autotest_norecord_" + SafeTag(_selfTestTag) + ".csv"));
            var o = ExportRequest.Build(scenes);
            o.PreviewOnly = true;
            o.Merge = false;
            o.KeepSegments = true;

            Log($"[自测-不录制] {Math.Min(n, scenes.Count)} 张，主卡={(string.IsNullOrEmpty(o.FemaleCard) ? "（无）" : Path.GetFileName(o.FemaleCard))}"
                + $"，次卡 {o.SubCards.Count} 张，随机={o.SubRandom}，皮肤={(string.IsNullOrEmpty(o.GlobalSkinCard) ? "关" : "开")}");

            for (int i = 0; i < scenes.Count && i < n; i++)
            {
                string scene = scenes[i];
                Log($"---- [不录制 {i + 1}/{Math.Min(n, scenes.Count)}] {Path.GetFileNameWithoutExtension(scene)} ----");

                bool ok = false;
                IEnumerator one = ExportOne(o, scene, null, i + 1, 0, delegate(string p) { ok = !string.IsNullOrEmpty(p); });
                while (one.MoveNext()) yield return one.Current;

                IEnumerator clean = CleanupAfterCard();
                while (clean.MoveNext()) yield return clean.Current;
                try { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); } catch (Exception) { }

                int used = LiveMB();
                int heap = MonoHeapMB();
                long priv = PrivateMB();
                long ws = WorkingSetMB();
                long sysUsed = -1, sysLimit = -1;
                SystemCommitMB(out sysUsed, out sysLimit);
                string line = $"[诊断] 不录制#{i + 1} ok={ok} MonoUsed={used}MB MonoHeap={heap}MB 私有={priv}MB"
                    + $" ChaControl={Count<ChaControl>()} Material={Count<Material>()} Texture2D={Count<Texture2D>()}"
                    + $" 系统提交={sysUsed}/{sysLimit}MB";
                Log(line);
                SelfTestCollect(line);
                CsvRow(i + 1, HeapMB(), used, used, heap, priv, ws, 0, 0, -1, -1);
            }

            Log("[自测-不录制] 完成");
            FinishSelfTestQuiet();
        }
    }
}
