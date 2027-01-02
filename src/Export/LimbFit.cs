using System;
using System.Collections.Generic;
using UnityEngine;
using Studio;

namespace KKPEHeightLock
{
    // Read the original skeleton on each frame before moving the visible limbs.
    internal sealed class LimbFit
    {
        private static readonly List<LimbFit> active = new List<LimbFit>();
        private readonly OCIChar actor;
        private readonly float time;
        private readonly NativeLimbRig rig;
        private readonly LimbReference reference;
        private readonly Chain[] chains = new Chain[4];

        private static bool Female(OCIChar c) => c != null && c.sex == 1 && c.charInfo &&
            c.charInfo.chaFile?.parameter?.sex == 1 && c.finalIK && c.finalIK.references != null;

        private LimbFit(OCIChar c,LimbReference clip)
        {
            actor = c;
            time = ScenePlayerModule.TimelineTime;
            reference=clip;

            if (clip==null) rig = new NativeLimbRig(c);
            for (int i = 0; i < 4; i++)
            {
                var chain = new Chain();
                if (!chain.Bind(c, i)) continue;
                if (clip==null) chain.CapturePose(c, i >= 2);
                chains[i] = chain;
            }
        }

        internal static LimbFit Capture(OCIChar c,LimbReference clip)
        {
            try { return Female(c) ? new LimbFit(c,clip) : null; }
            catch (Exception) { return null; }
        }

        internal void Install()
        {
            if (!Female(actor)) return;
            // A full clip follows Timeline time even if the cursor moved during replacement.
            if (reference==null && Mathf.Abs(time - ScenePlayerModule.TimelineTime) > 0.001f) return;
            reference?.BindHips();
            int count = 0;
            for (int i = 0; i < 4; i++)
            {
                var chain = chains[i];
                if (chain == null || !chain.Bind(actor,i))
                {
                    chains[i] = null;
                    continue;
                }
                if (reference!=null && i<2) chain.BindSkin(i);
                count++;
            }
            if (count == 0 || !ArmFit.Hook(true)) return;
            try
            {
                rig?.Install();
                if (rig!=null) foreach (var chain in chains) chain?.BindNative(rig);
                active.Add(this);
            }
            catch (Exception e) { rig?.Dispose(); AutoExport.Log("[IK] "+e.Message); }
        }

        internal static bool Any => active.Count != 0;
        internal static void Forget(OCIChar c)
        {
            for (int i = active.Count - 1; i >= 0; i--)
                if (c == null || active[i].actor == c)
                {
                    foreach (var chain in active[i].chains) chain?.Restore();
                    active[i].reference?.Restore();
                    active[i].rig?.Dispose();
                    active.RemoveAt(i);
                }
        }

        internal static void RestoreAll()
        {
            foreach (var fit in active)
            {
                fit.reference?.Restore();
                foreach (var chain in fit.chains) chain?.Restore();
            }
        }

        internal static void Render()
        {
            if (!Cfg.Enabled.Value) return;
            foreach (var fit in active)
            {
                if (!Female(fit.actor) || !fit.actor.charInfo.visibleAll) continue;
                if (!Cfg.LimbRetarget.Value || (fit.rig!=null && !fit.rig.Ready())) continue;
                fit.reference?.DrawHips();
                for (int k=0;k<4;k++) fit.chains[k]?.Solve(fit.reference,k);
            }
        }

        private sealed class Chain
        {
            private Transform a,b,c,root;
            private Transform nativeA,nativeB,nativeC;
            private Quaternion rawA,rawB,rawC,drawA,drawB,drawC;
            private bool drawn, skinDrawn;
            private Transform[] skin;
            private Quaternion[] saved, rendered;

            private Vector3 originalPole, originalOffset;
            private float length;
            private bool crossed;

            internal void CapturePose(OCIChar actor, bool leg)
            {
                var inv=Quaternion.Inverse(root.rotation);
                var upper=b.position-a.position;
                var offset=c.position-a.position;
                originalOffset=inv*offset;
                length=upper.magnitude+Vector3.Distance(b.position,c.position);
                var bend=Vector3.ProjectOnPlane(upper,offset);
                if (bend.sqrMagnitude>0.04f*upper.sqrMagnitude) originalPole=inv*bend.normalized;
                if (!leg) return;
                var r=actor.finalIK.references;
                if (!r.leftThigh || !r.rightThigh || !r.leftCalf || !r.rightCalf || !r.leftFoot || !r.rightFoot) return;
                var hips=r.rightThigh.position-r.leftThigh.position;
                crossed=Vector3.Dot(r.rightCalf.position-r.leftCalf.position,hips)<0f ||
                    Vector3.Dot(r.rightFoot.position-r.leftFoot.position,hips)<0f;
            }
            internal bool Bind(OCIChar actor, int i)
            {
                var r = actor.finalIK.references;
                root = actor.charInfo.transform;
                switch(i)
                {
                    case 0: a=r.leftUpperArm; b=r.leftForearm; c=r.leftHand; break;
                    case 1: a=r.rightUpperArm; b=r.rightForearm; c=r.rightHand; break;
                    case 2: a=r.leftThigh; b=r.leftCalf; c=r.leftFoot; break;
                    default: a=r.rightThigh; b=r.rightCalf; c=r.rightFoot; break;
                }
                return a && b && c && a.IsChildOf(root) && b.IsChildOf(a) && c.IsChildOf(b)
                    && a.GetComponentInParent<ChaControl>() == actor.charInfo
                    && a.GetComponentsInChildren<ChaControl>(true).Length == 0;
            }

            internal void BindSkin(int side)
            {
                skin=LimbReference.ArmSkin(a,b,side);
                saved=new Quaternion[skin.Length];
                rendered=new Quaternion[skin.Length];
            }

            internal void BindNative(NativeLimbRig rig)
            {
                nativeA=rig.Bone(a);
                nativeB=rig.Bone(b);
                nativeC=rig.Bone(c);
            }

            internal void Solve(LimbReference clip, int index)
            {
                if (drawn || !root || !a || !b || !c || !a.gameObject.activeInHierarchy || !a.IsChildOf(root)) return;
                Vector3 goal, pole;
                if (clip!=null) clip.Target(index,out goal,out pole);
                else
                {
                    goal=nativeC.position;
                    pole=Vector3.ProjectOnPlane(nativeB.position-nativeA.position,goal-nativeA.position).normalized;
                    if (crossed && length>1e-5f && originalPole!=Vector3.zero)
                    {
                        var travel=(goal-nativeA.position-root.rotation*originalOffset).magnitude/length;
                        pole=Vector3.Slerp(root.rotation*originalPole,pole,Mathf.InverseLerp(0.1f,0.3f,travel));
                    }
                }
                // Only rotate an existing chain. Preserve the target direction at full extension.
                var start=a.position;
                float l=Vector3.Distance(start,b.position), m=Vector3.Distance(b.position,c.position);
                float d=Vector3.Distance(start,goal);
                if (!(l>1e-5f && m>1e-5f && d>1e-5f && d>=Mathf.Abs(l-m))) return;
                bool straight=d>=l+m;
                if (straight) goal=start+(goal-start)*((l+m)/d);
                rawA=a.localRotation; rawB=b.localRotation; rawC=c.localRotation;
                try
                {
                    // Use the shortest swing from each source segment, avoiding extra axial twist.
                    a.rotation=clip!=null ? clip.Turn(index,0) : nativeA.rotation;
                    var lower=clip!=null ? clip.Turn(index,1) : nativeB.rotation;
                    Place(start,goal,pole,l,m,lower,straight);
                    Refine(goal);
                    // Non-uniform scale can invalidate the triangle estimate. Roll back failed attempts.
                    if (!((goal-c.position).sqrMagnitude<=1e-8f)) return;
                    c.rotation=clip!=null ? clip.Turn(index,2) : nativeC.rotation;
                    drawA=a.localRotation; drawB=b.localRotation; drawC=c.localRotation;
                    drawn=true;
                    if (skin==null || !Cfg.ExportArmCheck.Value) return;
                    // Studio computed twist helpers before the solve. Update rotations only.
                    for(int i=0;i<skin.Length;i++)
                    {
                        if(!skin[i]) continue;
                        saved[i]=skin[i].localRotation;
                        skin[i].localRotation=rendered[i]=clip.Turn(index,3+i);
                    }
                    skinDrawn=true;
                }
                finally
                {
                    if (!drawn) { a.localRotation=rawA; b.localRotation=rawB; c.localRotation=rawC; }
                }
            }
            // Work in the upper joint's parent frame so rotating it preserves radius
            // even under non-uniform scale. Bend the lower joint to match the radius,
            // then align the direction. The transpose carries the radial gradient
            // into the lower joint's parent frame without assuming uniform scale.
            private void Refine(Vector3 goal)
            {
                var upper = a.parent;
                var lower = b.parent;
                var desired = upper.InverseTransformPoint(goal) - a.localPosition;
                if (desired.sqrMagnitude < 1e-10f) return;
                float best = (goal - c.position).sqrMagnitude;
                for (int i=0; i<5 && best>1e-11f; i++)
                {
                    var oldA = a.localRotation;
                    var oldB = b.localRotation;
                    var current = upper.InverseTransformPoint(c.position) - a.localPosition;
                    var map = upper.worldToLocalMatrix * lower.localToWorldMatrix;
                    var arm = lower.InverseTransformPoint(c.position) - b.localPosition;
                    var gradient = Vector3.Cross(arm, map.transpose.MultiplyVector(current.normalized));
                    float slope = gradient.magnitude;
                    if (slope > 1e-5f)
                    {
                        float step = Mathf.Clamp((desired.magnitude-current.magnitude)/slope, -0.2f, 0.2f);
                        b.localRotation = Quaternion.AngleAxis(step*Mathf.Rad2Deg,gradient/slope) * oldB;
                        current = upper.InverseTransformPoint(c.position) - a.localPosition;
                    }
                    if (current.sqrMagnitude > 1e-10f)
                        a.localRotation = Quaternion.FromToRotation(current,desired) * oldA;
                    float error = (goal-c.position).sqrMagnitude;
                    if (!(error < best))
                    {
                        a.localRotation = oldA;
                        b.localRotation = oldB;
                        break;
                    }
                    best = error;
                }
            }

            private void Place(Vector3 start, Vector3 goal, Vector3 pole, float l, float m, Quaternion lower, bool straight)
            {
                float d=Vector3.Distance(start,goal);
                // The shoulder/hip belongs to the already aligned body. Only rotate the
                // two limb segments.
                var axis = (goal-start)/d;
                Vector3 mid;
                if (straight)
                    mid = start + axis * l;
                else if (d <= Mathf.Abs(l - m))
                    mid = start + axis * (l >= m ? l : -l);
                else
                {
                    // Preserve the source bend plane whenever the triangle has two solutions.
                    var bend = Vector3.ProjectOnPlane(pole, axis).normalized;
                    if (bend.sqrMagnitude < 0.5f)
                        bend = Vector3.ProjectOnPlane(b.position - start, axis).normalized;
                    if (bend.sqrMagnitude < 0.5f)
                        bend = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                    float along = (l*l - m*m + d*d) / (2f*d);
                    mid = start + axis*along + bend*Mathf.Sqrt(Mathf.Max(0f, l*l - along*along));
                }
                a.rotation = Quaternion.FromToRotation(b.position - start, mid - start) * a.rotation;
                b.rotation = lower;
                b.rotation = Quaternion.FromToRotation(c.position - b.position, goal - b.position) * lower;
            }

            internal void Restore()
            {
                if (!drawn) return;
                drawn=false;
                if (skinDrawn)
                    for(int i=0;i<skin.Length;i++)
                        if (skin[i] && Quaternion.Angle(skin[i].localRotation,rendered[i])<0.1f)
                            skin[i].localRotation=saved[i];
                skinDrawn=false;
                if (a && Quaternion.Angle(a.localRotation,drawA)<0.1f) a.localRotation=rawA;
                if (b && Quaternion.Angle(b.localRotation,drawB)<0.1f) b.localRotation=rawB;
                if (c && Quaternion.Angle(c.localRotation,drawC)<0.1f) c.localRotation=rawC;
            }
        }
    }
}
