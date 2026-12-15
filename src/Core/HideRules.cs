using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>加载隐藏规则，读取失败时使用内置默认值。</summary>
    internal static class HideRules
    {
        internal const int KindPrefix = 0;
        internal const int KindContains = 1;
        internal const int KindEquals = 2, KindGlob = 3;

        internal sealed class NameRule
        {
            public string Value;   // 已转小写
            public int Kind;
        }

        private sealed class IdRule
        {
            public int Group;
            public int No;
        }

        // ---- 生效中的规则（Load 时整份换新，不在原地改）
        private static List<IdRule> _sphereIds = new List<IdRule>();
        private static List<NameRule> _items = new List<NameRule>();
        private static List<NameRule> _sphereNames = new List<NameRule>();
        private static List<NameRule> _capsuleNames = new List<NameRule>();
        private static List<NameRule> _textNames = new List<NameRule>();
        private static List<NameRule> _censorNames = new List<NameRule>();
        private static List<NameRule> _censorMatPrefixes = new List<NameRule>();
        private static List<NameRule> _pixelateShaders = new List<NameRule>();
        // 旧版 KeepVisible 仅作跳过名单，保留场景原始显隐。
        private static List<NameRule> _keepNames = new List<NameRule>();
        private static bool _matHidesObject;

        private static bool _loaded;
        private static DateTime _stamp;
        private static bool _loggedDefaults;

        /// <summary>规则文件路径。</summary>
        internal static string FilePath
        {
            get
            {
                try
                {
                    return Path.Combine(Paths.ConfigPath,
                        "kk_scenecardfittingtoolkit_hide_rules.ini");
                }
                catch (Exception)
                {
                    return "kk_scenecardfittingtoolkit_hide_rules.ini";
                }
            }
        }

        /// <summary>道具编号（Studio 道具表 group:no）是不是要当球体藏掉。</summary>
        internal static bool IsSphereId(int group, int no)
        {
            for (int i = 0; i < _sphereIds.Count; i++)
                if (_sphereIds[i].Group == group && _sphereIds[i].No == no) return true;
            return false;
        }

        /// <summary>渲染器资源名是不是球体。</summary>
        internal static bool IsItem(string name) => Match(_items, name);

        internal static bool IsSphereName(string s) { return Match(_sphereNames, s); }

        /// <summary>显示名/资源名是不是遮挡胶囊。</summary>
        internal static bool IsCapsuleName(string s) { return Match(_capsuleNames, s); }

        /// <summary>GameObject 名是不是 Studio Text Plugin 的文字对象。</summary>
        internal static bool IsTextObject(string s) { return Match(_textNames, s); }

        internal static bool IsKeepVisible(string s) { return Match(_keepNames, s); }

        /// <summary>名字（树节点/材质/shader）命中马赛克关键词。</summary>
        internal static bool IsCensorName(string s) { return Match(_censorNames, s); }

        /// <summary>材质名是不是圣光/模糊层（要以透明方式压掉）。</summary>
        internal static bool IsCensorMaterial(string s) { return Match(_censorMatPrefixes, s); }

        /// <summary>shader 是不是像素马赛克（PixelSize 设 1 即可）。</summary>
        internal static bool IsPixelateShader(string s) { return Match(_pixelateShaders, s); }

        /// <summary>
        /// 材质名命中马赛克关键词时，要不要把整个对象藏掉。
        /// 默认 false：模型自带的 censorship 材质（epenis 那类）会被误伤，连带父级道具一起消失。
        /// </summary>
        internal static bool MatHidesObject { get { return _matHidesObject; } }

        private static bool Match(List<NameRule> rules, string s)
        {
            if (string.IsNullOrEmpty(s) || rules == null || rules.Count == 0) return false;
            string low = s.ToLowerInvariant();
            for (int i = 0; i < rules.Count; i++)
            {
                var r = rules[i];
                switch (r.Kind)
                {
                    case KindPrefix:
                        if (low.StartsWith(r.Value, StringComparison.Ordinal)) return true;
                        break;
                    case KindGlob:
                        if (Glob(low, r.Value)) return true;
                        break;
                    case KindEquals:
                        if (string.Equals(low, r.Value, StringComparison.Ordinal)) return true;
                        break;
                    default:
                        if (low.IndexOf(r.Value, StringComparison.Ordinal) >= 0) return true;
                        break;
                }
            }
            return false;
        }

        /// <summary>
        /// 读规则文件。文件没变就直接返回（每张卡/每次点击都会调，不能每次都读盘）。
        /// </summary>
        internal static void Load()
        {
            try
            {
                string path = FilePath;
                if (!File.Exists(path))
                {
                    WriteDefault(path);
                    _loaded = false;
                }

                var stamp = File.GetLastWriteTimeUtc(path);
                if (_loaded && stamp == _stamp) return;

                var d = Parse(File.ReadAllLines(path));
                Apply(d);
                _stamp = stamp;
                _loaded = true;
                KKPEHeightLockPlugin.Log.LogMessage("[规则] 隐藏规则已加载：" + path
                    + "（球体 " + _sphereIds.Count + " 个编号 / " + _sphereNames.Count + " 条名称，"
                    + "胶囊 " + _capsuleNames.Count + " 条，文字 " + _textNames.Count + " 条，"
                    + "跳过对象 " + _keepNames.Count + " 条，"
                    + "去码 " + _censorNames.Count + " 条关键词 + "
                    + _censorMatPrefixes.Count + " 条材质前缀）");
            }
            catch (Exception e)
            {
                // 读坏了就退回内置默认，绝不让导出因为一个文本文件挂掉
                Apply(Parse(DefaultFileText.Split('\n')));
                _loaded = false;
                KKPEHeightLockPlugin.Log.LogWarning("[规则] 读规则文件失败，改用内置默认：" + e.Message);
            }
        }

        private sealed class Data
        {
            public readonly List<IdRule> SphereIds = new List<IdRule>();
            public readonly List<NameRule> Items = new List<NameRule>();
            public readonly List<NameRule> SphereNames = new List<NameRule>();
            public readonly List<NameRule> CapsuleNames = new List<NameRule>();
            public readonly List<NameRule> TextNames = new List<NameRule>();
            public readonly List<NameRule> CensorNames = new List<NameRule>();
            public readonly List<NameRule> KeepNames = new List<NameRule>();
            public readonly List<NameRule> CensorMatPrefixes = new List<NameRule>();
            public readonly List<NameRule> PixelateShaders = new List<NameRule>();
            public bool MatHidesObject;
        }

        private static void Apply(Data d)
        {
            _sphereIds = d.SphereIds;
            _items = d.Items;
            _sphereNames = d.SphereNames;
            _capsuleNames = d.CapsuleNames;
            _textNames = d.TextNames;
            _censorNames = d.CensorNames;
            _keepNames = d.KeepNames;
            _censorMatPrefixes = d.CensorMatPrefixes;
            _pixelateShaders = d.PixelateShaders;
            _matHidesObject = d.MatHidesObject;
        }

        /// <summary>
        /// 逐行解析。语法：
        ///   [段]                 Sphere / Capsule / Text / Censor
        ///   prefix = 值          名字以…开头
        ///   contains = 值        名字包含…（默认，可省略键名）
        ///   equals = 值          名字完全等于…
        ///   id = 组:编号         道具编号（Censor 段不用）
        ///   shader = 值          Censor 段：像素马赛克 shader
        ///   mat_prefix = 值      Censor 段：圣光/模糊材质名前缀
        ///   [Keep]               永不隐藏白名单（优先级最高，去球/去遮挡/去码都放过）
        ///   # 或 ; 开头是注释
        /// </summary>
        private static Data Parse(string[] lines)
        {
            var d = new Data();
            if (lines == null) return d;
            string section = "";
            int lineNo = 0, bad = 0;

            for (int i = 0; i < lines.Length; i++)
            {
                lineNo = i + 1;
                string raw = lines[i];
                if (raw == null) continue;
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line[0] == '#' || line[0] == ';') continue;

                if (line[0] == '[')
                {
                    int end = line.IndexOf(']');
                    section = (end > 1 ? line.Substring(1, end - 1) : line.Substring(1))
                        .Trim().ToLowerInvariant();
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0) { bad++; continue; }
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1).Trim();
                if (val.Length == 0) continue;

                try
                {
                    switch (section)
                    {
                        case "item":
                            AddName(d.Items, key, val);
                            break;
                        case "sphere":
                            if (key == "id") AddId(d.SphereIds, val);
                            else AddName(d.SphereNames, key, val);
                            break;
                        case "capsule":
                            AddName(d.CapsuleNames, key, val);
                            break;
                        case "keepvisible":
                            if (key != "open_parent") AddName(d.KeepNames, key, val);
                            break;
                        case "text":
                            AddName(d.TextNames, key, val);
                            break;
                        case "censor":
                            if (key == "shader") AddName(d.PixelateShaders, "equals", val);
                            else if (key == "mat_prefix") AddName(d.CensorMatPrefixes, "prefix", val);
                            else if (key == "mat_hides_object") d.MatHidesObject = ParseBool(val);
                            else AddName(d.CensorNames, key, val);
                            break;
                        case "keep":
                            AddName(d.KeepNames, key, val);
                            break;
                        default:
                            bad++;
                            break;
                    }
                }
                catch (Exception) { bad++; }
            }

            if (bad > 0)
                KKPEHeightLockPlugin.Log.LogWarning("[规则] 有 " + bad
                    + " 行没看懂（段名写错 / 少了 = ），已跳过；文件：" + FilePath);

            // 文件里一条规则都没有 = 作者清空了，按「什么都不藏」跑，不偷偷回填默认
            return d;
        }

        private static void AddName(List<NameRule> list, string key, string val)
        {
            int kind;
            switch (key)
            {
                case "glob":
                case "wildcard":
                    kind = KindGlob;
                    break;
                case "prefix":
                case "mat_prefix":
                    kind = KindPrefix;
                    break;
                case "equals":
                case "=":
                    kind = KindEquals;
                    break;
                default:
                    kind = KindContains;   // contains / key / 省略键名
                    break;
            }
            list.Add(new NameRule { Value = val.ToLowerInvariant(), Kind = kind });
        }

        private static void AddId(List<IdRule> list, string val)
        {
            string s = val.Replace('/', ':').Replace(',', ':');
            var parts = s.Split(':');
            if (parts.Length != 2) throw new FormatException("id 要写成 组:编号");
            list.Add(new IdRule
            {
                Group = int.Parse(parts[0].Trim()),
                No = int.Parse(parts[1].Trim())
            });
        }

        private static bool ParseBool(string val)
        {
            if (string.IsNullOrEmpty(val)) return false;
            string v = val.Trim().ToLowerInvariant();
            return v == "1" || v == "true" || v == "yes" || v == "on";
        }

        private static string DefaultFileText
        {
            get
            {
                using (var stream = typeof(HideRules).Assembly.GetManifestResourceStream("HideRules.ini"))
                using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
            }
        }

        private static bool Glob(string text, string pattern)
        {
            int i = 0, j = 0, star = -1, retry = 0;
            while (i < text.Length)
            {
                if (j < pattern.Length && pattern[j] == '*') { star = j++; retry = i; }
                else if (j < pattern.Length && (pattern[j] == '?' || pattern[j] == text[i])) { i++; j++; }
                else if (star >= 0) { j = star + 1; i = ++retry; }
                else return false;
            }
            while (j < pattern.Length && pattern[j] == '*') j++;
            return j == pattern.Length;
        }

        internal static void Reload()
        {
            _loaded = false;
            Load();
        }

        private static void WriteDefault(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(path, DefaultFileText, new System.Text.UTF8Encoding(false));
                if (!_loggedDefaults)
                {
                    _loggedDefaults = true;
                    KKPEHeightLockPlugin.Log.LogMessage("[规则] 已生成默认隐藏规则文件：" + path
                        + "（以后改这个文件就行，不用改代码）");
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("[规则] 写默认规则文件失败（继续用内置默认）：" + e.Message);
            }
        }
    }
}
