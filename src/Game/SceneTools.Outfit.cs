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
            if (!o.ShoeLegSkin && o.WaistAlpha >= 1f) return;
            foreach (var entry in Singleton<Studio.Studio>.Instance.dicObjectCtrl)
            {
                var oc = entry.Value as Studio.OCIChar;
                if (oc == null || oc.sex != 1 || oc.charInfo == null) continue;
                var ci = oc.charInfo;
                if (o.ShoeLegSkin)
                {
                    try { MatchShoeLegs(ci); }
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

        private static void MatchShoeLegs(ChaControl ci)
        {
            Material skin = null;
            foreach (var r in ci.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var m in r.sharedMaterials)
                    if (m != null && SkinMaterialCache.SkinBase(m.name) == "cf_m_body"
                        && m.shader != null && m.shader.name == "KKLT/Skin") skin = m;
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
                if (root == null || !names[i].StartsWith("shoes", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    for (int j = 0; j < mats.Length; j++)
                    {
                        if (mats[j] == null) continue;
                        // 多材质鞋只匹配独立的腿部材质。
                        bool leg = LegName.IsMatch(mats[j].name);
                        if (mats.Length == 1)
                            for (var t = r.transform; !leg && t != null && t != root.transform; t = t.parent)
                                leg = LegName.IsMatch(t.name);
                        if (!leg) continue;
                        Material target = r.materials[j];
                        var tex = GetTex(target, "_MainTex");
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
