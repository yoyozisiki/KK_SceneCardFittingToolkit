using System;
using System.Text;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 衣物部件目录：枚举名 → 显示名 / 可选状态，以及配置里 "0,0,3,…" 串的解析。
    /// 纯数据，不碰场景对象（导出流水与界面共用）。
    /// </summary>
    public static class ClothesCatalog
    {
        // Studio order. The saved configuration still uses the native nine indices.
        internal static readonly int[] DisplaySlots = { 0, 1, 2, 3, 5, 4, 6, 8 };
        private static string[] _clothesKindNames;

        /// <summary>
        /// ChaFileDefine.ClothesKind 的成员名，顺序就是 SetClothesState 的 kind 参数。
        /// KKS 是 9 个：top, bottom, bra, shorts, gloves, pantyhose, socks, shoes_inner, shoes_outer。
        /// 用 Enum.GetNames 取而不是写死 —— KK 只有 8 个，写死会越界。
        /// </summary>
        public static string[] Names
        {
            get
            {
                if (_clothesKindNames == null)
                {
                    try { _clothesKindNames = Enum.GetNames(typeof(ChaFileDefine.ClothesKind)); }
                    catch (Exception) { _clothesKindNames = new string[0]; }
                }
                return _clothesKindNames;
            }
        }

        /// <summary>部件名的中文显示（认不出来的就用原名）。
        /// KKS 的枚举名是 top / bot / bra / shorts / gloves / panst / socks /
        /// shoes_inner / shoes_outer，别照 KK 的写法猜。</summary>
        public static string ClothesKindLabel(int i)
        {
            var names = Names;
            if (i < 0 || i >= names.Length) return "#" + i;
            switch (names[i].ToLowerInvariant())
            {
                case "top": return L10n.T("上衣");
                case "bot":
                case "bottom": return L10n.T("下衣");
                case "bra": return L10n.T("胸罩");
                case "shorts": return L10n.T("内裤");
                case "gloves": return L10n.T("手套");
                case "panst":
                case "pantst":
                case "pantyhose": return L10n.T("连裤袜");
                case "socks": return L10n.T("袜子");
                case "shoes": return L10n.T("鞋子");
                case "shoes_inner":
                case "shoes_outer": return L10n.T("鞋子");
                default: return names[i];
            }
        }

        /// <summary>
        /// 某个部件能选哪些状态字节。不同部位不一样 —— 内裤多一个「半脱2」，
        /// 手套/袜子/鞋只有「穿 / 脱」。和 4_AutoSceneExport 的 PART_CHOICES 一致。
        /// </summary>
        public static int[] ClothesKindStates(int i)
        {
            var names = Names;
            string n = (i >= 0 && i < names.Length) ? names[i].ToLowerInvariant() : "";
            switch (n)
            {
                case "shorts":
                    return new[] { 0, 1, 2, 3 };
                case "gloves":
                case "socks":
                case "shoes":
                case "shoes_inner":
                case "shoes_outer":
                    return new[] { 0, 3 };
                default:
                    return new[] { 0, 1, 3 };
            }
        }

        /// <summary>状态字节 → 中文。0 穿 / 1 半脱 / 2 半脱2 / 3 脱。</summary>
        public static string ClothesStateLabel(int state)
        {
            switch (state)
            {
                case 0: return L10n.T("穿");
                case 1: return L10n.T("半脱");
                case 2: return L10n.T("半脱2");
                case 3: return L10n.T("脱");
                default: return "?";
            }
        }

        /// <summary>把配置里那串 "0,0,3,..." 解析成定长数组，缺的补 -1（不改）。</summary>
        public static int[] ParseClothesParts(string s, int count)
        {
            var arr = new int[Mathf.Max(0, count)];
            for (int i = 0; i < arr.Length; i++) arr[i] = -1;
            if (string.IsNullOrEmpty(s)) return arr;
            var bits = s.Split(',');
            for (int i = 0; i < bits.Length && i < arr.Length; i++)
            {
                int v;
                if (int.TryParse(bits[i].Trim(), out v) && v >= -1 && v <= 3) arr[i] = v;
            }
            return arr;
        }

        /// <summary>数组序列化回配置串。</summary>
        public static string FormatClothesParts(int[] arr)
        {
            if (arr == null || arr.Length == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < arr.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(arr[i]);
            }
            return sb.ToString();
        }
    }
}
