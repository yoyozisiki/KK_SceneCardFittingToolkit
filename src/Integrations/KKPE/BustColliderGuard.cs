using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace KKPEHeightLock
{
    // Only filter the current solver pass. KKPE owns the original list and its save data.
    [HarmonyPatch(typeof(DynamicBone_Ver02), "UpdateDynamicBones")]
    internal static class BustColliderGuard
    {
        private static readonly ConditionalWeakTable<DynamicBone_Ver02, List<DynamicBoneCollider>> buffers =
            new ConditionalWeakTable<DynamicBone_Ver02, List<DynamicBoneCollider>>();
        private static IDictionary standalone;

        private static bool Invalid(DynamicBoneCollider c)
        {
            if (!c || c.m_Radius != 0f || c.m_Bound != DynamicBoneCollider.Bound.Inside) return false;
            if (standalone == null)
            {
                var editor = AccessTools.TypeByName("HSPE.AMModules.CollidersEditor");
                if (editor == null) return false;
                standalone = AccessTools.Field(editor, "_loneColliders")?.GetValue(null) as IDictionary;
            }
            return standalone != null && standalone.Contains(c);
        }

        [HarmonyPrefix]
        private static void Prefix(DynamicBone_Ver02 __instance, out List<DynamicBoneCollider> __state)
        {
            __state = null;
            var all = __instance.Colliders;
            if (!Cfg.Enabled.Value || !Cfg.FixBustAttraction.Value || all == null || all.Count == 0) return;
            int i = 0;
            while (i < all.Count && !Invalid(all[i])) i++;
            if (i == all.Count) return;
            var owner = __instance.GetComponentInParent<ChaControl>();
            if (!owner || owner.chaFile?.parameter?.sex != 1 ||
                (owner.getDynamicBoneBust(ChaInfo.DynamicBoneKind.BreastL) != __instance &&
                 owner.getDynamicBoneBust(ChaInfo.DynamicBoneKind.BreastR) != __instance)) return;

            List<DynamicBoneCollider> safe;
            if (!buffers.TryGetValue(__instance, out safe))
            {
                safe = new List<DynamicBoneCollider>(all.Count);
                buffers.Add(__instance, safe);
                KKPEHeightLockPlugin.Log.LogInfo("[碰撞体] 已过滤女性胸部零半径 Inside 独立碰撞器 " + __instance.name);
            }
            if (ReferenceEquals(safe, all)) return;
            safe.Clear();
            for (int j = 0; j < all.Count; j++)
                if (j < i || (j > i && !Invalid(all[j]))) safe.Add(all[j]);
            __state = all;
            __instance.Colliders = safe;
        }

        [HarmonyFinalizer]
        private static void Finalizer(DynamicBone_Ver02 __instance, List<DynamicBoneCollider> __state)
        {
            if (__state != null) __instance.Colliders = __state;
        }
    }
}
