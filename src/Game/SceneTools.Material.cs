using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using HSPE.AMModules;
using KKAPI.Studio.SaveLoad;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>材质类场景操作：去码 / 过曝抑制 / male 半透明。</summary>
    public static partial class SceneTools
    {
        /// <summary>
        /// 衣物/饰品过曝抑制：只处理 shader 为 <c>KKUSSitem</c> 的材质（这些卡里最常用的默认材质），
        /// ShadowPower 越小越亮（卡里常被调到 0.5），低于 minShadowPower 的抬回去。
        /// 不碰皮肤 / 脸的材质，也不动 Addcolor。
        /// </summary>
        public static void ClampKkussOverexposure(float minShadowPower)
        {
            int scanned = 0, changed = 0;
            string names = "";
            try
            {
                var studio = Singleton<Studio.Studio>.Instance;
                if (studio == null || studio.dicObjectCtrl == null) return;

                foreach (var kv in studio.dicObjectCtrl)
                {
                    var oc = kv.Value as Studio.OCIChar;
                    if (oc == null || oc.charInfo == null) continue;
                    try
                    {
                        var renderers = oc.charInfo.GetComponentsInChildren<Renderer>(true);
                        if (renderers == null) continue;
                        for (int i = 0; i < renderers.Length; i++)
                        {
                            var r = renderers[i];
                            if (r == null) continue;
                            var mats = r.materials;
                            if (mats == null) continue;
                            for (int m = 0; m < mats.Length; m++)
                            {
                                var mat = mats[m];
                                if (mat == null || mat.shader == null) continue;

                                string sn = mat.shader.name ?? "";
                                if (sn.IndexOf("KKUSSitem", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                scanned++;
                                if (names.Length < 300 && names.IndexOf(sn, StringComparison.OrdinalIgnoreCase) < 0)
                                    names += (names.Length > 0 ? " | " : "") + sn;

                                float sp;
                                if (GetFloatAny(mat, ShadowPowerNames, out sp)
                                    && sp < minShadowPower - 0.001f)
                                {
                                    SetFloatAny(mat, ShadowPowerNames, minShadowPower);
                                    changed++;
                                }
                            }
                        }
                    }
                    catch (Exception) { }
                }
                KKPEHeightLockPlugin.Log.LogMessage(
                    "SceneTools: 过曝抑制 扫了 " + scanned + " 个 KKUSSitem 材质，抬回 "
                    + minShadowPower.ToString("0.##") + " 的 " + changed + " 个"
                    + (names.Length > 0 ? "（shader: " + names + "）" : "（没找到 KKUSSitem 材质）"));
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools.ClampKkussOverexposure error: " + e);
            }
        }

        private static readonly string[] ShadowPowerNames = { "ShadowPower", "_ShadowPower", "shadowPower" };

        private static bool GetFloatAny(Material m, string[] names, out float value)
        {
            value = 0f;
            if (m == null || names == null) return false;
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    if (!m.HasProperty(names[i])) continue;
                    value = m.GetFloat(names[i]);
                    return true;
                }
                catch (Exception) { }
            }
            return false;
        }

        private static bool SetFloatAny(Material m, string[] names, float value)
        {
            if (m == null || names == null) return false;
            bool ok = false;
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    if (!m.HasProperty(names[i])) continue;
                    m.SetFloat(names[i], value);
                    ok = true;
                }
                catch (Exception) { }
            }
            return ok;
        }

        /// <summary>
        /// male 半透明：材质换 main_item_studio_alpha 并改 alpha（找不到才退回 KKUSSalpha）。
        /// 换 shader 前必须先迁移贴图/颜色（_MainTex/Color 两套命名都要认），否则贴图丢失变白。
        /// alpha: 0 = 不处理，1 = 不透明。
        /// </summary>
        public static void ApplyMaleTransparency(float alpha)
        {
            alpha = Mathf.Clamp01(alpha);
            if (alpha >= 0.999f) return;

            try
            {
                var studio = Singleton<Studio.Studio>.Instance;
                if (studio == null || studio.dicObjectCtrl == null) return;

                string usedShader;
                Shader alphaShader = FindAlphaShader(out usedShader);
                if (alphaShader == null)
                {
                    KKPEHeightLockPlugin.Log.LogWarning(
                        "SceneTools: 找不到 main_item_studio_alpha / KKUSSalpha，male 半透明跳过");
                    return;
                }

                int chars = 0, mats = 0, swapped = 0, unsupported = 0, failed = 0, genital = 0;
                string shaderLog = "";
                string bodyLog = "";
                string genitalLog = "";
                var bodyNames = new System.Collections.Generic.HashSet<string>();
                foreach (var kv in studio.dicObjectCtrl)
                {
                    var oc = kv.Value as Studio.OCIChar;
                    if (oc == null || oc.sex != 0 || oc.charInfo == null) continue;   // 0 = male
                    chars++;

                    // ---- 身体 / 衣服 / 饰品：全部走材质，保留原色只降 alpha。
                    // 不用 SetVisibleSimple —— 那会把身体换成纯色替身，不是半透明。
                    // 性器部件不透明化：按 renderer 名 + 材质名 + shader 多重匹配。
                    try
                    {
                        var renderers = oc.charInfo.GetComponentsInChildren<Renderer>(true);
                        if (renderers == null) continue;
                        for (int i = 0; i < renderers.Length; i++)
                        {
                            var r = renderers[i];
                            if (r == null) continue;

                            var rs = r.materials;
                            if (rs == null) continue;
                            for (int m = 0; m < rs.Length; m++)
                            {
                                var mat = rs[m];
                                if (mat == null) continue;

                                // 只把「身体/性器」相关名字记进日志，头发/脸太多会刷爆
                                string rn = CleanInstName(r.name);
                                string mn = CleanInstName(mat.name);
                                string shn = mat.shader != null ? CleanInstName(mat.shader.name) : "";
                                if (IsBodyKeyword(rn) || IsBodyKeyword(mn) || IsBodyKeyword(shn))
                                {
                                    string key = rn + "/" + mn;
                                    if (!bodyNames.Contains(key) && bodyLog.Length < 1500)
                                    {
                                        bodyNames.Add(key);
                                        bodyLog += key + ",";
                                    }
                                }

                                // 性器四重判定：父节点链 / renderer 名 / 材质名 / shader 名
                                if (IsUnderGenitalNode(r.transform)
                                    || IsGenitalMaterial(r.name)
                                    || IsGenitalMaterial(mat.name)
                                    || IsGenitalShader(mat.shader))
                                {
                                    genital++;
                                    if (genitalLog.Length < 600)
                                        genitalLog += GetNodePath(r.transform, 4) + "→" + mn + ",";
                                    continue;
                                }
                                if (MakeTransparent(mat, alpha, alphaShader,
                                        ref swapped, ref unsupported, ref shaderLog)) mats++;
                                else failed++;
                            }
                        }
                    }
                    catch (Exception) { }
                }
                KKPEHeightLockPlugin.Log.LogMessage(
                    "SceneTools: male 半透明 处理 " + chars + " 个角色 / " + mats + " 个材质"
                    + "（换 " + usedShader + " " + swapped + " / 失败 " + unsupported
                    + " / 无 alpha 属性 " + failed
                    + " / 跳过性器材质 " + genital
                    + "，alpha=" + alpha.ToString("0.##") + "）");
                if (!string.IsNullOrEmpty(bodyLog))
                    KKPEHeightLockPlugin.Log.LogMessage("SceneTools: male 身体/性器 名单：" + bodyLog);
                if (!string.IsNullOrEmpty(genitalLog))
                    KKPEHeightLockPlugin.Log.LogMessage("SceneTools: male 跳过的性器节点：" + genitalLog);
                if (!string.IsNullOrEmpty(shaderLog))
                    KKPEHeightLockPlugin.Log.LogMessage("SceneTools: male 材质原 shader：" + shaderLog);
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools.ApplyMaleTransparency error: " + e);
            }
        }

        /// <summary>
        /// 是不是男性性器相关的名字（这些不透明化）。
        /// 命名取自 abdata 里的真实节点：n_dankon / o_mnpb / o_dan_f / o_gomu，
        /// 不是 penis / kokan（kokan 是股间判定体）。
        /// </summary>
        private static readonly string[] GenitalKeys =
        {
            "dankon", "mnpb", "mnpa", "dan_f", "goma",
            "penis", "peni", "penetrat", "chimpo", "manko"
        };

        private static bool IsGenitalMaterial(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            for (int i = 0; i < GenitalKeys.Length; i++)
                if (n.IndexOf(GenitalKeys[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>材质用的 shader 是不是男根专用（Shader Forge/mnpb 之类）。</summary>
        private static bool IsGenitalShader(Shader sh)
        {
            if (sh == null) return false;
            string n = sh.name ?? "";
            if (n.IndexOf("mnpb", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("dankon", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>
        /// 从 renderer 往上爬父节点，判断是不是挂在「股间」分组下。
        /// 性器的 renderer 名通常就是 cf_O_body，真正的标识在父节点链上
        /// （n_dankon / o_mnpb / o_gomu…）。
        /// </summary>
        private static bool IsUnderGenitalNode(Transform t)
        {
            int depth = 0;
            while (t != null && depth < 10)
            {
                string n = null;
                try { n = t.name; } catch (Exception) { }
                if (!string.IsNullOrEmpty(n))
                {
                    string low = n.ToLowerInvariant();
                    // 父节点链上任一段命中就算（dankon / mnpb / kokan / 股间）
                    for (int i = 0; i < GenitalKeys.Length; i++)
                        if (low.IndexOf(GenitalKeys[i], StringComparison.Ordinal) >= 0) return true;
                    if (low.IndexOf("kokan", StringComparison.Ordinal) >= 0) return true;
                }
                try { t = t.parent; } catch (Exception) { break; }
                depth++;
            }
            return false;
        }

        /// <summary>取节点的父链（最多 depth 层），日志里定位用。</summary>
        private static string GetNodePath(Transform t, int depth)
        {
            string path = "";
            int d = 0;
            while (t != null && d < depth)
            {
                string n = null;
                try { n = t.name; } catch (Exception) { }
                if (n != null) path = (path.Length > 0) ? (n + "/" + path) : n;
                try { t = t.parent; } catch (Exception) { break; }
                d++;
            }
            return path;
        }

        /// <summary>去掉材质名的 (Instance)/(Clone) 后缀，日志更短。</summary>
        private static string CleanInstName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("(Instance)", "").Replace("(Clone)", "").Trim();
        }

        /// <summary>是不是身体/性器相关的名字 —— 只把这些记进日志，避免被头发/脸刷爆。</summary>
        private static bool IsBodyKeyword(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string n = s.ToLowerInvariant();
            string[] keys =
            {
                "body", "dankon", "mnpb", "mnpa", "dan_f", "goma",
                "kokan", "penis", "skin", "cm_body", "hit_"
            };
            for (int i = 0; i < keys.Length; i++)
                if (n.IndexOf(keys[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>
        /// 半透明要用的 shader，按优先级：main_item_studio_alpha（Shader Forge 的道具透明 shader，
        /// 自带法线/发光通道，光照和原材质最接近）→ KKUSSalpha（兜底）。
        /// </summary>
        private static readonly string[] AlphaShaderCandidates =
        {
            "main_item_studio_alpha", "KKUSSalpha"
        };

        private static Shader FindAlphaShader(out string usedName)
        {
            for (int i = 0; i < AlphaShaderCandidates.Length; i++)
            {
                var sh = FindShaderByName(AlphaShaderCandidates[i]);
                if (sh != null) { usedName = AlphaShaderCandidates[i]; return sh; }
            }
            usedName = null;
            return null;
        }

        /// <summary>
        /// 按名字找 shader：先翻已加载的（含 Shader Forge/ 前缀的各种写法），
        /// 再 Shader.Find 全名，最后查 MaterialEditor 的 LoadedShaders
        /// —— 这类 shader 平时没有材质引用，靠前两条经常找不到。
        /// </summary>
        private static Shader FindShaderByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            try
            {
                var all = Resources.FindObjectsOfTypeAll<Shader>();
                if (all != null)
                {
                    for (int i = 0; i < all.Length; i++)
                    {
                        var sh = all[i];
                        if (sh == null) continue;
                        string n = sh.name ?? "";
                        if (n == name || n.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase))
                            return sh;
                    }
                }
            }
            catch (Exception) { }

            var direct = Shader.Find(name);
            if (direct != null) return direct;
            direct = Shader.Find("Shader Forge/" + name);
            if (direct != null) return direct;

            try
            {
                var t = Type.GetType("MaterialEditorAPI.MaterialEditorPluginBase, KKS_MaterialEditor");
                var f = t != null
                    ? t.GetField("LoadedShaders", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                    : null;
                var dict = f != null ? f.GetValue(null) as System.Collections.IDictionary : null;
                if (dict != null)
                {
                    object data = null;
                    if (dict.Contains(name)) data = dict[name];
                    else if (dict.Contains("Shader Forge/" + name)) data = dict["Shader Forge/" + name];
                    if (data != null)
                    {
                        var p = data.GetType().GetProperty("Shader");
                        var sh = p != null ? p.GetValue(data, null) as Shader : null;
                        if (sh != null) return sh;
                    }
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>
        /// 把一个材质换成 alphaShader 并设透明度。返回是否真的动了它。
        ///
        /// 关键顺序：**先读旧贴图/颜色 → 再换 shader → 再写回**。
        /// 原生/KKUSS 的属性名不带下划线（MainTex/Color），Shader Forge 的带下划线
        /// （_MainTex/_alpha），所以两边都写，靠 HasProperty 过滤。
        /// </summary>
        private static bool MakeTransparent(Material mat, float alpha, Shader alphaShader,
                                            ref int swapped, ref int unsupported, ref string logShaders)
        {
            if (mat == null) return false;
            string sn = mat.shader != null ? mat.shader.name : "";
            if (logShaders.Length < 700)
                logShaders += (logShaders.Length > 0 ? " | " : "") + (sn.Length > 0 ? sn : "?");

            if (alphaShader == null) { unsupported++; return false; }

            // --- 先捞旧值（换 shader 后旧属性就没了）
            Texture mainTex = GetTex(mat, "_MainTex");
            if (mainTex == null) mainTex = GetTex(mat, "MainTex");
            Texture normalMap = GetTex(mat, "_NormalMap");
            if (normalMap == null) normalMap = GetTex(mat, "NormalMap");
            if (normalMap == null) normalMap = GetTex(mat, "_NormalMapR");     // main_item_studio_alpha 的法线槽
            Texture alphaMask = GetTex(mat, "_AlphaMask");
            if (alphaMask == null) alphaMask = GetTex(mat, "AlphaMask");
            Texture colorMask = GetTex(mat, "_ColorMask");
            if (colorMask == null) colorMask = GetTex(mat, "ColorMask");
            Texture detailMask = GetTex(mat, "_DetailMask");
            if (detailMask == null) detailMask = GetTex(mat, "DetailMask");

            Color color = GetColorProp(mat, "_Color", GetColorProp(mat, "Color", Color.white));
            Color color2 = GetColorProp(mat, "_ShadowColor", GetColorProp(mat, "Color2", Color.white));
            Color lineColor = GetColorProp(mat, "_LineColor", GetColorProp(mat, "LineColor", Color.white));

            if (mat.shader != alphaShader)
            {
                try { mat.shader = alphaShader; swapped++; }
                catch (Exception) { unsupported++; return false; }
            }

            // --- 写回：两套命名都试，没有的属性 HasProperty 会挡掉
            SetTexBoth(mat, "MainTex", mainTex);
            SetTexBoth(mat, "NormalMap", normalMap);
            SetTexBoth(mat, "NormalMapR", normalMap);
            SetTexBoth(mat, "AlphaMask", alphaMask);
            SetTexBoth(mat, "ColorMask", colorMask);
            SetTexBoth(mat, "DetailMask", detailMask);

            bool touched = false;
            try
            {
                color.a = alpha;
                if (mat.HasProperty("Color")) { mat.SetColor("Color", color); touched = true; }
                if (mat.HasProperty("_Color")) { mat.SetColor("_Color", color); touched = true; }
            }
            catch (Exception) { }
            try
            {
                color2.a = alpha;
                if (mat.HasProperty("Color2")) mat.SetColor("Color2", color2);
                if (mat.HasProperty("_Color2")) mat.SetColor("_Color2", color2);
                if (mat.HasProperty("_ShadowColor")) mat.SetColor("_ShadowColor", color2);
                if (mat.HasProperty("ShadowColor")) mat.SetColor("ShadowColor", color2);
            }
            catch (Exception) { }
            try
            {
                lineColor.a = alpha;
                if (mat.HasProperty("LineColor")) mat.SetColor("LineColor", lineColor);
                if (mat.HasProperty("_LineColor")) mat.SetColor("_LineColor", lineColor);
            }
            catch (Exception) { }

            // 主透明度：main_item_studio_alpha 是 _alpha，KKUSS 可能是 alpha/_Alpha，不靠猜 ——
            // 遍历 shader 属性，凡是名字含 alpha/opacity/transparen 的 Float/Range 都设一遍。
            int propCount = 0;
            try { propCount = mat.shader.GetPropertyCount(); } catch (Exception) { propCount = 0; }
            for (int pi = 0; pi < propCount; pi++)
            {
                string pn = null;
                try { pn = mat.shader.GetPropertyName(pi); } catch (Exception) { }
                if (string.IsNullOrEmpty(pn)) continue;
                string low = pn.ToLowerInvariant();
                if (low.IndexOf("alpha", StringComparison.Ordinal) < 0
                    && low.IndexOf("opacity", StringComparison.Ordinal) < 0
                    && low.IndexOf("transparen", StringComparison.Ordinal) < 0) continue;
                try
                {
                    var pt = mat.shader.GetPropertyType(pi);
                    if (pt == UnityEngine.Rendering.ShaderPropertyType.Float
                        || pt == UnityEngine.Rendering.ShaderPropertyType.Range)
                    {
                        mat.SetFloat(pn, alpha);
                        touched = true;
                    }
                }
                catch (Exception) { }
            }

            if (!touched)
            {
                // 兜底：常见写法逐个试
                string[] names = { "alpha", "_alpha", "Alpha", "_Alpha", "_Opacity", "Opacity", "_Transparency" };
                for (int i = 0; i < names.Length; i++)
                {
                    try
                    {
                        if (!mat.HasProperty(names[i])) continue;
                        mat.SetFloat(names[i], alpha);
                        touched = true;
                    }
                    catch (Exception) { }
                }
            }

            // 没改到就把属性名带回日志，方便定位 shader 的真实属性名
            if (!touched && logShaders.Length < 1200)
            {
                string props = "";
                int n2 = 0;
                try { n2 = mat.shader.GetPropertyCount(); } catch (Exception) { n2 = 0; }
                for (int pi = 0; pi < n2 && props.Length < 200; pi++)
                {
                    try { props += mat.shader.GetPropertyName(pi) + ","; } catch (Exception) { }
                }
                logShaders += " [props:" + props + "]";
            }

            try { mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent; } catch (Exception) { }
            return touched;
        }

        private static Texture GetTex(Material m, string prop)
        {
            try { return (m != null && m.HasProperty(prop)) ? m.GetTexture(prop) : null; }
            catch (Exception) { return null; }
        }

        /// <summary>贴图同时按「带下划线 / 不带下划线」两种写法写，目标 shader 有哪个用哪个。</summary>
        private static void SetTexBoth(Material mat, string prop, Texture tex)
        {
            if (mat == null || tex == null) return;
            try { if (mat.HasProperty(prop)) mat.SetTexture(prop, tex); } catch (Exception) { }
            try { if (mat.HasProperty("_" + prop)) mat.SetTexture("_" + prop, tex); } catch (Exception) { }
        }

        private static Color GetColorProp(Material m, string prop, Color def)
        {
            try { return (m != null && m.HasProperty(prop)) ? m.GetColor(prop) : def; }
            catch (Exception) { return def; }
        }

        /// <summary>
        /// 去码/去遮挡：材质级（马赛克 shader、圣光材质）改不动的那种整块遮挡物，
        /// 按名字隐藏掉。名字取三处：场景树节点名（含父级目录，例如场景作者把遮挡物
        /// 收进了叫 "censorship" 的文件夹）、材质名、shader 名。
        /// 只隐藏不删除，树里还能点回来。
        /// </summary>
        public static void DecensorScene()
        {
            int matFixed = 0, hidden = 0, already = 0;
            string hiddenLog = "";
            try
            {
                HideRules.Load();
                HideLog.Begin("[去码] 隐藏记录");
                var studio = Singleton<Studio.Studio>.Instance;
                if (studio == null || studio.dicObjectCtrl == null) return;

                Shader alphaShader = null;
                // 先拷一份：删除对象会改 dicObjectCtrl，直接在 foreach 里删会抛
                // InvalidOperationException，把后面所有对象都跳过。
                var snapshot = new List<Studio.ObjectCtrlInfo>(studio.dicObjectCtrl.Values);
                foreach (var oci in snapshot)
                {
                    if (oci == null) continue;
                    string treePath = TreePathNames(oci);
                    if (HideRules.IsKeepVisible(treePath)) continue;

                    // ---- 1) 材质级：像素马赛克 / 圣光模糊
                    // 材质命中只做「把马赛克效果压掉」，默认**不**作为隐藏整个对象的理由：
                    // 模型自带材质名叫 censorship（epenis 那套阴茎模型就是这样）会把整个人藏掉，
                    // 连带父级道具（例：Exercise Bike）一起消失。要恢复旧行为，
                    // 在规则文件 [Censor] 段写 mat_hides_object = true。
                    bool censorMat = false;
                    string matchedMat = null;
                    var item = oci as Studio.OCIItem;
                    if (item != null && HideRules.IsKeepVisible(item.objectItem?.name)) continue;
                    if (item != null && item.objectItem != null)
                    {
                        try
                        {
                            var renderers = item.objectItem.GetComponentsInChildren<Renderer>(true);
                            if (renderers != null)
                            {
                                foreach (var r in renderers)
                                {
                                    if (r == null || HideRules.IsKeepVisible(r.name)) continue;
                                    var mats = r.materials;
                                    if (mats == null) continue;
                                    foreach (var mat in mats)
                                    {
                                        if (mat == null || HideRules.IsKeepVisible(mat.name)) continue;
                                        // 材质名去掉 (Instance) 后缀再 Trim
                                        string name = mat.name.Replace("(Instance)", "").Trim();
                                        string shader = mat.shader != null ? (mat.shader.name ?? "") : "";

                                        if (HideRules.IsCensorName(name) || HideRules.IsCensorName(shader))
                                        {
                                            censorMat = true;
                                            if (matchedMat == null) matchedMat = name;
                                        }

                                        // 像素马赛克：shader 命中规则 → PixelSize 设为 1
                                        if (mat.shader != null && HideRules.IsPixelateShader(shader))
                                        {
                                            mat.SetFloat("PixelSize", 1f);
                                            matFixed++;
                                        }
                                        // 圣光/模糊：材质名命中「圣光材质前缀」规则 → 换透明 shader 并 alpha=0
                                        else if (HideRules.IsCensorMaterial(name))
                                        {
                                            if (alphaShader == null)
                                                alphaShader = Shader.Find("Shader Forge/main_item_studio_alpha");
                                            if (alphaShader != null) mat.shader = alphaShader;
                                            mat.SetFloat("alpha", 0f);
                                            matFixed++;
                                        }
                                    }
                                }
                            }
                        }
                        catch (Exception) { }
                    }

                    // ---- 2) 名字级：树节点（含父级目录）命中关键词 → 整块删掉
                    bool byName = HideRules.IsCensorName(treePath)
                        || HideRules.IsCensorName(oci.treeNodeObject?.textName?.Trim());
                    bool byMat = HideRules.MatHidesObject && censorMat;
                    if (!byName && !byMat) continue;

                    bool visible = true;
                    try { visible = oci.treeNodeObject == null || oci.treeNodeObject.visible; }
                    catch (Exception) { }
                    if (!visible) { already++; Suppress(oci); continue; }

                    // 只藏不删：删除不可逆，规则误判一次就找不回来
                    if (!HideObject(oci)) continue;
                    hidden++;
                    Suppress(oci);
                    // 为什么藏的，写清楚 —— 下次再有人问"这个怎么也藏了"直接看日志
                    string why = byName ? "名字命中" : ("材质「" + matchedMat + "」");
                    if (hidden <= 10)
                        KKPEHeightLockPlugin.Log.LogMessage(
                            "[去码] 藏「" + (treePath.Length > 0 ? treePath : "?") + "」← " + why);
                    HideLog.Add("藏 " + (treePath.Length > 0 ? treePath : "?") + " ← " + why);
                    if (hiddenLog.Length < 400)
                        hiddenLog += (hiddenLog.Length > 0 ? " | " : "") + (treePath.Length > 0 ? treePath : "?");
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools.DecensorScene error: " + e);
            }

            KKPEHeightLockPlugin.Log.LogMessage(
                $"SceneTools: 去码 改了 {matFixed} 个材质，隐藏遮挡物 {hidden} 个（原本已隐藏 {already}）"
                + (hiddenLog.Length > 0 ? "：" + hiddenLog : ""));
            HideLog.Add("材质处理 " + matFixed + " 个，隐藏 " + hidden + " 个，原本已隐藏 " + already);
            HideLog.Flush();
        }

        /// <summary>取对象在场景树里的名字链（自己 + 最多 4 层父级），用来认场景作者建的遮挡文件夹。</summary>
        private static string TreePathNames(Studio.ObjectCtrlInfo oci)
        {
            string s = "";
            try
            {
                var n = oci.treeNodeObject;
                int depth = 0;
                while (n != null && depth < 4)
                {
                    string t = null;
                    try { t = n.textName; } catch (Exception) { }
                    if (!string.IsNullOrEmpty(t)) s = (s.Length == 0) ? t : (t + "/" + s);
                    try { n = n.parent; } catch (Exception) { break; }
                    depth++;
                }
            }
            catch (Exception) { }
            return s;
        }

        /// <summary>走树节点的 SetVisible(false)，这样眼睛图标和 OCI.visible 才会同步。</summary>
        private static bool HideObject(Studio.ObjectCtrlInfo oci)
        {
            try
            {
                if (oci == null) return false;
                var node = oci.treeNodeObject;
                if (node != null)
                {
                    node.SetVisible(false);
                    return true;
                }
                var item = oci as Studio.OCIItem;
                if (item != null) { item.visible = false; return true; }
            }
            catch (Exception) { }
            return false;
        }
    }
}
