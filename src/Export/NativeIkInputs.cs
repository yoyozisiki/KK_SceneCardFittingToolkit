using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace KKPEHeightLock
{
    // Read-only view of the incoming NodesConstraints links. Studio controllers commonly
    // keep unit world scale, even under a helper scaled by the character's height.
    internal sealed class NativeIkInputs
    {
        private sealed class Link
        {
            internal object instance;
            internal FieldInfo enabled, offset, rotation;
            internal Transform parent, child;
            internal bool position, scale;
            internal Vector3 originalScale, shift;
            internal Quaternion turn = Quaternion.identity;
            internal bool Active => parent && child && (bool)enabled.GetValue(instance);
        }

        private readonly Dictionary<Transform,Link> positions = new Dictionary<Transform,Link>();
        private readonly Dictionary<Transform,Link> scales = new Dictionary<Transform,Link>();
        private readonly Transform root;

        internal NativeIkInputs(Transform root)
        {
            this.root=root;
            var type=AccessTools.TypeByName("NodesConstraints.NodesConstraints");
            if (type==null) return;
            var plugin=AccessTools.Field(type,"_self")?.GetValue(null);
            if (plugin==null || !(AccessTools.Field(type,"_constraints")?.GetValue(plugin) is IEnumerable links)) return;
            foreach (var item in links)
            {
                var t=item.GetType();
                var parent=t.GetField("parentTransform")?.GetValue(item) as Transform;
                var child=t.GetField("childTransform")?.GetValue(item) as Transform;
                var enabled=t.GetField("enabled");
                if (!parent || !child || enabled==null) continue;
                var link=new Link { instance=item, parent=parent, child=child, enabled=enabled,
                    position=Equals(t.GetField("position")?.GetValue(item),true),
                    scale=Equals(t.GetField("scale")?.GetValue(item),true) };
                if (link.scale && parent.IsChildOf(root))
                {
                    link.originalScale=child.localScale;
                    scales[child]=link;
                }
                if (!link.position) continue;
                positions[child]=link;
                if (!child.IsChildOf(root)) continue;
                link.offset=t.GetField("positionOffset");
                link.rotation=t.GetField("rotationOffset");
                if (link.offset!=null) link.shift=(Vector3)link.offset.GetValue(item);
                if (link.rotation!=null) link.turn=(Quaternion)link.rotation.GetValue(item);
            }
        }

        internal bool HasPinnedEnds()
        {
            foreach (var link in positions.Values)
            {
                if (!link.Active || !link.child.IsChildOf(root) || link.parent.IsChildOf(root)) continue;
                var name=link.child.name;
                if (name=="cf_t_hand_L(work)" || name=="cf_t_hand_R(work)" ||
                    name=="cf_t_leg_L(work)" || name=="cf_t_leg_R(work)") return true;
            }
            return false;
        }

        // Strip only the tool's replacement-time correction, leaving subsequent animation intact.
        internal void Install()
        {
            foreach (var link in positions.Values)
            {
                if (link.offset==null) continue;
                link.shift-=(Vector3)link.offset.GetValue(link.instance);
                if (link.rotation!=null) link.turn=Quaternion.Inverse((Quaternion)link.rotation.GetValue(link.instance))*link.turn;
            }
        }

        internal bool Apply(Transform source, Transform copy)
        {
            if (!positions.TryGetValue(source,out var link) || !link.Active || link.parent.IsChildOf(root)) return false;
            var point=source.position+link.parent.TransformVector(link.shift);
            // A world-space position constraint takes precedence over inherited scale.
            for (var node=link.parent; node && node.parent; node=node.parent)
            {
                if (positions.TryGetValue(node,out var pin) && pin.Active) break;
                var group=node.parent;
                if (!scales.TryGetValue(group,out var scale) || !scale.Active) continue;
                var delta=group.localRotation*Vector3.Scale(scale.originalScale-group.localScale,node.localPosition);
                point+=group.parent ? group.parent.TransformVector(delta) : delta;
                break;
            }
            copy.position=point;
            copy.rotation=source.rotation*link.turn;
            return true;
        }
    }
}
