using System;
using System.Collections;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace KKPEHeightLock
{
    internal static partial class BpAutoTarget
    {
        private const string EntryBone = "cf_J_Vagina_root";
        private const string WaistBone = "cf_j_waist01";

        // 换人重建骨架时 NC 可能删除旧约束。Timeline 按对象引用控制开关，
        // BP 后续新建的同名约束不会继承关键帧。首次 Seek 前接回原对象。
        internal static Action CaptureLinks(Studio.OCIChar actor)
        {
            try
            {
                if (!Available) return null;
                var nc = NcPlugin();
                if (nc == null || !(AccessTools.Field(nc.GetType(), "_constraints")?.GetValue(nc) is IList links))
                    return null;
                var owner = actor.charInfo.GetComponent<ChaControl>();
                if (!owner) return null;
                Action restore = null;
                for (int i = 0; i < links.Count; i++)
                {
                    var link = links[i];
                    var parent = Parent(link);
                    var child = Child(link);
                    if (!parent || parent.name != EntryBone || parent.GetComponentInParent<ChaControl>() != owner ||
                        !child || child.name != "k_f_dan_entry") continue;
                    int index = i;
                    restore += () =>
                    {
                        try
                        {
                            if (!owner || !child || SceneSaver.Origin != SceneLoadOrigin.Pipeline ||
                                !ReferenceEquals(links, AccessTools.Field(nc.GetType(), "_constraints").GetValue(nc))) return;
                            var roots = owner.GetComponentsInChildren<Transform>(true).Where(t => t.name == EntryBone).ToArray();
                            if (roots.Length != 1) return;
                            var root = roots[0];
                            if (links.Contains(link) && Parent(link) == root) return;
                            var type = link.GetType();
                            var destroyed = AccessTools.Field(type, "destroyed");
                            if (destroyed == null) return;
                            var duplicate = links.Cast<object>().FirstOrDefault(x => x != link &&
                                Parent(x) == root && Child(x) == child);
                            AccessTools.Field(type, "parentTransform").SetValue(link, root);
                            destroyed.SetValue(link, false);
                            if (!links.Contains(link))
                            {
                                if (duplicate != null) links[links.IndexOf(duplicate)] = link;
                                else links.Insert(Math.Min(index, links.Count), link);
                            }
                            KKPEHeightLockPlugin.Log.LogMessage($"[BP] 已接回原场景入口约束 {index}");
                        }
                        catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("[BP] 接回入口约束失败：" + e.Message); }
                    };
                }
                return restore;
            }
            catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("[BP] 记录入口约束失败：" + e.Message); return null; }
        }

        // 等 Timeline 和换人重建结束，让 BP 自己按当前模式、原始距离重新选目标。
        internal static IEnumerator RefreshSharedTargets()
        {
            var revision = SceneSaver.Revision;
            bool shortcut = SceneSaver.Origin == SceneLoadOrigin.Shortcut;
            if (!shortcut && SceneSaver.Origin != SceneLoadOrigin.Pipeline) yield break;
            var file = System.IO.Path.GetFileName(SceneSaver.CurrentPath);
            bool scene50 = string.Equals(file, "H Anim#50.png", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(file, "H Anim#50 (2).png", StringComparison.OrdinalIgnoreCase);
            bool follow = scene50 || string.Equals(file, "H Anim#51_1113679.png", StringComparison.OrdinalIgnoreCase);
            // 换人可能先清空 BP 状态，延迟到模型恢复后再处理特效和目标。
            for (int frame = 0; frame < (shortcut ? 30 : follow ? 35 : 2); frame++) yield return null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (revision != SceneSaver.Revision || (!shortcut && AutoExport.CancelRequested)) yield break;
                try
                {
                    if (TryRefreshSharedTargets(scene50, follow)) yield break;
                }
                catch (Exception e)
                {
                    KKPEHeightLockPlugin.Log.LogWarning("[BP] 共用定位点 自动定位刷新失败：" + e.Message);
                    yield break;
                }
                if (attempt < 3) for (int f = 0; f < 10; f++) yield return null;
            }
        }

        internal static bool NeedsSharedBody(Studio.OCIChar actor)
        {
            if (!Available || actor.sex != 1) return false;
            var actors = Singleton<Studio.Studio>.Instance.dicObjectCtrl.Values.OfType<Studio.OCIChar>().ToArray();
            if (actors.Count(x => x.sex == 1) != 1) return false;
            var nc = NcPlugin();
            if (nc == null || !(AccessTools.Field(nc.GetType(), "_constraints")?.GetValue(nc) is IList links)) return false;
            foreach (var man in actors.Where(x => x.sex == 0))
            {
                var ctrl = man.charInfo.GetComponent(_type);
                if (!ctrl || SafeGetTarget(ctrl) != SecondOption) continue;
                var first = FindAnchor(links, ctrl, "k_f_dan_entry", false);
                var last = FindAnchor(links, ctrl, "k_f_dan_end", false);
                if (first != null && last != null && Parent(first) == Parent(last)) return true;
            }
            return false;
        }

        private static bool TryRefreshSharedTargets(bool scene50, bool follow)
        {
            if (!Available) return true;
            var nc = NcPlugin();
            if (nc == null || !(AccessTools.Field(nc.GetType(), "_constraints")?.GetValue(nc) is IList links)) return true;
            var actors = Singleton<Studio.Studio>.Instance.dicObjectCtrl.Values.OfType<Studio.OCIChar>().ToArray();
            bool complete = true;
            foreach (var actor in actors.Where(a => a.sex == 0))
            {
                var ctrl = actor.charInfo.GetComponent(_type);
                if (!(ctrl is Behaviour active) || !active.isActiveAndEnabled) continue;
                if (follow && SafeGetTarget(ctrl) == SecondOption)
                    JuiceFollower.Attach(ctrl);
                var first = FindAnchor(links, ctrl, "k_f_dan_entry", false);
                var last = FindAnchor(links, ctrl, "k_f_dan_end", false);
                if (first == null || last == null || Parent(first) != Parent(last))
                {
                    if (!scene50 || SafeGetTarget(ctrl) != SecondOption) continue;
                    // #50 两条活动约束争用入口。BP 可能已经补回终点，仍需清除旧辅助点。
                    var entry = AccessTools.Field(_type, "danEntryChild")?.GetValue(ctrl) as Transform;
                    var end = AccessTools.Field(_type, "danEndChild")?.GetValue(ctrl) as Transform;
                    if (!entry || !end) continue;
                    var all = links.Cast<object>().ToArray();
                    var inputs = all.Where(x => Child(x) == entry && Parent(x) && Matches(x, entry, Parent(x))).ToArray();
                    if (inputs.Length != 2 || all.Any(x => Child(x) == end && (!Parent(x) || Parent(x).name != WaistBone)) ||
                        !inputs.Any(x => Parent(x).name == EntryBone) ||
                        !inputs.Any(x => !Parent(x).GetComponentInParent<ChaControl>() &&
                            (Vector3)AccessTools.Field(x.GetType(), "positionOffset").GetValue(x) == Vector3.zero)) continue;
                    var helper = inputs.First(x => Parent(x).name != EntryBone);
                    JuiceFollower.Attach(ctrl).Pending = () => SafeGetTarget(ctrl) != SecondOption ||
                        !links.Contains(inputs[0]) || !links.Contains(inputs[1]) ||
                        RecheckTarget(ctrl, nc, links, helper, helper);
                    continue;
                }
                if (!(_fValid?.GetValue(ctrl) is true)) { complete = false; continue; }
                if (SafeGetTarget(ctrl) != SecondOption) continue;
                if (!RecheckTarget(ctrl, nc, links, first, last)) complete = false;
            }
            return complete;
        }

        private static bool RecheckTarget(Component ctrl, object nc, IList links, object first, object last)
        {
            var cache = AccessTools.Field(_type, "danEntryConstraint");
            if (cache == null) return true;
            var remove = AccessTools.Method(nc.GetType(), "RemoveConstraintAt", new[] { typeof(int) });
            if (remove == null) return true;
            var entry = Child(first);
            var end = AccessTools.Field(_type, "danEndChild").GetValue(ctrl) as Transform;
            var previous = cache.GetValue(ctrl);
            // BP 若没找到范围内的目标就还原缓存，不扩大搜索距离、不强制写入骨骼。
            cache.SetValue(ctrl, null);
            try { _mCheck.Invoke(ctrl, new[] { nc }); }
            finally { if (cache.GetValue(ctrl) == null) cache.SetValue(ctrl, previous); }
            // 距离检查可能跳过已绑定的目标，此时只接受同一女角色的完整有效绑定。
            if (ReferenceEquals(cache.GetValue(ctrl), previous) && !links.Contains(first)) return false;
            // BP 初次建立碰撞对象时可能留下旧约束。只在新目标完整时清理这一对。
            if (links.Contains(first) || links.Contains(last))
            {
                var all = links.Cast<object>().ToArray();
                var roots = all.Where(x => Parent(x) && Parent(x).name == EntryBone && Matches(x, entry, Parent(x)))
                    .Select(x => Parent(x).GetComponentInParent<ChaControl>()).Distinct().ToArray();
                if (roots.Length != 1 || !roots[0] ||
                    !all.Any(x => Parent(x) && Parent(x).name == WaistBone && Matches(x, end, Parent(x)) &&
                        Parent(x).GetComponentInParent<ChaControl>() == roots[0])) return false;
                foreach (var old in new[] { first, last })
                {
                    int index = links.IndexOf(old);
                    if (index >= 0) remove.Invoke(nc, new object[] { index });
                }
            }
            KKPEHeightLockPlugin.Log.LogMessage("[BP] 共用定位点 已由 Auto-target 重新定位");
            return true;
        }

        // H Anim#63 的两个位置约束共用 dane。BP 没有碰撞对象时不会清除这对旧约束。
        // 只处理已成功换人的单人配对，绝不从原生读卡、保存或通用刷新路径调用。
        internal static IEnumerator RepairPair(Studio.Studio studio, Studio.OCIChar replacement)
        {
            Component controller;
            ChaControl female;
            object nc;
            System.Reflection.MethodInfo remove;
            IList links;
            object entry, end;
            try
            {
                if (!Available) yield break;
                var men = studio.dicObjectCtrl.Values.OfType<Studio.OCIChar>().Where(x => x.sex == 0).ToArray();
                if (men.Length != 1) yield break;
                controller = men[0].charInfo.GetComponent(_type);
                female = replacement.charInfo.GetComponent<ChaControl>();
                if (!(controller is Behaviour active) || !active.isActiveAndEnabled || !female) yield break;
                // 重载女体时 BP 暂时清空所有 agent，此时公开属性一律返回 Off。
                var options = AccessTools.Field(_type, "controllerOptions")?.GetValue(controller);
                if (options == null) yield break;
                var mode = AccessTools.Field(options.GetType(), "danAutoTarget")?.GetValue(options);
                if (Convert.ToInt32(mode) != SecondOption) yield break;
                nc = NcPlugin();
                if (nc == null) yield break;
                remove = AccessTools.Method(nc.GetType(), "RemoveConstraintAt", new[] { typeof(int) });
                if (remove == null) yield break;
                links = AccessTools.Field(nc.GetType(), "_constraints")?.GetValue(nc) as IList;
                if (links == null) yield break;
                entry = FindAnchor(links, controller, "k_f_dan_entry");
                end = FindAnchor(links, controller, "k_f_dan_end");
                if (entry == null || end == null || Parent(entry) != Parent(end)) yield break;
                if (!EnsureBody(female)) yield break;
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("[BP] 检查换人目标失败：" + e.Message);
                yield break;
            }

            // UncensorSelector 分帧重建网格，等目标骨挂到新角色上再请求 BP 自己定位。
            for (int i = 0; i < 90; i++)
            {
                yield return null;
                if (!controller || !female || AutoExport.CancelRequested) yield break;
                try
                {
                    if (_fValid != null && !(bool)_fValid.GetValue(controller)) continue;
                    var bones = female.GetComponentsInChildren<Transform>();
                    var roots = bones.Where(t => t.name == EntryBone).ToArray();
                    if (roots.Length != 1) continue;
                    var waist = bones.FirstOrDefault(t => t.name == WaistBone);
                    if (!waist || SafeGetTarget(controller) != SecondOption) yield break;
                    // 使用 BP 原本的搜索距离，不调整男角色的基础长度。
                    _mCheck.Invoke(controller, new[] { nc });
                    var all = links.Cast<object>().ToArray();
                    if (!all.Any(x => Matches(x, Child(entry), roots[0])) ||
                        !all.Any(x => Matches(x, Child(end), waist)))
                        continue;

                    // 只移除先前记录的两项。BP 可能已经自行移除了它们。
                    foreach (var old in new[] { end, entry })
                    {
                        int index = links.IndexOf(old);
                        if (index >= 0) remove.Invoke(nc, new object[] { index });
                    }
                    KKPEHeightLockPlugin.Log.LogMessage("[BP] 换人后已确认入口和腰部绑定，解除重复的 dane 定位");
                    yield break;
                }
                catch (Exception e)
                {
                    KKPEHeightLockPlugin.Log.LogWarning("[BP] 恢复换人目标失败：" + e.Message);
                    yield break;
                }
            }
            KKPEHeightLockPlugin.Log.LogWarning("[BP] 未确认两项目标，保留场景定位");
        }

        private static Transform Child(object link) => AccessTools.Field(link.GetType(), "childTransform").GetValue(link) as Transform;
        private static Transform Parent(object link) => AccessTools.Field(link.GetType(), "parentTransform").GetValue(link) as Transform;
        private static bool Matches(object link, Transform child, Transform parent) =>
            child && parent && Child(link) == child && Parent(link) == parent &&
            (bool)AccessTools.Field(link.GetType(), "enabled").GetValue(link) &&
            (bool)AccessTools.Field(link.GetType(), "position").GetValue(link);

        private static object FindAnchor(IList links, Component owner, string name, bool legacy = true)
        {
            foreach (object link in links)
            {
                var child = Child(link);
                if (!child || child.name != name || child.GetComponentInParent(_type) != owner) continue;
                var parent = Parent(link);
                if (!parent || (legacy ? parent.name != "dane" : parent.GetComponentInParent<ChaControl>() != null) || !Matches(link, child, parent)) continue;
                var type = link.GetType();
                if (!(bool)AccessTools.Field(type, "rotation").GetValue(link) &&
                    !(bool)AccessTools.Field(type, "scale").GetValue(link) &&
                    (Vector3)AccessTools.Field(type, "positionOffset").GetValue(link) == Vector3.zero)
                    return link;
            }
            return null;
        }

        private static bool EnsureBody(ChaControl female)
        {
            if (female.GetComponentsInChildren<Transform>(true).Any(t => t.name == EntryBone)) return true;
            var selector = AccessTools.TypeByName("KK_Plugins.UncensorSelector");
            if (selector == null) return false;
            var us = female.GetComponent(AccessTools.Inner(selector, "UncensorSelectorController"));
            if (!us) return false;
            var guid = AccessTools.Property(us.GetType(), "BodyGUID");
            var saved = guid.GetValue(us, null) as string;
            var models = AccessTools.Field(selector, "BodyDictionary").GetValue(null) as IDictionary;
            const string fallback = "BP.innie";
            if (models == null || !models.Contains(fallback)) return false;
            // 仅替代缺失的旧 BP 模型或随机回退，保留可用的显式选择。
            if (!string.IsNullOrEmpty(saved) &&
                (!saved.StartsWith("bp.sac_", StringComparison.OrdinalIgnoreCase) || models.Contains(saved)))
                return false;
            var reload = AccessTools.Method(us.GetType(), "UpdateUncensor", Type.EmptyTypes);
            if (reload == null) return false;
            guid.SetValue(us, fallback, null);
            try { reload.Invoke(us, null); }
            catch { guid.SetValue(us, saved, null); throw; }
            KKPEHeightLockPlugin.Log.LogMessage("[BP] 替换角色缺少目标骨，场景内使用 " + fallback + "，原模型 " + saved);
            return true;
        }
    }
}
