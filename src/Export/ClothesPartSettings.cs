using System;

namespace KKPEHeightLock
{
    /// <summary>缓存服装部件状态，只在修改时写回配置。</summary>
    public static class ClothesPartSettings
    {
        private static int[] _values;
        private static string _loaded;

        public static int[] Values
        {
            get
            {
                string cfg = Cfg.ExportClothesParts.Value ?? "";
                int n = ClothesCatalog.Names.Length;
                if (_values == null || _values.Length != n || !string.Equals(_loaded, cfg, StringComparison.Ordinal))
                {
                    _loaded = cfg;
                    _values = ClothesCatalog.ParseClothesParts(cfg, n);
                }
                return _values;
            }
        }

        /// <summary>改一个部件（-1 = 不改，0 穿 / 1 半脱 / 2 半脱2 / 3 脱）。</summary>
        public static void Set(int slot, int value)
        {
            var arr = Values;
            if (slot < 0 || slot >= arr.Length) return;
            arr[slot] = value;
            if (slot == 8) arr[7] = value;
            string text = ClothesCatalog.FormatClothesParts(arr);
            _loaded = text;
            Cfg.ExportClothesParts.Value = text;
        }
    }
}
