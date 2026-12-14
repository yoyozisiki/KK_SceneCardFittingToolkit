using System;

namespace KKPEHeightLock
{
    /// <summary>按数字大小比较文件名，使场景 9 排在场景 10 前。</summary>
    public static class NaturalSort
    {
        public static int Compare(string a, string b)
        {
            if (a == null) a = "";
            if (b == null) b = "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    long va = 0, vb = 0;
                    try
                    {
                        va = long.Parse(a.Substring(si, i - si));
                        vb = long.Parse(b.Substring(sj, j - sj));
                    }
                    catch (Exception) { }
                    if (va != vb) return va < vb ? -1 : 1;
                }
                else
                {
                    if (a[i] != b[j]) return a[i] < b[j] ? -1 : 1;
                    i++; j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }
}
