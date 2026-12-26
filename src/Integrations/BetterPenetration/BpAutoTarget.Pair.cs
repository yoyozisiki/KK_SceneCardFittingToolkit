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

        private static object FindAnchor(IList links, Component owner, string name)
        {
            foreach (object link in links)
            {
                var child = Child(link);
                if (!child || child.name != name || child.GetComponentInParent(_type) != owner) continue;
                var parent = Parent(link);
                if (!parent || parent.name != "dane" || !Matches(link, child, parent)) continue;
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
