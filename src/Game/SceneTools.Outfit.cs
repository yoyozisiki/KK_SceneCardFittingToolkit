using System;
using System.Text.RegularExpressions;
using UnityEngine;

namespace KKPEHeightLock
{
    public static partial class SceneTools
    {
        private static readonly Regex LegName = new Regex(
            @"(?:^|[^a-z])(?:legs?|calf|thigh|skin|body)(?:$|[^a-z])|脚部|太もも|腿",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex TailName = new Regex(
            @"(?:^|[^a-z])tail(?:$|[^a-z])|しっぽ|尻尾|尾巴|꼬리",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static void ApplyOutfitMaterials(ExportOptions o)
        {
            if (!o.GlossOutfit && !o.ShoeLegSkin && o.WaistAlpha >= 1f) return;
            if (o.GlossOutfit) MaterialEditorBridge.Probe();
            foreach (var entry in Singleton<Studio.Studio>.Instance.dicObjectCtrl)
            {
                var oc = entry.Value as Studio.OCIChar;
                if (oc == null || oc.sex != 1 || oc.charInfo == null) continue;
                var ci = oc.charInfo;
                if (o.GlossOutfit)
                {
                    try
                    {
                        int count = ApplyGloss(ci.objHair, "Hair") + ApplyGloss(ci.objClothes, "Cloth")
                            + ApplyGloss(ci.objAccessory, "Item");
                        AutoExport.Log($"[衣发光泽] obj={entry.Key} 替换 {count} 个材质");
                    }
                    catch (Exception e) { AutoExport.Log("[衣发光泽] " + e.Message); }
                }
                if (o.ShoeLegSkin)
                {
                    try
                    {
                        MatchLegSkin(ci);
                        var monitor = ci.GetComponent<LegVisibilityMonitor>() ?? ci.gameObject.AddComponent<LegVisibilityMonitor>();
                        monitor.Bind(oc);
                    }
                    catch (Exception e) { AutoExport.Log("[鞋腿] " + e.Message); }
                }
                if (o.WaistAlpha >= 1f || ci.objAccessory == null) continue;
                for (int i = 0; i < ci.objAccessory.Length; i++)
                {
                    try { FadeWaist(ci, i, o.WaistAlpha); }
                    catch (Exception e) { AutoExport.Log($"[饰品] 槽 {i + 1}：{e.Message}"); }
                }
            }
        }

        internal static void ApplySelectedGloss()
        {
            var studio = Singleton<Studio.Studio>.Instance;
            if (studio == null || studio.treeNodeCtrl == null || studio.treeNodeCtrl.selectNodes == null) return;
            int count = 0;
            MaterialEditorBridge.Probe();
            foreach (var node in studio.treeNodeCtrl.selectNodes)
            {
                if (!studio.dicInfo.TryGetValue(node, out var obj)) continue;
                if (obj is Studio.OCIItem item && item.objectItem != null)
                    count += ApplyGloss(new[] { item.objectItem }, "Imported");
                else if (obj is Studio.OCIChar oc && oc.sex == 1 && oc.charInfo != null)
                    count += ApplyGloss(oc.charInfo.objHair, "Hair") + ApplyGloss(oc.charInfo.objClothes, "Cloth")
                        + ApplyGloss(oc.charInfo.objAccessory, "Item");
            }
            KKPEHeightLockPlugin.Log.LogMessage($"[衣发光泽] 选中对象已处理 {count} 个材质");
        }

        private static int ApplyGloss(GameObject[] roots, string kind)
        {
            int count = 0;
            if (roots == null) return count;
            foreach (var root in roots)
            {
                if (root == null) continue;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (!(r is MeshRenderer || r is SkinnedMeshRenderer)
                        || LegName.IsMatch(r.name) || IsLegOverlay(r.name)) continue;
                    foreach (var m in r.materials)
                    {
                        if (m == null || m.shader == null || !m.HasProperty("_MainTex")
                            || SkinMaterialCache.SkinBase(m.name) != null || LegName.IsMatch(m.name)
                            || IsLegOverlay(m.name)
                            || m.shader.name.IndexOf("skin", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        int queue = m.renderQueue;
                        var tex = m.GetTexture("_MainTex");
                        if (tex == null) continue;
                        var tint = m.HasProperty("_Color") ? m.color : Color.white;
                        bool cutout = queue == 2450 || m.IsKeywordEnabled("_ALPHATEST_ON");
                        string label = (r.name + " " + m.name + " " + tex.name).ToLowerInvariant();
                        bool hair = kind == "Hair" || label.Contains("hair") || label.Contains("髪");
                        bool face = label.Contains("face") || label.Contains("eye") || label.Contains("顔");
                        if (!GlossMaterial.Apply(m, tex, tint, hair, queue, cutout, face)) continue;
                        count++;
                    }
                }
            }
            return count;
        }

        private static bool IsLegOverlay(string name)
        {
            switch (name?.Replace("(Instance)", "").Replace(" Instance", "").Trim().ToLowerInvariant())
            {
                case "o_thigh_l":
                case "o_thigh_r":
                case "donoteidt_cf_m_body":
                case "donotedit_cf_m_body":
                    return true;
                default: return false;
            }
        }

        internal static void MatchLegSkin(ChaControl ci)
        {
            Material skin = null;
            if (ci.rendBody != null)
                foreach (var m in ci.rendBody.sharedMaterials)
                    if (m != null && SkinMaterialCache.SkinBase(m.name) == "cf_m_body"
                        && m.shader?.name == "KKLT/Skin") { skin = m; break; }
            Shader shader = skin != null ? skin.shader : Shader.Find("KKLT/Skin") ?? MaterialEditorBridge.FindShader("KKLT/Skin");
            if (shader == null || shader.name != "KKLT/Skin")
            {
                AutoExport.Log("[鞋腿] 未找到 KKLT/Skin，保留原材质");
                return;
            }
            var names = ClothesCatalog.Names;
            for (int i = 0; i < ci.objClothes.Length && i < names.Length; i++)
            {
                var root = ci.objClothes[i];
                if (root == null) continue;
                string slot = names[i].ToLowerInvariant();
                bool shoe = slot.StartsWith("shoes", StringComparison.Ordinal);
                if (!shoe && slot != "socks" && slot != "panst" && slot != "pantst"
                    && slot != "pantyhose" && slot != "legwear") continue;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    for (int j = 0; j < mats.Length; j++)
                    {
                        if (mats[j] == null) continue;
                        bool overlay = IsLegOverlay(mats[j].name);
                        bool leg = shoe && LegName.IsMatch(mats[j].name);
                        if (mats.Length == 1)
                        {
                            var mesh = (r as SkinnedMeshRenderer)?.sharedMesh ?? r.GetComponent<MeshFilter>()?.sharedMesh;
                            overlay |= IsLegOverlay(mesh?.name);
                            leg |= shoe && (LegName.IsMatch(r.name) || LegName.IsMatch(mesh?.name ?? ""));
                            for (var t = r.transform; t != null && t != root.transform; t = t.parent)
                            {
                                overlay |= IsLegOverlay(t.name);
                            }
                        }
                        if (!leg && !overlay) continue;
                        if (overlay && skin == null)
                        {
                            AutoExport.Log($"[鞋腿] {slot}/{r.name} 缺少身体 KKLT/Skin，保留原材质");
                            continue;
                        }
                        // CopyChaBodyMat 监听腿片主贴图并调用 SetBodyBaseMaterial，须先同步它的来源。
                        if (overlay && mats[j].name.StartsWith("DoNot", StringComparison.OrdinalIgnoreCase))
                        {
                            var source = ci.customMatBody;
                            if (source != null && source != skin)
                            {
                                source.shader = skin.shader;
                                source.CopyPropertiesFromMaterial(skin);
                            }
                        }
                        Material target = r.materials[j];
                        var tex = overlay ? null : GetTex(target, "_MainTex");
                        target.shader = shader;
                        if (skin != null) target.CopyPropertiesFromMaterial(skin);
                        if (tex != null) SetTexBoth(target, "MainTex", tex);
                        AutoExport.Log($"[鞋腿] {names[i]}/{r.name}/{target.name} → KKLT/Skin");
                    }
                }
            }
        }

        private static void FadeWaist(ChaControl ci, int slot, float alpha)
        {
            var root = ci.objAccessory[slot];
            if (root == null) return;
            var info = ci.infoAccessory[slot];
            string parent = ci.nowCoordinate.accessory.parts[slot].parentKey ?? "";
            string name = info == null ? "" : info.GetInfo(ChaListDefine.KeyType.Name);
            bool waist = parent.StartsWith("a_n_waist", StringComparison.OrdinalIgnoreCase)
                || info != null && info.Category == (int)ChaListDefine.CategoryNo.ao_waist;
            if (!waist && !TailName.IsMatch(root.name + " " + name)) return;
            var shader = FindAlphaShader(out string used);
            int changed = 0, swapped = 0, unsupported = 0;
            string log = "";
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.materials)
                    if (MakeTransparent(m, alpha, shader, ref swapped, ref unsupported, ref log)) changed++;
            AutoExport.Log($"[腰饰] 槽 {slot + 1} {parent} {name} α={alpha:0.00} 修改 {changed} 不支持 {unsupported}");
        }
    }
}
