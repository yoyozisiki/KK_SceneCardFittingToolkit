using System;
using System.Collections;
using System.IO;
using Studio;
using UnityEngine;

namespace KKPEHeightLock
{
    // The two linked rigs in 021 lose their limb axes on ChangeChara.
    // Capture both in the same pass, relative to their own character roots.
    internal sealed class LimbReference
    {
        private const int Rate=30, Frames=964, FirstArmHelper=18;
        private readonly OCIChar actor;
        private Transform[] bones;
        private Vector3[] offsets, rawPos, drawPos;
        private Quaternion[] turns, rawRot, drawRot;
        private bool drawn;
        internal bool ArmsOnly { get; set; }

        // Standalone arm correction leaves thigh, calf, foot and toe transforms untouched.
        private bool Skip(int i) => ArmsOnly && ((i>=6 && i<12) || (i>=16 && i<FirstArmHelper));
        internal LimbReference(OCIChar c) { actor=c; }

        private static Transform[] ArmHelpers(Transform arm, Transform fore, string side)
        {
            return new[]{arm.Find("cf_d_arm01"+side),arm.Find("cf_d_arm02"+side),arm.Find("cf_d_arm03"+side),
                arm.parent.Find("cf_d_shoulder02"+side),fore.Find("cf_s_elbo"+side),
                fore.Find("cf_s_forearm01"+side+"/cf_s_elboback"+side),
                fore.Find("cf_d_wrist"+side+"/cf_s_wrist"+side+"/cf_d_hand"+side)};
        }

        internal bool Bind()
        {
            var r=actor.finalIK.references;
            bones=new[]{r.leftUpperArm,r.leftForearm,r.leftHand,r.rightUpperArm,r.rightForearm,r.rightHand,
                r.leftThigh,r.leftCalf,r.leftFoot,r.rightThigh,r.rightCalf,r.rightFoot,
                r.leftForearm?.Find("cf_d_wrist_L"),r.leftForearm?.Find("cf_d_forearm02_L"),
                r.rightForearm?.Find("cf_d_wrist_R"),r.rightForearm?.Find("cf_d_forearm02_R"),
                r.leftFoot?.Find("cf_j_foot_L"),r.rightFoot?.Find("cf_j_foot_R")};
            // Both actors need the elbow and twist helpers from their own pre-swap pose.
            // Rebind after ChangeChara without discarding the sampled transforms.
            if(r.leftUpperArm && r.leftForearm && r.rightUpperArm && r.rightForearm)
            {
                var left=ArmHelpers(r.leftUpperArm,r.leftForearm,"_L");
                var right=ArmHelpers(r.rightUpperArm,r.rightForearm,"_R");
                Array.Resize(ref bones,FirstArmHelper+left.Length+right.Length);
                left.CopyTo(bones,FirstArmHelper);
                right.CopyTo(bones,FirstArmHelper+left.Length);
            }
            // Optional skin helpers may disappear with a replacement body. Keep the
            // sampled core chains usable even if a helper is unavailable on the target.
            for(int i=0;i<bones.Length;i++)
                if(!bones[i] || !bones[i].IsChildOf(actor.charInfo.transform))
                {
                    if(turns==null || i<12) return false;
                    bones[i]=null;
                }
            int n=bones.Length;
            if(turns!=null) return turns.Length==Frames*n;
            offsets=new Vector3[Frames*n]; rawPos=new Vector3[n]; drawPos=new Vector3[n];
            turns=new Quaternion[Frames*n]; rawRot=new Quaternion[n]; drawRot=new Quaternion[n];
            return true;
        }

        private void Sample(int frame)
        {
            var root=actor.charInfo.transform;
            var inv=Quaternion.Inverse(root.rotation);
            for(int i=0;i<bones.Length;i++)
            {
                int k=frame*bones.Length+i;
                var t=bones[i];
                turns[k]=i<12 ? inv*t.rotation : t.localRotation;
                if(i<12 && i%3!=0) offsets[k]=root.InverseTransformVector(t.position-bones[i-1].position);
                if(i>=FirstArmHelper) offsets[k]=t.localPosition;
            }
        }

        internal void Draw()
        {
            if(drawn) return;
            for(int i=0;i<12;i++)
                if(!bones[i] && !Bind()) return;
            float sample=Mathf.Clamp(ScenePlayerModule.TimelineTime*Rate,0,Frames-1);
            int first=(int)sample, next=Math.Min(first+1,Frames-1);
            float blend=sample-first;
            var root=actor.charInfo.transform;
            for(int i=0;i<bones.Length;i++)
            {
                if(Skip(i) || !bones[i]) continue;
                int a=first*bones.Length+i,b=next*bones.Length+i;
                var t=bones[i];
                rawPos[i]=t.localPosition; rawRot[i]=t.localRotation;
                var turn=Quaternion.Slerp(turns[a],turns[b],blend);
                // Keep the replacement's shoulder and hip anchors. Reconstruct each
                // segment in parent order so ankle and wrist angles follow the source.
                if(i<12)
                {
                    if(i%3!=0) t.position=bones[i-1].position+root.TransformVector(Vector3.Lerp(offsets[a],offsets[b],blend));
                    t.rotation=root.rotation*turn;
                }
                else
                {
                    if(i>=FirstArmHelper) t.localPosition=Vector3.Lerp(offsets[a],offsets[b],blend);
                    t.localRotation=turn;
                }
                drawPos[i]=t.localPosition; drawRot[i]=t.localRotation;
            }
            drawn=true;
        }

        internal void Restore()
        {
            if(!drawn) return;
            drawn=false;
            for(int i=0;i<bones.Length;i++)
            {
                var t=bones[i];
                if(Skip(i) || !t) continue;
                if(t.localPosition==drawPos[i]) t.localPosition=rawPos[i];
                if(Quaternion.Angle(t.localRotation,drawRot[i])<0.1f) t.localRotation=rawRot[i];
            }
        }

        private static string CachePath(string scene)
        {
            using(var stream=File.OpenRead(scene))
            using(var hash=System.Security.Cryptography.SHA256.Create())
                return Path.Combine(BepInEx.Paths.GameRootPath,"UserData","SceneCardFittingToolkit",
                    "limbs-v4-"+BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","")+".bin");
        }

        private static bool Read(string path,LimbReference[] pair)
        {
            if(!File.Exists(path)) return false;
            using(var r=new BinaryReader(File.OpenRead(path)))
            {
                long size=0;
                foreach(var clip in pair) size+=clip.turns.Length*28L;
                if(r.BaseStream.Length!=size) return false;
                foreach(var clip in pair)
                    for(int k=0;k<clip.turns.Length;k++)
                    {
                        var v=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                        var q=new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                        if(!(v.sqrMagnitude<4f && Mathf.Abs(1f-Quaternion.Dot(q,q))<0.001f)) return false;
                        clip.offsets[k]=v; clip.turns[k]=q;
                    }
            }
            return true;
        }

        internal static IEnumerator Prepare(string scene,LimbReference[] pair)
        {
            string path=null;
            bool hit=false;
            try { path=CachePath(scene); hit=Read(path,pair); }
            catch(Exception ex) { AutoExport.Log("[四肢] 读取缓存失败 "+ex.Message); }
            if(hit) { AutoExport.Log("[四肢] 已加载原卡双人动作缓存"); yield break; }
            AutoExport.Log("[四肢] 首次采样原卡双人动作");
            try
            {
                for(int f=0;f<Frames;f++)
                {
                    if(AutoExport.CancelRequested) yield break;
                    ScenePlayerModule.TimelineSeek(f/(float)Rate);
                    yield return new WaitForEndOfFrame();
                    foreach(var clip in pair) clip.Sample(f);
                }
            }
            finally { ScenePlayerModule.TimelineSeek(0f); }
            for(int i=0;i<10;i++) yield return null;
            if(path==null) yield break;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(var w=new BinaryWriter(File.Create(path)))
                    foreach(var clip in pair)
                        for(int k=0;k<clip.turns.Length;k++)
                        {
                            var v=clip.offsets[k]; var q=clip.turns[k];
                            w.Write(v.x); w.Write(v.y); w.Write(v.z);
                            w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w);
                        }
            }
            catch(Exception ex) { AutoExport.Log("[四肢] 写入缓存失败 "+ex.Message); }
        }
    }
}
