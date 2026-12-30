using System;
using System.Collections.Generic;
using Studio;
using UnityEngine;

namespace KKPEHeightLock
{
    internal sealed class ContactFit
    {
        private OCIChar actor;
        private int key;
        private Vector3 original, previousPosition, previousRotation;
        private Quaternion orientation;
        private float angleError;
        private string Label => Anchor == "cf_j_head" ? "头部" : "骨盆";
        private static readonly SortedDictionary<int, string> results = new SortedDictionary<int, string>();
        internal static IEnumerable<string> Status => results.Values;
        internal static void ClearStatus() => results.Clear();

        private static void Report(int id, string message)
        {
            results[id] = $"#{id}  {message}";
            KKPEHeightLockPlugin.Log.LogInfo($"[双点] obj={id} frame={Time.frameCount} t={ScenePlayerModule.TimelineTime:F5} {message}");
        }

        private void Result(string message) => Report(key, $"{Label} d={Distance:F4}  {message}");
        private float time, error;
        private bool moved;
        private readonly FemaleIkOffsets offsets = new FemaleIkOffsets();
        internal string Anchor { get; private set; }
        internal float Distance { get; private set; }
        internal float Residual { get; private set; } = float.NaN;

        private static bool IsVisibleActor(OCIChar c, int sex)
        {
            return c != null && c.sex == sex && c.charInfo && c.charInfo.visibleAll
                && c.charInfo.chaFile?.parameter?.sex == sex
                && (c.treeNodeObject == null || c.treeNodeObject.visible);
        }

        internal static Transform Find(OCIChar c, params string[] names)
        {
            var bones = c.charInfo.GetComponentsInChildren<Transform>(true);
            foreach (var n in names)
                foreach (var t in bones)
                    if (t.name == n && t.GetComponentInParent<ChaControl>() == c.charInfo) return t;
            return null;
        }

        internal static ContactFit Capture(OCIChar female, int key, float headLimit, float pelvisLimit)
        {
            try
            {
                if (!IsVisibleActor(female, 1) || !(headLimit >= 0 && headLimit <= 10f && pelvisLimit >= 0 && pelvisLimit <= 10f))
                {
                    Report(key, "跳过：角色不可见或阈值无效");
                    return null;
                }
                // Measure proximity at the contact markers, never at the skeleton pivots.
                var mouth = Find(female, "a_n_mouth", "cf_J_MouthMove");
                var lower = Find(female, "cf_j_kokan", "a_n_kokan");
                float upperDistance = float.PositiveInfinity, lowerDistance = float.PositiveInfinity;
                int males = 0, references = 0;
                foreach (var obj in Studio.Studio.Instance.dicObjectCtrl.Values)
                {
                    var male = obj as OCIChar;
                    if (!IsVisibleActor(male, 0)) continue;
                    males++;
                    var tip = Find(male, "cm_J_dan119_00", "cm_J_dan109_00");
                    if (!tip || tip.IsChildOf(female.charInfo.transform)) continue;
                    references++;
                    if (mouth) upperDistance = Mathf.Min(upperDistance, Vector3.Distance(mouth.position, tip.position));
                    if (lower) lowerDistance = Mathf.Min(lowerDistance, Vector3.Distance(lower.position, tip.position));
                }
                string distances = $"头部 {Format(upperDistance)}/{headLimit:F3}  骨盆 {Format(lowerDistance)}/{pelvisLimit:F3}";
                bool head = upperDistance <= headLimit;
                bool pelvis = lowerDistance <= pelvisLimit;
                if (!head && !pelvis)
                {
                    string reason = males == 0 ? "无可见男性" : references == 0 ? "无独立男性骨骼参考点"
                        : !mouth && !lower ? "缺少检测点" : distances;
                    Report(key, "换人前未触发  " + reason);
                    return null;
                }
                bool useHead = head && (!pelvis || upperDistance <= lowerDistance);
                float nearest = useHead ? upperDistance : lowerDistance;
                string name = useHead ? "cf_j_head" : "cf_j_hips";
                var pivot = Find(female, name);
                if (!pivot) { Report(key, $"命中但缺少原骨骼 {name}"); return null; }
                var fit = new ContactFit { actor = female, key = key, time = ScenePlayerModule.TimelineTime,
                    original = pivot.position, orientation = pivot.rotation, Anchor = name, Distance = nearest };
                fit.Result("换人前已触发  " + distances);
                return fit;
            }
            catch (Exception ex) { Report(key, "采样失败 " + ex.Message); return null; }
        }

        private static string Format(float d) => float.IsInfinity(d) ? "缺失" : d.ToString("F4");
        private bool SameFrame() => IsVisibleActor(actor, 1) && Mathf.Abs(ScenePlayerModule.TimelineTime - time) < 0.001f;

        // Restore both Studio channels, including the original Euler representation.
        private void Rollback(string reason)
        {
            if (moved)
            {
                offsets.Restore();
                var change = actor.guideObject.changeAmount;
                change.rot = previousRotation;
                change.pos = previousPosition;
                moved = false;
            }
            Result("已回退 " + reason);
        }

        internal void Apply()
        {
            try
            {
                if (moved) return;
                if (!SameFrame()) { Result("跳过：时间轴或角色状态变化"); return; }
                var target = Find(actor, Anchor);
                var guide = actor.guideObject;
                if (!target || guide == null || !guide.transformTarget || guide.changeAmount == null ||
                    !target.IsChildOf(guide.transformTarget)) { Result("跳过：缺少目标骨骼或控制器"); return; }
                var root = guide.transformTarget;
                foreach (var c in root.GetComponentsInChildren<ChaControl>(true))
                    if (c != actor.charInfo) { Result("跳过：下挂其他角色"); return; }

                error = Vector3.Distance(original, target.position);
                angleError = Quaternion.Angle(orientation, target.rotation);
                if (!(error <= 0.5f && angleError <= 180f)) { Result("跳过：位移过大或姿态无效"); return; }
                Result($"换装及时间轴复位后校正  位置误差 {error:F5} 朝向误差 {angleError:F2}°");
                previousPosition = guide.changeAmount.pos;
                previousRotation = guide.changeAmount.rot;
                var parent = guide.parent && guide.nonconnect ? guide.parent : root.parent;
                var worldRotation = orientation * Quaternion.Inverse(target.rotation) * root.rotation;
                var localRotation = parent ? Quaternion.Inverse(parent.rotation) * worldRotation : worldRotation;
                moved = true;
                guide.changeAmount.rot = localRotation.eulerAngles;
                // Re-read the pivot after rotation, so the positional correction includes its lever arm.
                guide.SetWorldPos(root.position + (original - target.position));
            }
            catch (Exception ex) { if (moved) Rollback(ex.Message); else Result("定位失败 " + ex.Message); }
        }

        internal bool RetryConstrainedAnchor()
        {
            if (!moved || !SameFrame()) return false;
            try
            {
                var point = Find(actor, Anchor);
                if (!point) return false;
                var delta = original - point.position;
                float angle = Quaternion.Angle(orientation, point.rotation);
                if (delta.magnitude <= 0.0001f && angle <= 0.1f) return false;
                if (!(delta.magnitude <= error + 0.001f && angle <= angleError + 0.1f)) return false;
                var rotation = angle <= 0.1f ? Quaternion.identity : orientation * Quaternion.Inverse(point.rotation);
                int count = offsets.Shift(actor.guideObject.transformTarget, point.position, original, rotation);
                if (count == 0) return false;
                Result($"根节点校正后仍偏移 {delta.magnitude:F6}，补偿 {count} 个女性 IK 约束");
                return true;
            }
            catch (Exception ex) { Rollback(ex.Message); return false; }
        }

        internal void Verify()
        {
            if (!moved) return;
            try
            {
                if (!SameFrame()) { Rollback("时间轴或角色状态变化"); return; }
                var point = Find(actor, Anchor);
                if (!point) { Rollback("骨骼丢失"); return; }
                Residual = Vector3.Distance(point.position, original);
                float angle = Quaternion.Angle(point.rotation, orientation);
                string data = $"位置 {error:F5}→{Residual:F5} 朝向 {angleError:F2}°→{angle:F2}°";
                if (!(Residual <= 0.0001f && angle <= 0.1f))
                {
                    Rollback(data);
                    return;
                }
                Result($"已应用 误差 {Residual:F5} / {angle:F2}°");
                KKPEHeightLockPlugin.Log.LogInfo($"[双点] obj={key} {Anchor} {data}");
            }
            catch (Exception ex) { Rollback(ex.Message); }
        }
    }
}
