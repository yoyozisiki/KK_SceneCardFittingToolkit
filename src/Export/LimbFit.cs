using System;
using System.Collections.Generic;
using UnityEngine;
using Studio;

namespace KKPEHeightLock
{
    // Calibrate on the same Timeline frame, then follow the live IK output.
    internal sealed class LimbFit
    {
        private static readonly List<LimbFit> active = new List<LimbFit>();
        private readonly OCIChar actor;
        private readonly int key;
        private readonly float time;
        private readonly bool timeline;
        private readonly Chain[] chains = new Chain[4];

        private static bool Female(OCIChar c) => c != null && c.sex == 1 && c.charInfo &&
            c.charInfo.chaFile?.parameter?.sex == 1 && c.finalIK && c.finalIK.references != null;

        private LimbFit(OCIChar c, int id)
        {
            actor = c;
            key = id;
            time = ScenePlayerModule.TimelineTime;
            timeline = ScenePlayerModule.TimelineHasContent;
            for (int i = 0; i < 4; i++)
            {
                var chain = new Chain();
                if (!chain.Bind(c, i)) continue;
                chain.Capture();
                chains[i] = chain;
            }
        }

        internal static LimbFit Capture(OCIChar c, int id) => Female(c) ? new LimbFit(c,id) : null;

        internal void Install()
        {
            if (!Female(actor) || Mathf.Abs(time - ScenePlayerModule.TimelineTime) > 0.001f) return;
            int count = 0;
            for (int i = 0; i < 4; i++)
            {
                var chain = chains[i];
                if (chain == null || !chain.Bind(actor,i) || !chain.Calibrate())
                {
                    chains[i] = null;
                    continue;
                }
                count++;
                AutoExport.Log($"[四肢] female #{key} {new[]{"左手","右手","左脚","右脚"}[i]} {chain.Mode}");
            }
            if (count == 0 || !ArmFit.Hook(true)) return;
            active.Add(this);
        }

        internal static bool Any => active.Count != 0;
        internal static void Forget(OCIChar c)
        {
            for (int i = active.Count - 1; i >= 0; i--)
                if (c == null || active[i].actor == c)
                {
                    foreach (var chain in active[i].chains) chain?.Restore();
                    active.RemoveAt(i);
                }
        }

        internal static void RestoreAll()
        {
            foreach (var fit in active)
                foreach (var chain in fit.chains) chain?.Restore();
        }

        internal static void Render()
        {
            if (!Cfg.Enabled.Value || !Cfg.LimbRetarget.Value) return;
            foreach (var fit in active)
            {
                if (!Female(fit.actor) || !fit.actor.charInfo.visibleAll) continue;
                // IK may settle differently on subsequent frames of a paused timeline.
                bool reference = fit.timeline && Mathf.Abs(ScenePlayerModule.TimelineTime - fit.time) < 0.0001f;
                foreach (var chain in fit.chains) chain?.Solve(reference);
            }
        }

        private sealed class Chain
        {
            private Transform a,b,c,root;
            private Vector3 target, pole, offset, restPole;
            private Quaternion originalTip, originalA, originalB, deltaA, deltaB, tipDelta;
            private Quaternion rawA,rawB,rawC,drawA,drawB,drawC;
            private bool drawn;
            internal string Mode { get; private set; }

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

            internal void Capture()
            {
                target = c.position;
                pole = Vector3.ProjectOnPlane(b.position-a.position, target-a.position).normalized;
                originalA = a.localRotation;
                originalB = b.localRotation;
                originalTip = c.rotation;
            }

            internal bool Calibrate()
            {
                float l = Vector3.Distance(a.position,b.position), m = Vector3.Distance(b.position,c.position);
                float d = Vector3.Distance(target,a.position);
                if (!(l > 1e-5f && m > 1e-5f && d < float.PositiveInfinity)) return false;
                bool outside = d > l+m+1e-5f || d < Mathf.Abs(l-m)-1e-5f || d < 1e-5f;
                Mode = $"{(outside ? "最近可达点" : "原点位")} 距离={d:F5} 可达={Mathf.Abs(l-m):F5}~{l+m:F5}";
                RecordBaseline();
                return true;
            }

            private void RecordBaseline()
            {
                deltaA = originalA * Quaternion.Inverse(a.localRotation);
                deltaB = originalB * Quaternion.Inverse(b.localRotation);
                tipDelta = Quaternion.Inverse(c.rotation) * originalTip;
                offset = root.InverseTransformVector(target-c.position);
                restPole = root.InverseTransformDirection(pole);
            }

            internal void Solve(bool reference)
            {
                if (drawn || !root || !a || !b || !c || !a.gameObject.activeInHierarchy || !a.IsChildOf(root)) return;
                if (reference) RecordBaseline();
                rawA=a.localRotation; rawB=b.localRotation; rawC=c.localRotation;
                var start=a.position;
                var goal=c.position + root.TransformVector(offset);
                float l=Vector3.Distance(start,b.position), m=Vector3.Distance(b.position,c.position);
                float d=Vector3.Distance(start,goal);
                if (!(l>1e-5f && m>1e-5f && d<float.PositiveInfinity)) return;
                var endRotation=c.rotation*tipDelta;
                a.localRotation=deltaA*rawA;
                b.localRotation=deltaB*rawB;
                // The shoulder/hip belongs to the already aligned body. Only rotate the
                // two limb segments. Project the old endpoint onto the reachable shell.
                var axis = d > 1e-5f ? (goal - start) / d : (c.position - start).normalized;
                if (axis.sqrMagnitude < 0.5f) axis = (b.position - start).normalized;
                float reach = Mathf.Clamp(d, Mathf.Abs(l - m), l + m);
                Vector3 mid;
                if (reach >= l + m)
                    mid = start + axis * l;
                else if (reach <= Mathf.Abs(l - m))
                    mid = start + axis * (l >= m ? l : -l);
                else
                {
                    // Preserve the source bend plane whenever the triangle has two solutions.
                    var bend = Vector3.ProjectOnPlane(root.TransformDirection(restPole), axis).normalized;
                    if (bend.sqrMagnitude < 0.5f)
                        bend = Vector3.ProjectOnPlane(b.position - start, axis).normalized;
                    if (bend.sqrMagnitude < 0.5f)
                        bend = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                    float along = (l*l - m*m + reach*reach) / (2f*reach);
                    mid = start + axis*along + bend*Mathf.Sqrt(Mathf.Max(0f, l*l - along*along));
                }
                var tip = start + axis * reach;
                a.rotation = Quaternion.FromToRotation(b.position - start, mid - start) * a.rotation;
                b.rotation = Quaternion.FromToRotation(c.position - b.position, tip - b.position) * b.rotation;
                c.rotation = endRotation;
                drawA=a.localRotation; drawB=b.localRotation; drawC=c.localRotation;
                drawn=true;
            }

            internal void Restore()
            {
                if (!drawn) return;
                drawn=false;
                if (a && Quaternion.Angle(a.localRotation,drawA)<0.1f) a.localRotation=rawA;
                if (b && Quaternion.Angle(b.localRotation,drawB)<0.1f) b.localRotation=rawB;
                if (c && Quaternion.Angle(c.localRotation,drawC)<0.1f) c.localRotation=rawC;
            }
        }
    }
}
