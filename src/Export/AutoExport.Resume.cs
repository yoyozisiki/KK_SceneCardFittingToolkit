using System;
using System.Collections.Generic;
using System.IO;

namespace KKPEHeightLock
{
    /// <summary>
    /// 续导 + 防闪退。
    ///
    /// 一次跑几百张卡时，Mono 的 Boehm GC 堆只会涨不会退（它不把页还给系统），
    /// 涨到系统给不出内存时 mono-2.0-bdwgc.dll 会直接 abort，游戏秒退，分段全留在盘上。
    /// 所以这里做两件事：
    ///   1. 开跑前扫上一次没跑完的批次，已导出的卡跳过，合并时按顺序带上；
    ///   2. 每张卡之间看一眼堆用量，快到头就在卡与卡之间停手，不要等崩溃。
    ///
    /// 认卡方式：优先「序号 + 名字」都对上（片段名就是 s{序号}_{卡名}），
    /// 序号对不上（这次勾的卡和上次不一样）才退回按名字找。
    /// </summary>
    public static partial class AutoExport
    {
        /// <summary>上一次批次里的一段：原始序号、场景卡名、mp4 路径。</summary>
        private sealed class Seg
        {
            public int idx;
            public string name;
            public string path;
            public bool used;
        }

        private static readonly List<Seg> _segs = new List<Seg>();
        private static readonly Dictionary<int, Seg> _segByIndex = new Dictionary<int, Seg>();
        private static readonly Dictionary<string, Seg> _segByName =
            new Dictionary<string, Seg>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _segPaths =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>本次批次自己的完成清单（续导优先读它，读不到才按文件名猜）。</summary>
        private static string _manifestPath;

        /// <summary>本次是被堆上限叫停的（收尾时不合并，等用户重启继续）。</summary>
        private static bool _heapStopped;

        /// <summary>已完成清单文件名：一行「场景名 \t mp4 路径」。</summary>
        private const string ManifestName = "_done.tsv";

        private static void ResetResume()
        {
            _segs.Clear();
            _segByIndex.Clear();
            _segByName.Clear();
            _segPaths.Clear();
            _manifestPath = null;
            _heapStopped = false;
        }

        private static void AddSeg(int idx, string name, string path)
        {
            if (!_segPaths.Add(Path.GetFullPath(path))) return;   // 同一段被记两次（重录过）只算一次
            var s = new Seg();
            s.idx = idx;
            s.name = name ?? "";
            s.path = path;
            _segs.Add(s);
            if (idx > 0 && !_segByIndex.ContainsKey(idx)) _segByIndex[idx] = s;
            if (s.name.Length > 0) _segByName[s.name] = s;
        }

        /// <summary>
        /// 找上一次没跑完的批次，把已完成的片段收进来。
        /// 只在续导开着时调用；ownSegRoot 是本次新建的目录，要排除掉。
        /// </summary>
        private static void PrepareResume(string root, string ownSegRoot)
        {
            ResetResume();
            // 清单每次都写：哪怕这次没开续导，下次想接着导也能认出来
            _manifestPath = Path.Combine(ownSegRoot, ManifestName);
            if (!KKPEHeightLockPlugin.ExportResume.Value) return;

            string batch = FindLatestBatch(root, ownSegRoot);
            if (string.IsNullOrEmpty(batch))
            {
                Log("[续导] 没找到上一次的批次目录，按全新导出处理");
                return;
            }

            LoadManifest(batch);
            if (_segs.Count == 0) LoadFromFileNames(batch);
            if (_segs.Count == 0) return;

            // 上一次的完成清单续进本批次：连续重启两次也不会把前面的卡重导一遍
            SeedManifest();

            Log($"[续导] 上次批次 {Path.GetFileName(batch)}：已完成 {_segs.Count} 段，"
                + "这次会跳过这些卡，合并时按顺序带上");
        }

        /// <summary>把继承来的完成记录写进本批次的清单。</summary>
        private static void SeedManifest()
        {
            if (string.IsNullOrEmpty(_manifestPath)) return;
            try
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < _segs.Count; i++)
                    sb.Append(_segs[i].name).Append('\t').Append(_segs[i].path).Append('\n');
                File.WriteAllText(_manifestPath, sb.ToString(), new System.Text.UTF8Encoding(false));
            }
            catch (Exception e) { Log("[续导] 写完成清单失败：" + e.Message); }
        }

        /// <summary>已完成标记：打过这个标的批次不再参与续导（避免重导老批次时把卡全跳过）。</summary>
        private const string CompletedName = "_completed.txt";

        /// <summary>这一批全部处理完了。</summary>
        private static void MarkBatchComplete(string segRoot)
        {
            try { File.WriteAllText(Path.Combine(segRoot, CompletedName), DateTime.Now.ToString("s")); }
            catch (Exception) { }
        }

        /// <summary>root 下时间戳最新的 segments_* 目录（至少有一段 mp4、且没打完完成标记）。</summary>
        private static string FindLatestBatch(string root, string ownSegRoot)
        {
            try
            {
                if (!Directory.Exists(root)) return null;
                string[] dirs = Directory.GetDirectories(root, "segments_*");
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (int i = dirs.Length - 1; i >= 0; i--)
                {
                    string d = dirs[i];
                    if (string.Equals(Path.GetFullPath(d), Path.GetFullPath(ownSegRoot),
                            StringComparison.OrdinalIgnoreCase)) continue;
                    if (File.Exists(Path.Combine(d, CompletedName))) continue;
                    if (Directory.GetFiles(d, "*.mp4").Length > 0) return d;
                }
            }
            catch (Exception e) { Log("[续导] 扫描旧批次失败：" + e.Message); }
            return null;
        }

        /// <summary>读旧批次的 _done.tsv（一行「场景名 \t mp4 路径」）。</summary>
        private static void LoadManifest(string batchDir)
        {
            string path = Path.Combine(batchDir, ManifestName);
            if (!File.Exists(path)) return;
            try
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    if (string.IsNullOrEmpty(line)) continue;
                    string[] parts = line.Split('\t');
                    if (parts.Length < 2) continue;
                    if (!File.Exists(parts[1])) continue;      // 片段被删了就别算
                    AddSeg(SegmentIndex(parts[1]), parts[0], parts[1]);
                }
            }
            catch (Exception e) { Log("[续导] 读完成清单失败：" + e.Message); }
        }

        /// <summary>老批次没有清单时按文件名还原：s203_#189.mp4 → 序号 203、卡名 #189。</summary>
        private static void LoadFromFileNames(string batchDir)
        {
            try
            {
                string[] files = Directory.GetFiles(batchDir, "*.mp4");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Length; i++)
                {
                    string name = Path.GetFileNameWithoutExtension(files[i]);
                    int cut = name.IndexOf('_');
                    if (cut < 0 || cut + 1 >= name.Length) continue;
                    AddSeg(SegmentIndex(files[i]), name.Substring(cut + 1), files[i]);
                }
            }
            catch (Exception e) { Log("[续导] 按文件名还原失败：" + e.Message); }
        }

        /// <summary>从 s203_xxx.mp4 里取 203，取不到返回 0。</summary>
        private static int SegmentIndex(string mp4)
        {
            try
            {
                string name = Path.GetFileNameWithoutExtension(mp4);
                if (name.Length < 2 || name[0] != 's') return 0;
                int i = 1, v = 0;
                while (i < name.Length && name[i] >= '0' && name[i] <= '9')
                {
                    v = v * 10 + (name[i] - '0');
                    i++;
                }
                return i > 1 ? v : 0;
            }
            catch (Exception) { return 0; }
        }

        /// <summary>
        /// 这张卡上次已经导过了就返回它的 mp4，否则 null。
        /// 先按「序号一致 + 名字一致」认，最可靠；对不上再按名字找一段还没被用掉的。
        /// </summary>
        private static string ResumedSegmentFor(string sceneFile, int index)
        {
            if (_segs.Count == 0) return null;
            string name;
            try { name = Path.GetFileNameWithoutExtension(sceneFile); }
            catch (Exception) { return null; }

            Seg s;
            if (_segByIndex.TryGetValue(index, out s) && !s.used
                && string.Equals(s.name, name, StringComparison.OrdinalIgnoreCase))
            {
                s.used = true;
                return s.path;
            }

            if (_segByName.TryGetValue(name, out s) && !s.used)
            {
                s.used = true;
                return s.path;
            }
            return null;
        }

        /// <summary>
        /// 合并前补队：上次已导完、但这次没勾进来的卡，按片段序号排好放在最前面。
        /// 用户如果这次只勾了剩下的卡，成片顺序依然和原来一致。
        /// </summary>
        internal static List<string> ResumedLeftovers()
        {
            var extra = new List<Seg>();
            for (int i = 0; i < _segs.Count; i++)
                if (!_segs[i].used) extra.Add(_segs[i]);
            extra.Sort(delegate(Seg a, Seg b)
            {
                int ka = a.idx > 0 ? a.idx : int.MaxValue;
                int kb = b.idx > 0 ? b.idx : int.MaxValue;
                return ka.CompareTo(kb);
            });
            var list = new List<string>(extra.Count);
            for (int i = 0; i < extra.Count; i++) list.Add(extra[i].path);
            return list;
        }

        /// <summary>记一行完成清单，下次续导比按文件名猜更准。</summary>
        private static void AppendManifest(string sceneFile, string mp4)
        {
            if (string.IsNullOrEmpty(_manifestPath)) return;
            try
            {
                string name;
                try { name = Path.GetFileNameWithoutExtension(sceneFile); }
                catch (Exception) { name = sceneFile; }
                File.AppendAllText(_manifestPath, name + "\t" + mp4 + "\n");
            }
            catch (Exception) { }
        }

        /// <summary>当前托管堆（MB）。Boehm 只涨不退，所以这个数只增不减。</summary>
        internal static int HeapMB()
        {
            try { return (int)(GC.GetTotalMemory(false) / 1048576L); }
            catch (Exception) { return 0; }
        }

        /// <summary>堆是否已经超过配置上限（0 = 不检查）。</summary>
        private static bool HeapOverLimit()
        {
            int limit;
            try { limit = KKPEHeightLockPlugin.ExportHeapLimitMB.Value; }
            catch (Exception) { return false; }
            if (limit <= 0) return false;
            int mb = HeapMB();
            if (mb < limit) return false;
            _heapStopped = true;
            Log($"[内存] 托管堆 {mb}MB ≥ 上限 {limit}MB：在两张卡之间停手，避免 GC 申请不到内存直接闪退。"
                + "已录片段全部保留，重启游戏后再点一次导出就能接着导（会自动跳过已完成的卡）。");
            SetPhase("已自动停止（内存到顶）：重启游戏后再点导出继续");
            return true;
        }
    }
}
