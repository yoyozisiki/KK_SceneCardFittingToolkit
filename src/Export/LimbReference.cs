using System;
using System.Collections;
using System.IO;
using Studio;
using UnityEngine;

namespace KKPEHeightLock
{
    // Capture the original targets, never the segment lengths of the source character.
    internal sealed class LimbReference
    {
        private const int Rate=30, Limbs=4, JointTurns=Limbs*3, TurnStride=JointTurns+2*5;
        private readonly OCIChar actor;
        private readonly int frames;
        private readonly Vector3[] goals, poles;
        private readonly Quaternion[] rotations, turns;
        private readonly Transform[][] skin;
        internal static Transform[] ArmSkin(Transform upper,Transform fore,int side)
        {
            string suffix=side==0 ? "_L" : "_R";
            return new[]{upper.Find("cf_d_arm01"+suffix),upper.Find("cf_d_arm02"+suffix),upper.Find("cf_d_arm03"+suffix),
                fore.Find("cf_d_forearm02"+suffix),fore.Find("cf_d_wrist"+suffix)};
        }
        private readonly Vector3[] positions;
        private Transform[] hips;
        private readonly Quaternion[] raw=new Quaternion[3], applied=new Quaternion[3];
        private readonly Vector3[] before=new Vector3[2], after=new Vector3[2];
        private bool drawn;

        private LimbReference(OCIChar actor,Transform[] hips)
        {
            this.actor=actor;
            this.hips=hips;
            frames=Mathf.CeilToInt(ScenePlayerModule.TimelineDuration*Rate);
            goals=new Vector3[checked(frames*Limbs)];
            poles=new Vector3[goals.Length];
            var r=actor.finalIK.references;
            skin=new[]{ArmSkin(r.leftUpperArm,r.leftForearm,0),ArmSkin(r.rightUpperArm,r.rightForearm,1)};
            turns=new Quaternion[frames*TurnStride];
            if (hips==null) return;
            rotations=new Quaternion[frames*3];
            positions=new Vector3[frames*2];
        }

        internal static LimbReference Create(OCIChar actor)
        {
            try
            {
                if (!actor.charInfo || !actor.finalIK) return null;
                Transform[] hips=null;
                foreach (var track in global::Timeline.Timeline.GetAllInterpolables(false))
                {
                    if (track.oci!=actor || track.id!="boneScale" || !track.enabled || track.keyframes.Count<2) continue;
                    var p=track.parameter;
                    var bone=p as Transform ?? p?.GetType().GetField("value")?.GetValue(p) as Transform;
                    if (!bone || (bone.name!="cf_d_siri01_L" && bone.name!="cf_d_siri01_R")) continue;
                    hips=HipBones(actor);
                    break;
                }
                if (hips==null && !new NativeIkInputs(actor.charInfo.transform).HasPinnedEnds()) return null;
                return new LimbReference(actor,hips);
            }
            catch(Exception e) { AutoExport.Log("[四肢] 读取约束失败 "+e.Message); return null; }
        }

        private static Transform[] HipBones(OCIChar actor)
        {
            var waist=actor.finalIK.references.leftThigh?.parent;
            if (!waist) return null;
            var bones=new[]{waist.Find("cf_s_waist02"),waist.Find("cf_d_siri_L"),waist.Find("cf_d_siri_R"),
                waist.Find("cf_d_siri_L/cf_d_siri01_L/cf_j_siri_L"),waist.Find("cf_d_siri_R/cf_d_siri01_R/cf_j_siri_R")};
            return Array.Exists(bones,t=>!t) ? null : bones;
        }

        internal void BindHips()
        {
            if (rotations!=null) hips=HipBones(actor);
        }

        private void Sample(int frame)
        {
            var r=actor.finalIK.references;
            void Record(int index, Transform start, Transform mid, Transform end)
            {
                int k=frame*Limbs+index;
                goals[k]=end.position;
                int p=frame*TurnStride+index*3;
                turns[p]=start.rotation;
                turns[p+1]=mid.rotation;
                turns[p+2]=end.rotation;
                if (index<2)
                    for(int i=0;i<skin[index].Length;i++)
                        turns[frame*TurnStride+JointTurns+index*5+i]=skin[index][i] ? skin[index][i].localRotation : Quaternion.identity;
                poles[k]=Vector3.ProjectOnPlane(mid.position-start.position,end.position-start.position).normalized;
            }
            Record(0,r.leftUpperArm,r.leftForearm,r.leftHand);
            Record(1,r.rightUpperArm,r.rightForearm,r.rightHand);
            Record(2,r.leftThigh,r.leftCalf,r.leftFoot);
            Record(3,r.rightThigh,r.rightCalf,r.rightFoot);
            if (hips==null) return;
            for(int i=0;i<3;i++) rotations[frame*3+i]=hips[i].localRotation;
            for(int i=0;i<2;i++) positions[frame*2+i]=hips[i+3].localPosition;
        }

        private float Cursor => Mathf.Clamp(ScenePlayerModule.TimelineTime*Rate,0,frames-1);

        internal Quaternion Turn(int limb,int bone)
        {
            float time=Cursor;
            int f=(int)time, k=f*TurnStride+(bone<3 ? limb*3+bone : JointTurns+limb*5+bone-3);
            return f==frames-1 ? turns[k] : Quaternion.Slerp(turns[k],turns[k+TurnStride],time-f);
        }

        internal void Target(int index,out Vector3 goal,out Vector3 pole)
        {
            float time=Cursor;
            int f=(int)time,a=f*Limbs+index,b=Math.Min(f+1,frames-1)*Limbs+index;
            goal=Vector3.Lerp(goals[a],goals[b],time-f);
            pole=Vector3.Lerp(poles[a],poles[b],time-f);
        }

        // Waist and buttock bones share vertices. Leave scale tracks and leg joints untouched.
        internal void DrawHips()
        {
            if (drawn || hips==null || Array.Exists(hips,t=>!t)) return;
            float time=Cursor;
            int f=(int)time,g=Math.Min(f+1,frames-1);
            for(int i=0;i<3;i++)
            {
                raw[i]=hips[i].localRotation;
                hips[i].localRotation=applied[i]=Quaternion.Slerp(rotations[f*3+i],rotations[g*3+i],time-f);
            }
            for(int i=0;i<2;i++)
            {
                before[i]=hips[i+3].localPosition;
                hips[i+3].localPosition=after[i]=Vector3.Lerp(positions[f*2+i],positions[g*2+i],time-f);
            }
            drawn=true;
        }

        internal void Restore()
        {
            if (!drawn) return;
            drawn=false;
            for(int i=0;i<3;i++)
                if(hips[i] && Quaternion.Angle(hips[i].localRotation,applied[i])<0.1f) hips[i].localRotation=raw[i];
            for(int i=0;i<2;i++)
                if(hips[i+3] && hips[i+3].localPosition==after[i]) hips[i+3].localPosition=before[i];
        }

        private static string CachePath(string scene,LimbReference[] clips)
        {
            using(var stream=File.OpenRead(scene))
            using(var hash=System.Security.Cryptography.SHA256.Create())
                return Path.Combine(BepInEx.Paths.GameRootPath,"UserData","SceneCardFittingToolkit",
                    "targets-v3-"+BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","")+"-"+
                    string.Join("-",Array.ConvertAll(clips,c=>c.actor.oiCharInfo.dicKey.ToString()))+".bin");
        }

        private static Vector3 ReadVector(BinaryReader r) => new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
        private static void Write(BinaryWriter w,Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        private static bool Read(string path,LimbReference[] clips)
        {
            if(!File.Exists(path)) return false;
            using(var r=new BinaryReader(File.OpenRead(path)))
            {
                foreach(var clip in clips)
                {
                    if(r.ReadInt32()!=clip.frames || r.ReadBoolean()!=(clip.hips!=null)) return false;
                    for(int i=0;i<clip.goals.Length;i++)
                    {
                        clip.goals[i]=ReadVector(r);
                        clip.poles[i]=ReadVector(r);
                        if(!(clip.goals[i].sqrMagnitude<float.PositiveInfinity && clip.poles[i].sqrMagnitude<1.01f)) return false;
                    }
                    bool ReadTurns(Quaternion[] values)
                    {
                        for(int i=0;i<values.Length;i++)
                        {
                            var q=new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                            if(!(Mathf.Abs(1f-Quaternion.Dot(q,q))<0.001f)) return false;
                            values[i]=q;
                        }
                        return true;
                    }
                    if(!ReadTurns(clip.turns)) return false;
                    if(clip.hips==null) continue;
                    if(!ReadTurns(clip.rotations)) return false;
                    for(int i=0;i<clip.positions.Length;i++)
                    {
                        clip.positions[i]=ReadVector(r);
                        if(!(clip.positions[i].sqrMagnitude<1f)) return false;
                    }
                }
                return r.BaseStream.Position==r.BaseStream.Length;
            }
        }

        internal static IEnumerator Prepare(string scene,LimbReference[] clips)
        {
            string path=null;
            bool hit=false;
            try { path=CachePath(scene,clips); hit=Read(path,clips); }
            catch(Exception ex) { AutoExport.Log("[四肢] 读取缓存失败 "+ex.Message); }
            if(hit) { AutoExport.Log("[四肢] 已加载原卡末端缓存"); yield break; }
            AutoExport.Log("[四肢] 采样原卡手脚末端");
            try
            {
                for(int f=0;f<clips[0].frames;f++)
                {
                    if(AutoExport.CancelRequested) yield break;
                    ScenePlayerModule.TimelineSeek(f/(float)Rate);
                    yield return new WaitForEndOfFrame();
                    foreach(var clip in clips) clip.Sample(f);
                }
            }
            finally { ScenePlayerModule.TimelineSeek(0f); }
            for(int i=0;i<10;i++) yield return null;
            if(path==null) yield break;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(var w=new BinaryWriter(File.Create(path)))
                    foreach(var clip in clips)
                    {
                        w.Write(clip.frames); w.Write(clip.hips!=null);
                        for(int i=0;i<clip.goals.Length;i++) { Write(w,clip.goals[i]); Write(w,clip.poles[i]); }
                        void WriteTurns(Quaternion[] values)
                        {
                            foreach(var q in values) { w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w); }
                        }
                        WriteTurns(clip.turns);
                        if(clip.hips==null) continue;
                        WriteTurns(clip.rotations);
                        foreach(var v in clip.positions) Write(w,v);
                    }
            }
            catch(Exception ex) { AutoExport.Log("[四肢] 写入缓存失败 "+ex.Message); }
        }
    }
}
