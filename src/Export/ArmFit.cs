using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;

namespace KKPEHeightLock
{
    // Compare the two sides independently, on the same paused Timeline frame.
    internal sealed class ArmFit
    {
        private readonly Studio.OCIChar actor;
        private readonly int key;
        private readonly float time;
        private readonly List<Pose> original = new List<Pose>(2);

        private ArmFit(Studio.OCIChar actor, int key)
        {
            this.actor = actor;
            this.key = key;
            time = ScenePlayerModule.TimelineTime;
        }

        private static bool Female(Studio.OCIChar o)
            => o != null && o.charInfo != null && o.charInfo.chaFile?.parameter != null
                && ArmFlip.Female(o.sex, o.charInfo.chaFile.parameter.sex);

        private struct Pose
        {
            public bool left;
            public Vector3 axis;
            public Quaternion wrist, forearm, hand;
        }

        private bool Read(bool left, out Pose pose)
        {
            pose = default(Pose);
            var ik = actor.finalIK;
            if (!ik || !ik.enabled || ik.references == null) return false;
            var rig = ik.references;
            var fore = left ? rig.leftForearm : rig.rightForearm;
            var palm = left ? rig.leftHand : rig.rightHand;
            if (!fore || !palm || palm.parent != fore || !palm.gameObject.activeInHierarchy ||
                !fore.IsChildOf(actor.charInfo.transform) || palm.localPosition.sqrMagnitude < 1e-8f) return false;
            var suffix = left ? "_L" : "_R";
            var wrist = fore.Find("cf_d_wrist" + suffix);
            var mid = fore.Find("cf_d_forearm02" + suffix);
            if (!wrist || !mid) return false;
            pose.left = left;
            pose.axis = palm.localPosition.normalized;
            pose.wrist = wrist.localRotation;
            pose.forearm = mid.localRotation;
            pose.hand = palm.localRotation;
            return true;
        }

        internal static ArmFit Capture(Studio.OCIChar actor, int key)
        {
            if (!Female(actor)) return null;
            try
            {
                var fit = new ArmFit(actor, key);
                Pose pose;
                if (fit.Read(true, out pose)) fit.original.Add(pose);
                if (fit.Read(false, out pose)) fit.original.Add(pose);
                return fit.original.Count > 0 ? fit : null;
            }
            catch (Exception ex) { AutoExport.Log($"[手臂] obj={key} 采样失败 {ex.Message}"); return null; }
        }

        internal void Check()
        {
            if (!Female(actor)) return;
            if (Mathf.Abs(ScenePlayerModule.TimelineTime - time) > 0.001f)
            {
                AutoExport.Log($"[手臂] obj={key} 时间轴已移动，跳过跨帧校正");
                return;
            }
            foreach (var source in original)
            {
                try
                {
                    Pose after;
                    if (!Read(source.left, out after)) continue;
                    float wrist = Quaternion.Angle(source.wrist, after.wrist);
                    float mid = Quaternion.Angle(source.forearm, after.forearm);
                    float axis = Vector3.Angle(source.axis, after.axis);
                    float hand = Quaternion.Angle(source.hand, after.hand);
                    bool fixWrist = ArmFlip.Mismatch(wrist, mid, hand, axis);
                    bool fixMid = ArmFlip.Mismatch(mid, wrist, hand, axis);
                    // A displaced hand can twist both skin helpers before the visual IK pass.
                    if (LimbFit.RepairedHand(actor, source.left))
                    {
                        fixWrist |= wrist>15f;
                        fixMid |= mid>15f;
                    }
                    string suffix = source.left ? "_L" : "_R";
                    if (fixWrist || fixMid)
                    {
                        var rig = actor.finalIK.references;
                        var palm = source.left ? rig.leftHand : rig.rightHand;
                        if (fixes.Count == 0 && !Hook(true)) throw new InvalidOperationException("找不到骨骼更新阶段");
                        void Correct(string name, Quaternion before, Quaternion current)
                        {
                            fixes.Add(new Correction { actor=actor, left=source.left, skin=palm.parent.Find(name+suffix),
                                palm=palm, axis=source.axis, delta=before*Quaternion.Inverse(current) });
                        }
                        if (fixWrist) Correct("cf_d_wrist",source.wrist,after.wrist);
                        if (fixMid) Correct("cf_d_forearm02",source.forearm,after.forearm);
                    }
                    string action = fixWrist && fixMid ? "校正腕部和前臂" : fixWrist ? "校正腕部" : fixMid ? "校正前臂" : "保持";
                    KKPEHeightLockPlugin.Log.LogInfo($"[手臂] female obj={key}{suffix} {action} 腕部差={wrist:F1}° 前臂差={mid:F1}° 手掌差={hand:F1}° 偏轴={axis:F1}°");
                }
                catch (Exception ex) { AutoExport.Log($"[手臂] obj={key} 检测失败 {ex.Message}"); }
            }
        }

        // Modify only the skin helper between IK evaluation and skinning.
        // Keep the live animation, applying only the measured replacement error.
        private sealed class Correction
        {
            internal Studio.OCIChar actor;
            internal Transform skin, palm;
            internal bool left;
            internal Quaternion delta;
            internal Vector3 axis;
            private Quaternion rawRotation, renderedRotation;
            private Vector3 rawPosition, renderedPosition;
            private bool drawn;

            internal void Render()
            {
                if (drawn || !skin || !palm || !Female(actor) || !Cfg.ExportArmCheck.Value ||
                    !actor.finalIK || !actor.finalIK.enabled || !skin.gameObject.activeInHierarchy ||
                    skin.parent != palm.parent) return;
                var rig = actor.finalIK.references;
                if (rig == null || (left ? rig.leftHand : rig.rightHand) != palm) return;
                var direction = palm.localPosition;
                if (direction.sqrMagnitude < 1e-8f || Vector3.Angle(axis, direction) > 25f) return;
                var swing = Quaternion.FromToRotation(axis, direction);
                rawRotation = skin.localRotation;
                rawPosition = skin.localPosition;
                renderedRotation = swing * delta * rawRotation;
                renderedPosition = swing * rawPosition;
                skin.localRotation = renderedRotation;
                skin.localPosition = renderedPosition;
                drawn = true;
            }

            internal void Restore()
            {
                if (!drawn) return;
                drawn = false;
                if (!skin || !Female(actor)) return;
                if (Quaternion.Angle(skin.localRotation, renderedRotation) < 0.1f) skin.localRotation = rawRotation;
                if (skin.localPosition == renderedPosition) skin.localPosition = rawPosition;
            }
        }

        private static readonly List<Correction> fixes = new List<Correction>();

        private static void RenderWrists()
        {
            LimbFit.Render();
            foreach (var fix in fixes) fix.Render();
        }

        internal static void RestoreWrists()
        {
            LimbFit.RestoreAll();
            foreach (var fix in fixes) fix.Restore();
        }

        internal static void Forget(Studio.OCIChar changed)
        {
            if (changed == null || changed.sex != 1) return;
            LimbFit.Forget(changed);
            for (int i = fixes.Count - 1; i >= 0; i--)
            {
                if (fixes[i].actor != changed) continue;
                fixes[i].Restore();
                fixes.RemoveAt(i);
            }
            if (fixes.Count == 0 && !LimbFit.Any) Hook(false);
        }

        internal static void ClearWrists()
        {
            if (fixes.Count > 0 || LimbFit.Any) Hook(false);
            LimbFit.Forget(null);
            RestoreWrists();
            fixes.Clear();
        }

        // Camera callbacks run after Unity has already skinned the body.
        // Preserve all other runtime systems and insert only our own callback.
        internal static bool Hook(bool enable)
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var stages = loop.subSystemList;
            for (int i = 0; i < stages.Length; i++)
            {
                if (stages[i].type != typeof(UnityEngine.PlayerLoop.PreLateUpdate)) continue;
                var list = new List<PlayerLoopSystem>(stages[i].subSystemList);
                int removed = list.RemoveAll(x => x.type == typeof(ArmFit));
                if (!enable && removed == 0) return true;
                if (enable) list.Add(new PlayerLoopSystem { type = typeof(ArmFit), updateDelegate = RenderWrists });
                stages[i].subSystemList = list.ToArray();
                PlayerLoop.SetPlayerLoop(loop);
                return true;
            }
            return false;
        }

    }
}
