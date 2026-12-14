using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 场景「隐藏什么」的规则表：去球 / 去胶囊 / 去文字遮挡 / 去码。
    ///
    /// 规则写在 `BepInEx/config/kk_scenecardfittingtoolkit_hide_rules.ini`，
    /// 首次运行自动生成（内容 = 原先写死在代码里的那套），之后随便改，改完下次调用就生效
    /// （按文件修改时间判断，不用重启游戏）。
    /// 文件丢了/读坏了不影响导出：按内置默认规则继续跑。
    /// </summary>
    internal static class HideRules
    {
        internal const int KindPrefix = 0;
        internal const int KindContains = 1;
        internal const int KindEquals = 2;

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
        private static List<NameRule> _sphereNames = new List<NameRule>();
        private static List<NameRule> _capsuleNames = new List<NameRule>();
        private static List<NameRule> _textNames = new List<NameRule>();
        private static List<NameRule> _censorNames = new List<NameRule>();
        private static List<NameRule> _censorMatPrefixes = new List<NameRule>();
        private static List<NameRule> _pixelateShaders = new List<NameRule>();
        /// <summary>[KeepVisible]：强制显示白名单（名字/路径）。</summary>
        private static List<NameRule> _keepNames = new List<NameRule>();
        /// <summary>[KeepVisible] 是否连带打开被关的父级文件夹（默认 false，避免连隐藏角色一起放出来）。</summary>
        private static bool _keepVisibleOpenParent;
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

        // ============================================================ 对外查询
        /// <summary>道具编号（Studio 道具表 group:no）是不是要当球体藏掉。</summary>
        internal static bool IsSphereId(int group, int no)
        {
            for (int i = 0; i < _sphereIds.Count; i++)
                if (_sphereIds[i].Group == group && _sphereIds[i].No == no) return true;
            return false;
        }

        /// <summary>渲染器资源名是不是球体。</summary>
        internal static bool IsSphereName(string s) { return Match(_sphereNames, s); }

        /// <summary>显示名/资源名是不是遮挡胶囊。</summary>
        internal static bool IsCapsuleName(string s) { return Match(_capsuleNames, s); }

        /// <summary>GameObject 名是不是 Studio Text Plugin 的文字对象。</summary>
        internal static bool IsTextObject(string s) { return Match(_textNames, s); }

        /// <summary>这个对象要不要强制显示（[KeepVisible] 段）。</summary>
        internal static bool IsKeepVisible(string s) { return Match(_keepNames, s); }

        /// <summary>
        /// [KeepVisible] 命中时要不要连带打开被关掉的父级文件夹。默认 false：
        /// Studio 打开文件夹会把整组子节点一并显示，连卡里刻意藏着的 female 都会露出来。
        /// </summary>
        internal static bool KeepVisibleOpenParent { get { return _keepVisibleOpenParent; } }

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

        // ============================================================ 加载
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
                    + "强制显示 " + _keepNames.Count + " 条，"
                    + "去码 " + _censorNames.Count + " 条关键词 + "
                    + _censorMatPrefixes.Count + " 条材质前缀）");
            }
            catch (Exception e)
            {
                // 读坏了就退回内置默认，绝不让导出因为一个文本文件挂掉
                Apply(BuildDefaults());
                _loaded = false;
                KKPEHeightLockPlugin.Log.LogWarning("[规则] 读规则文件失败，改用内置默认：" + e.Message);
            }
        }

        private sealed class Data
        {
            public readonly List<IdRule> SphereIds = new List<IdRule>();
            public readonly List<NameRule> SphereNames = new List<NameRule>();
            public readonly List<NameRule> CapsuleNames = new List<NameRule>();
            public readonly List<NameRule> TextNames = new List<NameRule>();
            public readonly List<NameRule> CensorNames = new List<NameRule>();
            public readonly List<NameRule> KeepNames = new List<NameRule>();
            public readonly List<NameRule> CensorMatPrefixes = new List<NameRule>();
            public readonly List<NameRule> PixelateShaders = new List<NameRule>();
            public bool MatHidesObject;
            public bool KeepVisibleOpenParent;
        }

        private static void Apply(Data d)
        {
            _sphereIds = d.SphereIds;
            _sphereNames = d.SphereNames;
            _capsuleNames = d.CapsuleNames;
            _textNames = d.TextNames;
            _censorNames = d.CensorNames;
            _keepNames = d.KeepNames;
            _censorMatPrefixes = d.CensorMatPrefixes;
            _pixelateShaders = d.PixelateShaders;
            _matHidesObject = d.MatHidesObject;
            _keepVisibleOpenParent = d.KeepVisibleOpenParent;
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
            var d = BuildDefaults();
            if (lines == null) return d;

            // 有内容的文件：先清空，全按文件来（缺段 = 该段不隐藏）
            d = new Data();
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
                        case "sphere":
                            if (key == "id") AddId(d.SphereIds, val);
                            else AddName(d.SphereNames, key, val);
                            break;
                        case "capsule":
                            AddName(d.CapsuleNames, key, val);
                            break;
                        case "keepvisible":
                            if (key == "open_parent") d.KeepVisibleOpenParent = ParseBool(val);
                            else AddName(d.KeepNames, key, val);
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

        // ============================================================ 默认规则
        private static Data BuildDefaults()
        {
            var d = new Data();

            // 去球：KKS 的光球是 group=14 / no=1002（p_koi_stu_glow00_00）。
            // 同族 glow01~08 是円柱/輪/リング/ペンライト，属于正常装饰，不能一起藏。
            d.SphereIds.Add(new IdRule { Group = 14, No = 1002 });
            d.SphereNames.Add(new NameRule { Value = "item_o_sphere", Kind = KindPrefix });
            d.SphereNames.Add(new NameRule { Value = "p_koi_stu_glow00_00", Kind = KindPrefix });
            d.SphereNames.Add(new NameRule { Value = "o_sphere", Kind = KindContains });

            // 去遮挡：胶囊道具的显示名随游戏语言变，四种都认
            d.CapsuleNames.Add(new NameRule { Value = "カプセル", Kind = KindContains });
            d.CapsuleNames.Add(new NameRule { Value = "캡슐", Kind = KindContains });
            d.CapsuleNames.Add(new NameRule { Value = "胶囊", Kind = KindContains });
            d.CapsuleNames.Add(new NameRule { Value = "capsule", Kind = KindContains });

            // Studio Text Plugin 的文字对象
            d.TextNames.Add(new NameRule { Value = "-text plugin", Kind = KindPrefix });

            // 去码：树节点名 / 材质名 / shader 名命中任一关键词就整块藏
            string[] censorKeys =
            {
                "censorship", "censor", "mosaic", "pixelate",
                "モザイク", "馬賽克", "马赛克", "圣光", "聖光"
            };
            for (int i = 0; i < censorKeys.Length; i++)
                d.CensorNames.Add(new NameRule { Value = censorKeys[i], Kind = KindContains });

            // 像素马赛克：shader 命中就把 PixelSize 设成 1
            d.PixelateShaders.Add(new NameRule { Value = "custom/pixelate", Kind = KindEquals });

            // 圣光/模糊层：材质名以这些开头 → 换透明 shader + alpha=0
            d.CensorMatPrefixes.Add(new NameRule { Value = "censoreffectmat", Kind = KindPrefix });
            d.CensorMatPrefixes.Add(new NameRule { Value = "blur_", Kind = KindPrefix });

            // 默认只压材质、不藏对象：模型自带 censorship 材质很常见，藏了会连父级道具一起消失
            d.MatHidesObject = false;

            // 永不禁用的白名单：[Keep] 命中就放过。
            // 阴茎那套模型的材质/对象名带 censor 字样很常见，默认一律不动。
            d.KeepNames.Add(new NameRule { Value = "penis", Kind = KindContains });

            return d;
        }

        private const string DefaultFileText =
@"; ============================================================
; 场景隐藏规则（去球 / 去胶囊 / 去文字遮挡 / 去码）
;
; 语法：段名 + 匹配方式 = 值
;   [Sphere]   去无用球体
;   [Capsule]  去遮挡胶囊
;   [Text]     Studio Text Plugin 的文字对象
;   [Censor]   去码（按名字藏 + 按材质/ shader 处理）
;
; 匹配方式：
;   prefix   = 值    名字以…开头
;   contains = 值    名字包含…（也可以直接写 值，默认就是包含）
;   equals   = 值    名字完全等于…
;   id       = 组:编号   道具表的 group:no（仅 [Sphere]）
;   shader   = 值    （仅 [Censor]）像素马赛克 shader，完全匹配
;   mat_prefix = 值  （仅 [Censor]）圣光/模糊材质名前缀
;
; 名字一律不区分大小写。删掉某段 = 那一段什么也不藏。
; 改完保存即生效（下次去球/去码时重新读），不用重启游戏。
; ============================================================

[Sphere]
; KKS 的「光球」道具（道具表 14:1002 → p_koi_stu_glow00_00）
; 同族 glow01~08 是円柱/輪/リング/ペンライト，属于正常装饰，别加进来
id = 14:1002
prefix = item_O_Sphere
prefix = p_koi_stu_glow00_00
contains = O_Sphere

[Capsule]
; 遮挡胶囊：显示名随游戏语言变，四种都列上
contains = カプセル
contains = 캡슐
contains = 胶囊
contains = capsule

[Text]
; Studio Text Plugin 生成的文字对象（名字形如 -Text Plugin:xxx）
prefix = -Text Plugin

[Censor]
; 树节点名 / 材质名 / shader 名命中任一关键词 → 整个对象藏掉
contains = censorship
contains = censor
contains = mosaic
contains = pixelate
contains = モザイク
contains = 馬賽克
contains = 马赛克
contains = 圣光
contains = 聖光

; shader 命中 → PixelSize 设 1（像素马赛克）
shader = Custom/Pixelate

; 材质名以这些开头 → 换透明 shader + alpha = 0（圣光 / 模糊层）
mat_prefix = CensorEffectMat
mat_prefix = blur_

; 材质名命中上面的关键词时，要不要连整个对象一起藏。
; 默认 false —— 模型自带的 censorship 材质（epenis 那类阴茎模型就有）会被误判，
; 一旦藏对象会把道具连带父级（例：Exercise Bike）一起弄消失。想要旧行为写 true。
mat_hides_object = false

[KeepVisible]
; 这里的名字命中 → 强制显示，并把被关掉的父级文件夹一起打开。
; 用于「卡里作者把道具存成隐藏、但导出时又要它出现」的情况。留空 = 不强制任何东西。
; 例（注意前面有分号才是注释，要生效就去掉分号）：
; contains = penis7
";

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
