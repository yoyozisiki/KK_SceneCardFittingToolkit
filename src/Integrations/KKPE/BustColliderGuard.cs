using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace KKPEHeightLock
{
    // Only filter the current solver pass. KKPE owns the original list and its save data.
    [HarmonyPatch(typeof(DynamicBone_Ver02), "UpdateDynamicBones")]
    internal static class BustColliderGuard
    {
        private static readonly ConditionalWeakTable<DynamicBone_Ver02, List<DynamicBoneCollider>> buffers =
            new ConditionalWeakTable<DynamicBone_Ver02, List<DynamicBoneCollider>>();
        private static IDictionary standalone;

        private static bool Invalid(DynamicBoneCollider c, DynamicBone_Ver02 db)
        {
            if (!c || c.m_Bound != DynamicBoneCollider.Bound.Inside) return false;
            if (standalone == null)
            {
                var editor = AccessTools.TypeByName("HSPE.AMModules.CollidersEditor");
                if (editor == null) return false;
                standalone = AccessTools.Field(editor, "_loneColliders")?.GetValue(null) as IDictionary;
            }
            if (standalone == null || !standalone.Contains(c)) return false;
            if (c.m_Radius == 0f) return true;

            // Inside pulls even distant particles into the collider. At this point
            // InitTransforms has restored the chain, so measure its unforced reach.
            var bones = db.Bones;
            if (bones == null || bones.Count < 2 || !bones[0]) return false;
            float reach = 0f;
            for (int i = 1; i < bones.Count; i++)
            {
                if (!bones[i]) return false;
                reach += Vector3.Distance(bones[i - 1].position, bones[i].position);
            }
            if (reach <= 0f) return false;

            // Enclose both capsule ends using the same dimensions as Collide().
            var tr = c.transform;
            var axis = c.m_Direction == DynamicBoneCollider.Direction.X ? Vector3.right :
                c.m_Direction == DynamicBoneCollider.Direction.Y ? Vector3.up : Vector3.forward;
            float half = Mathf.Max(0f, (c.m_Height - c.m_Radius) * 0.5f);
            float extent = c.m_Radius * Mathf.Abs(tr.lossyScale.z) + tr.TransformVector(axis * half).magnitude;
            float limit = reach + extent;
            return (tr.TransformPoint(c.m_Center) - bones[0].position).sqrMagnitude > limit * limit;
        }

        [HarmonyPrefix]
        private static void Prefix(DynamicBone_Ver02 __instance, out List<DynamicBoneCollider> __state)
        {
            __state = null;
            var all = __instance.Colliders;
            if (!Cfg.Enabled.Value || !Cfg.FixBustAttraction.Value || all == null || all.Count == 0) return;
            int i = 0;
            while (i < all.Count && !Invalid(all[i], __instance)) i++;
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
                KKPEHeightLockPlugin.Log.LogInfo("[碰撞体] 已过滤女性胸部异常 Inside 独立碰撞器 " + __instance.name);
            }
            if (ReferenceEquals(safe, all)) return;
            safe.Clear();
            for (int j = 0; j < all.Count; j++)
                if (j < i || (j > i && !Invalid(all[j], __instance))) safe.Add(all[j]);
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
