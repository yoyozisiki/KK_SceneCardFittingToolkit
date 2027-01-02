using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace KKPEHeightLock
{
    /// <summary>换人前关闭 KKPE 自动绑定新动骨。</summary>
    internal static class ColliderBindingFix
    {
        private static bool IsPivot(DynamicBone bone, ChaControl owner)
        {
            return bone && bone.m_Root && bone.name == "cf_J_Vagina_root" &&
                bone.m_Root.name.StartsWith("cf_J_Vagina_Pivot_", StringComparison.Ordinal) &&
                bone.GetComponentInParent<ChaControl>() == owner;
        }

        // 原卡没有这组动骨时，KKPE 对新骨自动挂载的独立场景碰撞体会拉扯换入的网格。
        internal static bool HasPivots(ChaControl owner)
        {
            foreach (var bone in owner.GetComponentsInChildren<DynamicBone>(true))
                if (IsPivot(bone, owner)) return true;
            return false;
        }

        internal static void DetachNewPivots(List<Studio.OCIChar> actors)
        {
            if (actors.Count == 0) return;
            try
            {
                var editor = AccessTools.TypeByName("HSPE.AMModules.CollidersEditor");
                if (editor == null || !(AccessTools.Field(editor, "_loneColliders")?.GetValue(null) is System.Collections.IDictionary standalone)) return;
                foreach (var actor in actors)
                {
                    var owner = actor.charInfo;
                    if (!owner) continue;
                    int count = 0;
                    foreach (var bone in owner.GetComponentsInChildren<DynamicBone>(true))
                    {
                        if (!IsPivot(bone, owner) || bone.m_Colliders == null) continue;
                        // 独立道具也可挂在其他角色下，按 KKPE 登记表判断归属。
                        count += bone.m_Colliders.RemoveAll(c => c && standalone.Contains(c));
                    }
                    if (count > 0) AutoExport.Log($"[碰撞体] obj={actor.oiCharInfo.dicKey} 已解除新增局部动骨的 {count} 处独立碰撞体绑定");
                }
            }
            catch (Exception e) { AutoExport.Log("[碰撞体] 清理新增动骨绑定失败：" + e.Message); }
        }

        /// <summary>保留场景独立碰撞体的原始设置，只关掉角色碰撞体的「自动吸附新动骨」，返回改动的碰撞体个数。</summary>
        internal static int DisableAutoAttachNewBones()
        {
            int n = 0;
            try
            {
                var pcType = AccessTools.TypeByName("HSPE.PoseController");
                var ceType = AccessTools.TypeByName("HSPE.AMModules.CollidersEditor");
                if (pcType == null || ceType == null) return 0;

                const BindingFlags Inst =
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                const BindingFlags Stat =
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

                var fControllers = pcType.GetField("_poseControllers", Stat);
                var fEditor = pcType.GetField("_collidersEditor", Inst);
                var fFlag = ceType.GetField("_addNewDynamicBonesAsDefault", Inst);
                if (fControllers == null || fEditor == null || fFlag == null) return 0;

                var box = fControllers.GetValue(null) as System.Collections.IEnumerable;
                if (box == null) return 0;

                foreach (var entry in box)
                {
                    object pc = entry;
                    // _poseControllers 可能是 List 也可能是 Dictionary，字典项取 Value
                    if (pc != null && pc.GetType().IsGenericType &&
                        pc.GetType().GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
                        pc = pc.GetType().GetProperty("Value").GetValue(pc, null);
                    if (pc == null) continue;

                    // Independent items (e.g. J694) must register body bones created by ChangeChara.
                    // Only character-owned editors are subject to the hair protection workaround.
                    var component = pc as UnityEngine.Component;
                    if (!component || !component.GetComponentInParent<ChaControl>()) continue;
                    var ed = fEditor.GetValue(pc);
                    if (ed == null) continue;

                    try
                    {
                        if ((bool)fFlag.GetValue(ed))
                        {
                            fFlag.SetValue(ed, false);
                            n++;
                        }
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning(
                    "[碰撞体] 关闭「Enable New Dynamic Bones」失败：" + e.Message);
            }

            if (n > 0)
                KKPEHeightLockPlugin.Log.LogMessage("[碰撞体] 已关闭 " + n
                    + " 个碰撞体的「Enable New Dynamic Bones」（换人后不再自动吸附新动骨）");
            return n;
        }
    }
}
