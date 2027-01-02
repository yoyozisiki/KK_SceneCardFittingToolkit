using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace KKPEHeightLock
{
    internal static class StudioBoneCache
    {
        private static readonly Type Optimizer = AccessTools.TypeByName("IllusionFixes.StudioOptimizations");
        private static readonly FieldInfo Assistant = Optimizer == null ? null : AccessTools.Field(Optimizer, "assistant");
        private static readonly FieldInfo Root = Assistant == null ? null : AccessTools.Field(Assistant.FieldType, "_root");

        // ChangeChara 会拆掉旧头发。让 FindChild 在下次查找时自行重建当前角色的子节点缓存。
        internal static void Invalidate(ChaControl owner)
        {
            if (!owner || Root == null || !Assistant.IsStatic || Root.FieldType != typeof(Transform)) return;
            try
            {
                var cache = Assistant.GetValue(null);
                if (cache != null && Root.GetValue(cache) is Transform root && root && root.IsChildOf(owner.transform))
                    Root.SetValue(cache, null);
            }
            catch (Exception e) { AutoExport.Log("[换人] 刷新骨骼缓存失败：" + e.Message); }
        }
    }
}
