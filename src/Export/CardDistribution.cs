using System;
using System.Collections.Generic;

namespace KKPEHeightLock
{
    internal sealed class CardDistribution
    {
        private readonly Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Random random = new Random();
        private string first;

        internal void Count(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            counts.TryGetValue(path, out int n);
            counts[path] = n + 1;
        }

        internal void NextScene() { first = null; }

        // 隐藏槽不消耗显示序号，始终按第一个显示角色分配。
        internal string PickRole(List<string> pool, string main, int visibleIndex, bool visible,
                                 bool shuffle, out bool useMain)
        {
            int index = visible ? visibleIndex : 0;
            useMain = main != null && (index == 0 || pool.Count == 0);
            return useMain ? main : Pick(pool, main == null ? index : index - 1, shuffle);
        }

        // 从使用次数最少的候选中等概率选择，场景重录沿用首次结果。
        internal string Pick(List<string> pool, int index, bool shuffle)
        {
            if (!shuffle) return pool[index % pool.Count];
            if (index > 0) return pool[random.Next(pool.Count)];
            if (first != null && pool.Contains(first)) return first;
            int min = int.MaxValue, ties = 0;
            foreach (string path in pool)
            {
                counts.TryGetValue(path, out int n);
                if (n < min) { min = n; ties = 0; }
                if (n != min) continue;
                ties++;
                if (random.Next(ties) == 0) first = path;
            }
            return first;
        }
    }
}
