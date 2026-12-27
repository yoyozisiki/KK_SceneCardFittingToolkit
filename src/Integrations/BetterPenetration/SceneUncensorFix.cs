using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using ExtensibleSaveFormat;
using HarmonyLib;
using Studio;

namespace KKPEHeightLock
{
    // 只处理工具箱发起的下一次同路径读卡，原生读卡和导入不参与。
    internal static class SceneUncensorFix
    {
        private const string Id = "com.deathweasel.bepinex.uncensorselector";

        private static string pending;
        private static readonly HashSet<int> BodyTargets = new HashSet<int>();
        private static readonly Dictionary<int, string> Replacements = new Dictionary<int, string>();

        internal static void BeforeReplacement(OCIChar actor)
        {
            try
            {
                if (!BodyTargets.Contains(actor.oiCharInfo.dicKey) && !BpAutoTarget.NeedsSharedBody(actor)) return;
                var us = actor.charInfo.GetComponent(ReplacementBody.Controller);
                if (!us) return;
                // 按实际加载的模型和骨架判断，避免新增 BP 型号在换人时丢失。
                var body = AccessTools.Property(us.GetType(), "BodyData")?.GetValue(us, null);
                if (body == null) return;
                var model = AccessTools.Field(body.GetType(), "BodyGUID")?.GetValue(body) as string;
                if (!string.IsNullOrEmpty(model) && actor.charInfo.GetComponentsInChildren<UnityEngine.Transform>(true)
                    .Any(t => t.name == "cf_J_Vagina_root" && t.GetComponentInParent<ChaControl>() == actor.charInfo))
                    Replacements[us.GetInstanceID()] = model;
            }
            catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("[BP] 读取换人前女体失败：" + e.Message); }
        }

        // 在选择器开始异步重建前修正当前换入角色，避免拆掉目标骨后约束被清除。
        [HarmonyPatch]
        internal static class ReplacementBody
        {
            internal static readonly Type Selector = AccessTools.TypeByName("KK_Plugins.UncensorSelector");
            internal static readonly Type Controller = Selector == null ? null : AccessTools.Inner(Selector, "UncensorSelectorController");
            static bool Prepare() => Controller != null;
            static System.Reflection.MethodBase TargetMethod() => AccessTools.Method(Controller, "UpdateUncensor", Type.EmptyTypes);

            static void Prefix(UnityEngine.Component __instance)
            {
                if (!AutoExport.Running || SceneSaver.Origin != SceneLoadOrigin.Pipeline ||
                    !Replacements.TryGetValue(__instance.GetInstanceID(), out var original)) return;
                try
                {
                    var models = AccessTools.Field(Selector, "BodyDictionary").GetValue(null) as IDictionary;
                    var prop = AccessTools.Property(Controller, "BodyGUID");
                    var saved = prop.GetValue(__instance, null) as string;
                    var resolved = UncensorGuid.BodyForTarget(models, saved, original);
                    if (resolved == null) return;
                    prop.SetValue(__instance, resolved, null);
                    KKPEHeightLockPlugin.Log.LogMessage($"[BP] 换入女体 {saved} → {resolved}");
                }
                catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("[BP] 换人女体匹配失败：" + e.Message); }
            }
        }

        internal static void Begin(string path, SceneLoadOrigin origin)
        {
            BodyTargets.Clear();
            Replacements.Clear();
            pending = origin == SceneLoadOrigin.Studio ? null : path;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SceneInfo), "Load", new[] { typeof(string) })]
        private static void AfterRead(SceneInfo __instance, string __0, bool __result)
        {
            if (pending == null) return;
            try
            {
                if (!string.Equals(pending, System.IO.Path.GetFullPath(__0), StringComparison.OrdinalIgnoreCase)) return;
                pending = null;
                if (__result) Repair(__instance);
            }
            catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("[解码器] 读取失败：" + e); }
        }

        private static IEnumerable<ObjectInfo> Walk(IEnumerable<ObjectInfo> nodes)
        {
            foreach (var node in nodes)
            {
                yield return node;
                IEnumerable<ObjectInfo> children = null;
                if (node is OICharInfo c) children = c.child.Values.SelectMany(x => x);
                else if (node is OIItemInfo item) children = item.child;
                else if (node is OIFolderInfo folder) children = folder.child;
                else if (node is OIRouteInfo route) children = route.child;
                if (children != null)
                    foreach (var child in Walk(children)) yield return child;
            }
        }

        private static HashSet<int> TargetIndices(HashSet<int> bodyIndices)
        {
            var result = new HashSet<int>();
            try
            {
                var data = ExtendedSave.GetSceneExtendedDataById("nodesConstraints");
                if (data == null || !data.data.TryGetValue("constraints", out var text) || !(text is string xml)) return result;
                var doc = new XmlDocument { XmlResolver = null };
                using (var reader = XmlReader.Create(new System.IO.StringReader(xml),
                    new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                    doc.Load(reader);
                foreach (XmlElement link in doc.SelectNodes("/constraints/constraint"))
                {
                    // 时间轴可在播放时打开禁用的定位约束。索引对应全部对象按 dicKey 排序。
                    string child = link.GetAttribute("childPath");
                    if (child.EndsWith("/k_f_dan_entry", StringComparison.Ordinal) &&
                        link.GetAttribute("parentPath").EndsWith("/cf_J_Vagina_root", StringComparison.Ordinal) &&
                        int.TryParse(link.GetAttribute("parentObjectIndex"), out int body))
                        bodyIndices.Add(body);
                    string bone = child.Substring(child.LastIndexOf('/') + 1);
                    if ((bone == "k_f_dan_entry" || bone == "k_f_dan_end") &&
                        int.TryParse(link.GetAttribute("childObjectIndex"), out int index))
                        result.Add(index);
                }
            }
            catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("[解码器] 约束读取失败：" + e.Message); }
            return result;
        }

        private static void Repair(SceneInfo scene)
        {
            var selector = AccessTools.TypeByName("KK_Plugins.UncensorSelector");
            if (selector == null) return;
            var models = new Dictionary<string, IDictionary>();
            foreach (var kind in new[] { "Body", "Penis", "Balls" })
                if (AccessTools.Field(selector, kind + "Dictionary")?.GetValue(null) is IDictionary dict)
                    models.Add(kind + "GUID", dict);
            var bodyIndices = new HashSet<int>();
            var targets = TargetIndices(bodyIndices);
            int index = -1;
            foreach (var node in Walk(scene.dicObject.Values).OrderBy(x => x.dicKey))
            {
                index++;
                if (!(node is OICharInfo actor) || actor.charFile == null) continue;
                bool needsBody = actor.sex == 1 && bodyIndices.Contains(index);
                if (needsBody) BodyTargets.Add(actor.dicKey);
                var data = ExtendedSave.GetExtendedDataById(actor.charFile, Id);
                if (data != null && (data.version != 2 || data.data == null)) continue;
                var fields = data?.data ?? new Dictionary<string, object>();
                bool changed = false;
                foreach (var pair in models)
                {
                    fields.TryGetValue(pair.Key, out var raw);
                    string resolved = UncensorGuid.Correction(pair.Value, pair.Key, raw,
                        actor.sex == 0 && targets.Contains(index));
                    if (resolved == null && needsBody && pair.Key == "BodyGUID" && raw is string saved)
                        resolved = UncensorGuid.BodyForTarget(pair.Value, saved);
                    if (resolved == null) continue;
                    fields[pair.Key] = resolved;
                    changed = true;
                    KKPEHeightLockPlugin.Log.LogMessage($"[解码器] 对象 {actor.dicKey} {pair.Key} {raw ?? "(未指定)"} → {resolved}");
                }
                if (changed && data == null)
                    ExtendedSave.SetExtendedDataById(actor.charFile, Id, new PluginData { version = 2, data = fields });
            }
        }
    }
}
