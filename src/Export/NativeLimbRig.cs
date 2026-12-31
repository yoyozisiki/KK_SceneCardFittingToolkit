using System;
using System.Collections.Generic;
using RootMotion;
using RootMotion.FinalIK;
using Studio;
using UnityEngine;

namespace KKPEHeightLock
{
    // Transform-only copy of the original biped. No ChaControl, colliders, renderers or Studio objects.
    internal sealed class NativeLimbRig : IDisposable
    {
        private sealed class Joint
        {
            internal Transform source, copy;
            internal Vector3 position, scale;
            internal Quaternion rotation;
            internal bool handle;
        }

        private readonly Dictionary<Transform, Joint> map = new Dictionary<Transform, Joint>();
        private readonly List<Joint> joints = new List<Joint>();
        private readonly Transform root;
        private readonly NativeIkInputs inputs;
        private readonly OCIChar actor;
        private readonly Vector3 rootPosition;
        private readonly Quaternion rootRotation;
        private readonly IKSolverFullBodyBiped solver = new IKSolverFullBodyBiped();
        private IKSolverFullBodyBiped live;
        private Transform container;
        private Vector3 shift;
        private Quaternion turn;
        private int sampled = -1;
        private bool failed;

        internal NativeLimbRig(OCIChar c)
        {
            actor = c;
            root = c.charInfo.transform;
            inputs = new NativeIkInputs(root);
            rootPosition = root.localPosition;
            rootRotation = root.localRotation;
            var r = c.finalIK.references;
            foreach (var t in new[] {r.root,r.pelvis,r.head,r.leftUpperArm,r.leftForearm,r.leftHand,
                r.rightUpperArm,r.rightForearm,r.rightHand,r.leftThigh,r.leftCalf,r.leftFoot,
                r.rightThigh,r.rightCalf,r.rightFoot,c.finalIK.solver.rootNode}) Remember(t);
            foreach (var t in r.spine) Remember(t);
            foreach (var ik in c.listIKTarget) Remember(ik.targetObject, true);
        }

        private void Remember(Transform t, bool handle = false)
        {
            if (!t || map.ContainsKey(t)) return;
            if (t != root)
            {
                if (!t.IsChildOf(root)) throw new InvalidOperationException("骨骼不属于当前角色 " + t.name);
                Remember(t.parent);
            }
            var j = new Joint {source=t, position=t.localPosition, scale=t.localScale,
                rotation=t.localRotation, handle=handle};
            joints.Add(j);
            map.Add(t,j);
        }

        internal Transform Bone(Transform t) => t ? map[t].copy : null;

        internal void Install()
        {
            inputs.Install();
            live = actor.finalIK.solver;
            var r = actor.finalIK.references;
            shift = rootPosition - root.localPosition;
            turn = rootRotation * Quaternion.Inverse(root.localRotation);
            foreach (var j in joints)
            {
                var t = j.source;
                var go = new GameObject("SCT_" + t.name) {hideFlags=HideFlags.HideAndDontSave};
                j.copy = go.transform;
                if (t == root) container = j.copy;
                else j.copy.SetParent(Bone(t.parent), false);
                j.copy.localPosition = j.position;
                j.copy.localRotation = j.rotation;
                j.copy.localScale = j.scale;
            }
            SyncRoot();
            var refs = new BipedReferences {
                root=Bone(r.root), pelvis=Bone(r.pelvis), head=Bone(r.head),
                spine=Array.ConvertAll(r.spine, Bone), eyes=new Transform[0],
                leftUpperArm=Bone(r.leftUpperArm), leftForearm=Bone(r.leftForearm), leftHand=Bone(r.leftHand),
                rightUpperArm=Bone(r.rightUpperArm), rightForearm=Bone(r.rightForearm), rightHand=Bone(r.rightHand),
                leftThigh=Bone(r.leftThigh), leftCalf=Bone(r.leftCalf), leftFoot=Bone(r.leftFoot),
                rightThigh=Bone(r.rightThigh), rightCalf=Bone(r.rightCalf), rightFoot=Bone(r.rightFoot)
            };
            solver.SetToReferences(refs,Bone(live.rootNode));
            if (!solver.initiated) throw new InvalidOperationException("原骨架 IK 初始化失败");
            live.OnPreRead += Evaluate;
        }

        private void SyncRoot()
        {
            var parent = root.parent;
            var position = root.localPosition + shift;
            var rotation = turn * root.localRotation;
            container.position = parent ? parent.TransformPoint(position) : position;
            container.rotation = parent ? parent.rotation * rotation : rotation;
            container.localScale = root.lossyScale;
        }

        private void SyncPose()
        {
            SyncRoot();
            for (int i=1;i<joints.Count;i++)
            {
                var j = joints[i];
                var src = j.source;
                if (j.handle && inputs.Apply(src,j.copy)) continue;
                j.copy.localRotation = src.localRotation;
                j.copy.localPosition = j.handle ? src.localPosition : j.position;
            }
        }

        private void Evaluate()
        {
            if (failed || !Cfg.Enabled.Value || !Cfg.LimbRetarget.Value || !root || !container) return;
            try
            {
                SyncPose();
                solver.IKPositionWeight = live.IKPositionWeight;
                solver.iterations = live.iterations;
                solver.spineStiffness = live.spineStiffness;
                solver.pullBodyVertical = live.pullBodyVertical;
                solver.pullBodyHorizontal = live.pullBodyHorizontal;
                solver.spineMapping.twistWeight = live.spineMapping.twistWeight;
                for (int i=0;i<solver.effectors.Length;i++)
                {
                    var src = live.effectors[i];
                    var dst = solver.effectors[i];
                    dst.target = Bone(src.target);
                    dst.positionWeight = src.positionWeight;
                    dst.rotationWeight = src.rotationWeight;
                    dst.maintainRelativePositionWeight = src.maintainRelativePositionWeight;
                    dst.positionOffset = src.positionOffset;
                }
                for (int i=0;i<4;i++)
                {
                    var src = live.chain[i+1];
                    var dst = solver.chain[i+1];
                    dst.pull=src.pull;
                    dst.reach=src.reach;
                    dst.push=src.push;
                    dst.pin=src.pin;
                    dst.bendConstraint.bendGoal = Bone(src.bendConstraint.bendGoal);
                    dst.bendConstraint.weight = src.bendConstraint.weight;
                    solver.limbMappings[i].weight = live.limbMappings[i].weight;
                    solver.limbMappings[i].maintainRotationWeight = live.limbMappings[i].maintainRotationWeight;
                }
                solver.Update();
                sampled = Time.frameCount;
            }
            catch (Exception) { failed=true; }
        }

        internal bool Ready()
        {
            if (failed || !root || !container) return false;
            if (sampled == Time.frameCount) return true;
            // FK-only frames have no FinalIK callback.
            try { SyncPose(); return true; }
            catch (Exception) { failed=true; return false; }
        }

        public void Dispose()
        {
            if (live != null) live.OnPreRead -= Evaluate;
            if (container) UnityEngine.Object.Destroy(container.gameObject);
        }
    }
}
