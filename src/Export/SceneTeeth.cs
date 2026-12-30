using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using ExtensibleSaveFormat;
using Studio;
using UnityEngine;

namespace KKPEHeightLock
{
    internal static class SceneTeeth
    {
        // RendererEditor uses the index in the sorted list of ALL objects, not dicKey.
        internal static HashSet<OCIChar> Read(Studio.Studio studio)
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
                        if (path.EndsWith("/cf_O_tooth", StringComparison.Ordinal) &&
                            path.Contains("/cf_j_head/") && objects[i] is OCIChar actor && actor.sex == 1)
                            result.Add(actor);
                    }
                }
            }
            catch (Exception e)
            {
                result.Clear();
                AutoExport.Log("[牙齿] 读取场景隐藏记录失败：" + e.Message);
            }
            return result;
        }

        internal static void Apply(List<OCIChar> actors)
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
