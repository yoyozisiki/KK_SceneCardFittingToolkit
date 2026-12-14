using System;
using System.Collections.Generic;
using System.IO;

namespace KKPEHeightLock
{
    /// <summary>按序号和卡名匹配已完成的片段，队列变更时按卡名回退。</summary>
    internal sealed class ResumeManifest
    {
        /// <summary>上一次批次里的一段：原始序号、场景卡名、mp4 路径。</summary>
        private sealed class Seg
        {
            public int idx;
            public string name;
            public string path;
            public bool used;
            public string firstSub;
        }

        private readonly List<Seg> _segs = new List<Seg>();
        private readonly Dictionary<int, Seg> _segByIndex = new Dictionary<int, Seg>();
        private readonly Dictionary<string, Seg> _segByName =
            new Dictionary<string, Seg>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _segPaths =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>本次批次自己的完成清单（续导优先读它，读不到才按文件名猜）。</summary>
        private readonly string _manifestPath;
        private readonly bool _hevc;

        /// <summary>已完成清单文件名：一行「场景名 \t mp4 路径 \t 首张次卡」。</summary>
        private const string ManifestName = "_done.tsv";

        private void AddSeg(int idx, string name, string path, string firstSub = null)
        {
            if (!Files.IsMp4Finalized(path, _hevc))
            {
                AutoExport.Log("[续导] 片段不完整或编码不符，跳过复用：" + path);
                return;
            }
            if (!_segPaths.Add(Path.GetFullPath(path))) return;   // 同一段被记两次（重录过）只算一次
            var s = new Seg();
            s.idx = idx;
            s.name = name ?? "";
            s.path = path;
            s.firstSub = firstSub;
            _segs.Add(s);
            if (idx > 0 && !_segByIndex.ContainsKey(idx)) _segByIndex[idx] = s;
            if (s.name.Length > 0) _segByName[s.name] = s;
        }

        /// <summary>
        /// 找上一次没跑完的批次，把已完成的片段收进来。
        /// </summary>
        internal ResumeManifest(string root, string ownSegRoot, CardDistribution distribution, bool hevc)
        {
            // 清单每次都写：哪怕这次没开续导，下次想接着导也能认出来
            _hevc = hevc;
            _manifestPath = Path.Combine(ownSegRoot, ManifestName);
            if (!Cfg.ExportResume.Value) return;

            string batch = FindLatestBatch(root, ownSegRoot);
            if (string.IsNullOrEmpty(batch))
            {
                AutoExport.Log("[续导] 没找到上一次的批次目录，按全新导出处理");
                return;
            }

            LoadManifest(batch);
            if (_segs.Count == 0) LoadFromFileNames(batch);
            if (_segs.Count == 0) return;

            // 上一次的完成清单续进本批次：连续重启两次也不会把前面的卡重导一遍
            foreach (var seg in _segs) distribution.Count(seg.firstSub);
            SeedManifest();

            AutoExport.Log($"[续导] 上次批次 {Path.GetFileName(batch)}：已完成 {_segs.Count} 段，"
                + "这次会跳过这些卡，合并时按顺序带上");
        }

        /// <summary>把继承来的完成记录写进本批次的清单。</summary>
        private void SeedManifest()
        {
            if (string.IsNullOrEmpty(_manifestPath)) return;
            try
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < _segs.Count; i++)
                    sb.Append(_segs[i].name).Append('\t').Append(_segs[i].path).Append('\t').Append(_segs[i].firstSub).Append('\n');
                File.WriteAllText(_manifestPath, sb.ToString(), new System.Text.UTF8Encoding(false));
            }
            catch (Exception e) { AutoExport.Log("[续导] 写完成清单失败：" + e.Message); }
        }

        /// <summary>已完成标记：打过这个标的批次不再参与续导（避免重导老批次时把卡全跳过）。</summary>
        private const string CompletedName = "_completed.txt";

        /// <summary>这一批全部处理完了。</summary>
        internal static void MarkBatchComplete(string segRoot)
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
            catch (Exception e) { AutoExport.Log("[续导] 扫描旧批次失败：" + e.Message); }
            return null;
        }

        /// <summary>读旧批次的 _done.tsv（一行「场景名 \t mp4 路径 \t 首张次卡」）。</summary>
        private void LoadManifest(string batchDir)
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
                    AddSeg(SegmentIndex(parts[1]), parts[0], parts[1], parts.Length > 2 ? parts[2] : null);
                }
            }
            catch (Exception e) { AutoExport.Log("[续导] 读完成清单失败：" + e.Message); }
        }

        /// <summary>老批次没有清单时按文件名还原：s203_#189.mp4 → 序号 203、卡名 #189。</summary>
        private void LoadFromFileNames(string batchDir)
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
            catch (Exception e) { AutoExport.Log("[续导] 按文件名还原失败：" + e.Message); }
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
        internal string Take(string sceneFile, int index)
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
        internal List<string> Leftovers()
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
        internal void Append(string sceneFile, string mp4, string firstSub)
        {
            if (string.IsNullOrEmpty(_manifestPath)) return;
            try
            {
                string name;
                try { name = Path.GetFileNameWithoutExtension(sceneFile); }
                catch (Exception) { name = sceneFile; }
                File.AppendAllText(_manifestPath, name + "\t" + mp4 + "\t" + firstSub + "\n");
            }
            catch (Exception) { }
        }

    }
}
