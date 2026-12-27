using System;
using System.Linq;
using UnityEngine;

namespace KKPEHeightLock
{
    // 时间轴先写入 FK 和缩放，BP 再更新骨链。只在渲染前调整附着特效。
    [DefaultExecutionOrder(30000)]
    internal sealed class JuiceFollower : MonoBehaviour
    {
        internal Func<bool> Pending;
        private int revision, attempts;
        private Transform[] body, fx;
        private readonly Vector3[] positions = new Vector3[6], applied = new Vector3[6], targets = new Vector3[6];
        private readonly Quaternion[] rotations = new Quaternion[6], turned = new Quaternion[6];
        private readonly float[] lengths = new float[9], offsets = new float[6];
        private bool moved;

        internal static JuiceFollower Attach(Component owner)
        {
            var follower = owner.GetComponent<JuiceFollower>() ?? owner.gameObject.AddComponent<JuiceFollower>();
            follower.revision = SceneSaver.Revision;
            var bones = owner.GetComponentsInChildren<Transform>(true);
            var item = bones.FirstOrDefault(t => t.name == "46" && t.parent && t.parent.name == "a_n_dan" &&
                t.Find("CumBase_15153/hip/pelvis/Gen1"));
            if (!item) return follower;
            var chain = item.GetComponentsInChildren<Transform>(true);
            follower.fx = Enumerable.Range(1, 6).Select(i => chain.FirstOrDefault(t => t.name == "Gen" + i)).ToArray();
            follower.body = Enumerable.Range(101, 9).Select(i => bones.FirstOrDefault(t =>
                t.name == "cm_J_dan" + (i == 109 ? 119 : i) + "_00")).ToArray();
            return follower;
        }

        private void Restore()
        {
            if (!moved) return;
            for (int i = 0; i < 6; i++)
            {
                if (!fx[i]) continue;
                if (fx[i].localPosition == applied[i]) fx[i].localPosition = positions[i];
                if (fx[i].localRotation == turned[i]) fx[i].localRotation = rotations[i];
            }
            moved = false;
        }

        private void Update() => Restore();
        private void OnDisable() => Restore();

        private void LateUpdate()
        {
            if (revision != SceneSaver.Revision) { enabled = false; return; }
            if (Pending != null)
            {
                try { if (Pending() || ++attempts >= 30) Pending = null; }
                catch (Exception e) { Pending = null; KKPEHeightLockPlugin.Log.LogWarning("[BP] 延迟定位失败 " + e.Message); }
            }
            if (fx == null || !fx[0] || !fx[0].gameObject.activeInHierarchy) return;
            for (int i = 0; i < body.Length; i++)
            {
                if (!body[i]) return;
                if (i > 0) lengths[i] = lengths[i - 1] + Vector3.Distance(body[i].position, body[i-1].position);
            }
            for (int i = 0; i < 6; i++)
            {
                if (!fx[i]) return;
                positions[i] = fx[i].localPosition;
                rotations[i] = fx[i].localRotation;
                if (i > 0) offsets[i] = offsets[i-1] + Vector3.Distance(fx[i-1].position, fx[i].position);
            }
            if (lengths[8] < 0.001f || offsets[5] < 0.001f) return;
            // 保持特效各段长度比例，从末端沿 BP 曲线向根部回溯。
            float scale = Mathf.Min(1f, lengths[8] / offsets[5]);
            int j = 1;
            for (int i = 0; i < 6; i++)
            {
                float d = lengths[8] - (offsets[5] - offsets[i]) * scale;
                while (j < 8 && lengths[j] < d) j++;
                targets[i] = Vector3.Lerp(body[j-1].position, body[j].position,
                    Mathf.InverseLerp(lengths[j-1], lengths[j], d));
            }
            for (int i = 0; i < 6; i++)
            {
                fx[i].position = targets[i];
                if (i < 5)
                    fx[i].rotation = Quaternion.FromToRotation(fx[i+1].position - fx[i].position,
                        targets[i+1] - targets[i]) * fx[i].rotation;
                applied[i] = fx[i].localPosition;
                turned[i] = fx[i].localRotation;
            }
            moved = true;
        }
    }
}
