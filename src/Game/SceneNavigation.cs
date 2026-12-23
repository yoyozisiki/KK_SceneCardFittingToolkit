using System;
using System.Collections.Generic;
using System.IO;

namespace KKPEHeightLock
{
    internal static class SceneNavigation
    {
        // O/P 只看当前卡的同级文件。尚未载入场景时，才从播放器选定的目录起步。
        internal static string Adjacent(string currentPath, string initialDir, bool next)
        {
            string current = string.IsNullOrEmpty(currentPath) ? null : Path.GetFullPath(currentPath);
            string dir = current == null ? initialDir : Path.GetDirectoryName(current);
            if (!Directory.Exists(dir)) return null;

            var files = new List<string>();
            foreach (string file in Directory.GetFiles(Path.GetFullPath(dir), "*.png", SearchOption.TopDirectoryOnly))
            {
                // .NET Framework 的三字母通配符也可能匹配更长的扩展名。
                if (string.Equals(Path.GetExtension(file), ".png", StringComparison.OrdinalIgnoreCase))
                    files.Add(file);
            }
            if (files.Count == 0) return null;
            // 当前卡已在外部删除时，仍把原路径放进本次排序，作为 O/P 的起点。
            // 只在内存中占位，前后移动一格就能找到仍然存在的邻卡。
            if (current != null && !files.Exists(f => string.Equals(f, current, StringComparison.OrdinalIgnoreCase)))
                files.Add(current);
            SortNatural(files);
            if (current == null) return next ? files[0] : files[files.Count - 1];
            if (files.Count == 1) return null; // 不重载唯一的一张，避免丢失未保存的编辑。
            int index = files.FindIndex(f => string.Equals(f, current, StringComparison.OrdinalIgnoreCase));
            return files[(index + (next ? 1 : -1) + files.Count) % files.Count];
        }

        internal static void SortNatural(List<string> files)
        {
            files.Sort((a, b) =>
            {
                int order = NaturalSort.Compare(Path.GetFileName(a), Path.GetFileName(b));
                // 1.png 与 01.png 的数值相同，仍须保证两次扫描的顺序一致。
                return order != 0 ? order : string.CompareOrdinal(a, b);
            });
        }
    }
}
