using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using ExtensibleSaveFormat;
using Studio;
using UnityEngine;

namespace KKPEHeightLock
{
    internal static class SceneVisibility
    {
        // RendererEditor uses the index in the sorted list of ALL objects, not dicKey.
        internal static HashSet<OCIChar> Read(Studio.Studio studio, List<Renderer> items, bool inheritTeeth)
        {
            var result = new HashSet<OCIChar>();
            try
            {
                var data = ExtendedSave.GetSceneExtendedDataById("rendererEditor");
                if (data?.data == null || !data.data.TryGetValue("xml", out var value) ||
                    !(value is string xml)) return result;
                var objects = new List<ObjectCtrlInfo>(new SortedDictionary<int, ObjectCtrlInfo>(studio.dicObjectCtrl).Values);
                using (var r = XmlReader.Create(new StringReader(xml),
                    new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                {
                    while (r.Read())
                    {
                        if (r.NodeType != XmlNodeType.Element || r.Name != "renderer" ||
                            !bool.TryParse(r.GetAttribute("rendererEnabled"), out bool enabled) || enabled ||
                            !int.TryParse(r.GetAttribute("objectIndex"), out int i) || i < 0 || i >= objects.Count)
                            continue;
                        string path = r.GetAttribute("rendererPath") ?? "";
                        // 只匹配本件道具内的完整路径，避免同名部件或缺失模组的占位球被误藏。
                        if (objects[i] is OCIItem item && item.objectItem && path.Length > 0)
                        {
                            var target = item.objectItem.transform.Find(path);
                            var renderer = target ? target.GetComponent<Renderer>() : null;
                            if (renderer) items.Add(renderer);
                        }
                        if (inheritTeeth && path.EndsWith("/cf_O_tooth", StringComparison.Ordinal) &&
                            path.Contains("/cf_j_head/") && objects[i] is OCIChar actor && actor.sex == 1)
                            result.Add(actor);
                    }
                }
            }
            catch (Exception e)
            {
                result.Clear();
                items.Clear();
                AutoExport.Log("[场景] 读取场景隐藏记录失败：" + e.Message);
            }
            return result;
        }

        internal static void ApplyItems(List<Renderer> items)
        {
            int restored = 0;
            foreach (var renderer in items)
            {
                if (!renderer || !renderer.enabled) continue;
                renderer.enabled = false;
                restored++;
            }
            if (restored > 0) AutoExport.Log($"[场景] 恢复 {restored} 个道具部件的隐藏设置");
        }

        internal static void ApplyTeeth(List<OCIChar> actors)
        {
            foreach (var actor in actors)
            {
                try
                {
                    if (actor.sex != 1 || !actor.charInfo || actor.charInfo.chaFile?.parameter?.sex != 1) continue;
                    var head = ContactFit.Find(actor, "cf_j_head");
                    if (!head) continue;
                    foreach (var renderer in head.GetComponentsInChildren<Renderer>(true))
                    {
                        if (renderer.name != "cf_O_tooth" || !renderer.enabled ||
                            renderer.GetComponentInParent<ChaControl>() != actor.charInfo) continue;
                        renderer.enabled = false;
                        AutoExport.Log("[牙齿] 已继承原场景女性 cf_O_tooth 隐藏设置");
                    }
                }
                catch (Exception e) { AutoExport.Log("[牙齿] 应用失败：" + e.Message); }
            }
        }
    }
}
