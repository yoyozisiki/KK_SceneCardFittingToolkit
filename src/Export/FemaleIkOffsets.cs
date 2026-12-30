using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace KKPEHeightLock
{
    // NodesConstraints recomputes world-space IK targets after Studio moves the root.
    // Shift only the incoming links of this character. Shared parents stay untouched.
    internal sealed class FemaleIkOffsets
    {
        private readonly List<Action> undo = new List<Action>();

        internal void Restore()
        {
            foreach (var restore in undo) restore();
            undo.Clear();
        }

        internal int Shift(Transform root, Vector3 pivot, Vector3 goal, Quaternion rotation)
        {
            var type = AccessTools.TypeByName("NodesConstraints.NodesConstraints");
            if (type == null) return 0;
            var plugin = AccessTools.Field(type, "_self")?.GetValue(null);
            if (plugin == null || !(AccessTools.Field(type, "_constraints")?.GetValue(plugin) is IEnumerable links))
                return 0;

            var updates = new List<Action>();
            bool hips = false;
            int targets = 0;
            foreach (object link in links)
            {
                var t = link.GetType();
                var child = t.GetField("childTransform")?.GetValue(link) as Transform;
                if (!child || !child.IsChildOf(root) || !child.name.StartsWith("cf_t_", StringComparison.Ordinal)
                    || !child.name.EndsWith("(work)", StringComparison.Ordinal)) continue;
                if (!Equals(t.GetField("enabled")?.GetValue(link), true) ||
                    !Equals(t.GetField("position")?.GetValue(link), true)) continue;
                var parent = t.GetField("parentTransform")?.GetValue(link) as Transform;
                if (!parent || parent.IsChildOf(root)) continue;
                var field = t.GetField("positionOffset");
                if (!(field?.GetValue(link) is Vector3 before)) return 0;
                // NodesConstraints evaluates parent.TransformPoint(offset).
                // Rotate around the sampled joint, then translate. Compute all offsets
                // before writing any of them, so every target uses the same pose.
                var desired = goal + rotation * (child.position - pivot);
                var local = parent.InverseTransformPoint(desired) - parent.InverseTransformPoint(child.position);
                if (!(local.sqrMagnitude < float.PositiveInfinity)) return 0;
                targets++;
                hips |= child.name == "cf_t_hips(work)";
                updates.Add(() => {
                    undo.Add(() => field.SetValue(link, before));
                    field.SetValue(link, before + local);
                });
                if (rotation == Quaternion.identity || !Equals(t.GetField("rotation")?.GetValue(link), true))
                    continue;
                var rotationField = t.GetField("rotationOffset");
                if (!(rotationField?.GetValue(link) is Quaternion oldRotation)) return 0;
                var corrected = Quaternion.Inverse(parent.rotation) * rotation * parent.rotation * oldRotation;
                updates.Add(() => {
                    undo.Add(() => rotationField.SetValue(link, oldRotation));
                    rotationField.SetValue(link, corrected);
                });
            }
            if (!hips) return 0;
            foreach (var update in updates) update();
            return targets;
        }
    }
}
