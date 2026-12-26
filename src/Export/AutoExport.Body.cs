using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace KKPEHeightLock
{
    public static partial class AutoExport
    {
        /// <summary>一套体型数据（角色卡或场景原角色身上的快照）。只处理 female。</summary>
        public class BodySnap
        {
            public float[] shape;
            public float softness;
            public float weight;
            public int typeBone;
            /// <summary>乳晕大小：不在 shapeValueBody 里，是 ChaFileBody 的独立字段。</summary>
            public float areola;

            /// <summary>bust 相关骨骼的 localScale（KKPE / ABMX 直接调骨头时只能靠抄缩放复刻大小）。</summary>
            public Dictionary<string, Vector3> bustBoneScale;
            /// <summary>bust 的物理组件参数（stiffness / damping / gravity …）。</summary>
            public List<DbParam> bustPhysics;

            /// <summary>乳量相关的滑块下标（4=胸サイズ，5~13 是位置/开合/角度/形状等）。</summary>
            private static readonly int[] BustIdx = { 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 };

            /// <summary>要抄的物理参数。哪个字段在这个游戏版本里不存在就自动跳过。</summary>
            private static readonly string[] DbeFields =
            {
                "m_Stiffness", "m_Damping", "m_Gravity", "m_Radius",
                "m_Weight", "m_Elasticity", "m_Inert"
            };

            public class DbParam
            {
                public string key;      // 组件定位：层级路径|类型名
                public string field;
                public float value;
            }

            private static readonly Dictionary<string, FieldInfo> _fieldCache =
                new Dictionary<string, FieldInfo>();

            private class HeightEntry
            {
                public Studio.OCIChar oci;
                public bool wantHeight;     // LockHeight 注册过：才允许每帧压回身高
                public Transform bone;
                public Vector3 scale;
                /// <summary>要每帧压回去的 bust 骨骼（KKPE/HSPE 的模块是逐帧写骨头的，写一次压不住）。</summary>
                public List<Transform> bustBones;
                public List<Vector3> bustScales;
                public BodySnap bustSource;
            }

            private static readonly List<HeightEntry> _heights = new List<HeightEntry>();

            internal static void ClearLocks() => _heights.Clear();

            public static bool IsFemale(Studio.OCIChar oci)
            {
                try { return oci != null && oci.charInfo != null && oci.sex == 1; }
                catch (Exception) { return false; }
            }

            public static BodySnap Capture(Studio.OCIChar oci)
            {
                if (!IsFemale(oci)) return null;
                try
                {
                    var b = oci.charInfo.fileBody;
                    if (b == null) return null;
                    var d = new BodySnap();
                    if (b.shapeValueBody != null) d.shape = (float[])b.shapeValueBody.Clone();
                    d.softness = b.bustSoftness;
                    d.weight = b.bustWeight;
                    d.typeBone = b.typeBone;
                    try { d.areola = b.areolaSize; } catch (Exception) { }

                    CaptureBustRelief(oci.charInfo, d);
                    return d;
                }
                catch (Exception e) { Log("读取体型失败：" + e.Message); return null; }
            }

            /// <summary>
            /// 抄「滑块之外」的胸部差异：bust 骨骼缩放 + 物理组件参数。
            /// 场景作者常直接用 KKPE 拖骨头，滑块数值一样胸也不一样，只能把骨头抄过来。
            /// 只抄缩放，不碰位置/旋转 —— 位置是骨架长度决定的，硬改会把胸从躯干上拽下来。
            /// </summary>
            private static void CaptureBustRelief(ChaControl ci, BodySnap d)
            {
                if (ci == null) return;
                try
                {
                    var root = ci.transform;
                    var ts = root.GetComponentsInChildren<Transform>(true);
                    if (ts != null)
                    {
                        d.bustBoneScale = new Dictionary<string, Vector3>();
                        for (int i = 0; i < ts.Length; i++)
                        {
                            var t = ts[i];
                            if (t == null) continue;
                            string n = t.name;
                            if (n.IndexOf("bust", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            if (!n.StartsWith("cf_", StringComparison.Ordinal)) continue;
                            if (d.bustBoneScale.ContainsKey(n)) continue;
                            d.bustBoneScale[n] = t.localScale;
                        }
                        if (d.bustBoneScale.Count == 0) d.bustBoneScale = null;
                    }

                    var mbs = root.GetComponentsInChildren<MonoBehaviour>(true);
                    if (mbs != null)
                    {
                        d.bustPhysics = new List<DbParam>();
                        for (int i = 0; i < mbs.Length; i++)
                        {
                            var mb = mbs[i];
                            if (mb == null) continue;
                            string tn = mb.GetType().Name;
                            if (tn.IndexOf("DynamicBone", StringComparison.Ordinal) < 0) continue;
                            var tr = mb.transform;
                            if (tr == null) continue;
                            // 只收胸部那一串，头发/裙子/饰品的物理不动
                            if (!IsBustPhysics(mb)) continue;

                            string key = PathOf(root, tr) + "|" + tn;
                            for (int f = 0; f < DbeFields.Length; f++)
                            {
                                var fi = FieldOf(mb.GetType(), DbeFields[f]);
                                if (fi == null || fi.FieldType != typeof(float)) continue;
                                try
                                {
                                    d.bustPhysics.Add(new DbParam
                                    {
                                        key = key,
                                        field = DbeFields[f],
                                        value = (float)fi.GetValue(mb)
                                    });
                                }
                                catch (Exception) { }
                            }
                        }
                        if (d.bustPhysics.Count == 0) d.bustPhysics = null;
                    }
                }
                catch (Exception e) { Log("[乳量] 读取骨骼/物理失败：" + e.Message); }
            }

            /// <summary>把抄来的骨骼缩放 + 物理参数写回去。必须在体型刷新之后调用。</summary>
            private static void ApplyBustRelief(ChaControl ci, BodySnap snap)
            {
                if (ci == null || snap == null) return;
                try
                {
                    var root = ci.transform;

                    if (snap.bustBoneScale != null && snap.bustBoneScale.Count > 0)
                    {
                        var ts = root.GetComponentsInChildren<Transform>(true);
                        if (ts != null)
                            for (int i = 0; i < ts.Length; i++)
                            {
                                var t = ts[i];
                                if (t == null) continue;
                                Vector3 s;
                                if (!snap.bustBoneScale.TryGetValue(t.name, out s)) continue;
                                t.localScale = s;
                            }
                    }

                    if (snap.bustPhysics != null && snap.bustPhysics.Count > 0)
                    {
                        var mbs = root.GetComponentsInChildren<MonoBehaviour>(true);
                        if (mbs != null)
                            for (int i = 0; i < mbs.Length; i++)
                            {
                                var mb = mbs[i];
                                if (mb == null) continue;
                                string tn = mb.GetType().Name;
                                if (tn.IndexOf("DynamicBone", StringComparison.Ordinal) < 0) continue;
                                var tr = mb.transform;
                                if (tr == null || !IsBustPhysics(mb)) continue;
                                string key = PathOf(root, tr) + "|" + tn;
                                for (int p = 0; p < snap.bustPhysics.Count; p++)
                                {
                                    var e = snap.bustPhysics[p];
                                    if (e.key != key) continue;
                                    var fi = FieldOf(mb.GetType(), e.field);
                                    if (fi == null) continue;
                                    try { fi.SetValue(mb, e.value); } catch (Exception) { }
                                }
                            }
                    }
                }
                catch (Exception e) { Log("[乳量] 写回骨骼/物理失败：" + e.Message); }
            }

            private static bool IsBustPhysics(MonoBehaviour mb)
            {
                var tr = mb.transform;
                if (tr != null && tr.name.IndexOf("bust", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                // 有些版本把组件挂在身体节点上，靠 m_Root 指向 cf_d_bust00
                var fi = FieldOf(mb.GetType(), "m_Root");
                if (fi == null || !typeof(Transform).IsAssignableFrom(fi.FieldType)) return false;
                try
                {
                    var r = fi.GetValue(mb) as Transform;
                    return r != null && r.name.IndexOf("bust", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                catch (Exception) { return false; }
            }

            private static readonly Dictionary<string, MethodInfo> _methodCache =
                new Dictionary<string, MethodInfo>();

            /// <summary>
            /// 乳晕大小光写 fileBody.areolaSize 不会立刻生效 —— 捏人界面是走
            /// ChaControl.ChangeSettingAreolaSize(float) 刷新的，这里照着调一次。
            /// 找不到方法就只留字段值（下次 Reload 时会应用）。
            /// </summary>
            private static void InvokeAreola(ChaControl ci, float v)
            {
                if (ci == null) return;
                try
                {
                    MethodInfo m = null;
                    var t = ci.GetType();
                    while (t != null && m == null)
                    {
                        m = MethodOf(t, "ChangeSettingAreolaSize");
                        t = t.BaseType;
                    }
                    if (m == null) return;
                    var ps = m.GetParameters();
                    if (ps.Length != 1) return;
                    object arg = ps[0].ParameterType == typeof(int) ? (object)(int)v : v;
                    m.Invoke(ci, new object[] { arg });
                }
                catch (Exception) { }
            }

            private static MethodInfo MethodOf(Type t, string name)
            {
                string k = t.FullName + "::" + name;
                MethodInfo mi;
                if (_methodCache.TryGetValue(k, out mi)) return mi;
                try
                {
                    mi = t.GetMethod(name,
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                        | BindingFlags.DeclaredOnly);
                }
                catch (Exception) { mi = null; }
                _methodCache[k] = mi;
                return mi;
            }

            private static string PathOf(Transform root, Transform t)
            {
                var sb = new System.Text.StringBuilder(t.name);
                var cur = t.parent;
                int guard = 0;
                while (cur != null && cur != root && guard++ < 32)
                {
                    sb.Insert(0, cur.name + "/");
                    cur = cur.parent;
                }
                return sb.ToString();
            }

            private static FieldInfo FieldOf(Type t, string name)
            {
                string k = t.FullName + "|" + name;
                FieldInfo fi;
                if (_fieldCache.TryGetValue(k, out fi)) return fi;
                try { fi = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); }
                catch (Exception) { fi = null; }
                _fieldCache[k] = fi;
                return fi;
            }

            /// <summary>
            /// 把体型/乳量原样恢复成快照。换装不该改变体型，所以这里不走 Compose 的
            /// 来源开关，直接按快照写回。
            /// </summary>
            public static void RestoreAll(Studio.OCIChar oci, BodySnap snap)
            {
                if (!IsFemale(oci) || snap == null || snap.shape == null) return;
                try
                {
                    var b = oci.charInfo.fileBody;
                    if (b == null) return;

                    if (b.shapeValueBody != null && b.shapeValueBody.Length == snap.shape.Length)
                        Array.Copy(snap.shape, b.shapeValueBody, snap.shape.Length);
                    else
                        b.shapeValueBody = (float[])snap.shape.Clone();

                    b.bustSoftness = snap.softness;
                    b.bustWeight = snap.weight;
                    try { b.areolaSize = snap.areola; } catch (Exception) { }

                    oci.charInfo.UpdateShapeBodyValueFromCustomInfo();
                    // SetCoordinateInfo 内部调过 UpdateBustSoftnessAndGravity()，这里再刷一次
                    try { oci.charInfo.UpdateBustSoftnessAndGravity(); } catch (Exception) { }
                    InvokeAreola(oci.charInfo, snap.areola);

                    ApplyBustRelief(oci.charInfo, snap);
                }
                catch (Exception e) { Log("恢复体型失败：" + e.Message); }
            }

            /// <summary>
            /// 按三个开关把「角色卡」和「场景原角色」的体型合成一份写回：
            /// 先拿角色卡当底 → 按需整份换成场景的 → 再按需把乳量组盖上去。
            /// </summary>
            public static void Compose(Studio.OCIChar oci, BodySnap scene, BodySnap card, ExportOptions o)
            {
                if (!IsFemale(oci)) return;
                if (scene == null || card == null || card.shape == null) return;
                try
                {
                    var b = oci.charInfo.fileBody;
                    if (b == null) return;

                    float[] merged = (float[])card.shape.Clone();
                    if (o.ShapeFromScene && scene.shape != null && scene.shape.Length == merged.Length)
                        merged = (float[])scene.shape.Clone();

                    bool bustFromScene = o.BustFromScene;

                    if (bustFromScene)
                    {
                        if (scene.shape != null)
                            for (int i = 0; i < BustIdx.Length; i++)
                            {
                                int k = BustIdx[i];
                                if (k < merged.Length && k < scene.shape.Length) merged[k] = scene.shape[k];
                            }
                    }
                    else if (o.ShapeFromScene)
                    {
                        // 体型取场景、乳量取角色卡：整份是场景的，得把那十个换回卡的
                        for (int i = 0; i < BustIdx.Length; i++)
                        {
                            int k = BustIdx[i];
                            if (k < merged.Length && k < card.shape.Length) merged[k] = card.shape[k];
                        }
                    }

                    int n = b.shapeValueBody == null ? 0 : b.shapeValueBody.Length;
                    if (n == merged.Length) Array.Copy(merged, b.shapeValueBody, n);
                    else b.shapeValueBody = (float[])merged.Clone();

                    b.typeBone = o.BoneFromScene ? scene.typeBone : card.typeBone;
                    // 物理参数同样跟体型同源（bustFromScene 上面已经算过）
                    b.bustSoftness = bustFromScene ? scene.softness : card.softness;
                    b.bustWeight = bustFromScene ? scene.weight : card.weight;
                    try { b.areolaSize = bustFromScene ? scene.areola : card.areola; } catch (Exception) { }

                    oci.charInfo.UpdateShapeBodyValueFromCustomInfo();
                    oci.charInfo.UpdateBustSoftnessAndGravity();
                    InvokeAreola(oci.charInfo, bustFromScene ? scene.areola : card.areola);

                    // 上面两步会按滑块重算骨骼缩放和物理参数，抄来的那套得放在最后写
                    if (bustFromScene) ApplyBustRelief(oci.charInfo, scene);
                    else ApplyBustRelief(oci.charInfo, card);
                }
                catch (Exception e) { Log("体型合成失败：" + e.Message); }
            }

            public static void LockHeight(Studio.OCIChar oci)
            {
                if (!IsFemale(oci)) return;
                try
                {
                    string boneName = Cfg.BoneName.Value;
                    var bone = FindBone(oci.charInfo.transform, boneName);
                    if (bone == null) { Log("找不到身高骨骼 " + boneName); return; }
                    var e = EntryOrNull(oci) ?? EntryOf(oci);
                    e.wantHeight = true;
                    e.bone = bone;
                    e.scale = bone.localScale;
                }
                catch (Exception ex) { Log("锁定身高失败：" + ex.Message); }
            }

            /// <summary>
            /// 把 bust 骨骼缩放挂进逐帧锁。snap 传 null = 解除（这张卡不抄乳量）。
            /// KKPE/HSPE 的骨骼模块每帧回写，只在 Compose 里写一次会被它盖掉。
            /// </summary>
            public static void LockBust(Studio.OCIChar oci, BodySnap snap)
            {
                if (!IsFemale(oci)) return;
                try
                {
                    var e = EntryOrNull(oci);
                    bool want = snap != null && snap.bustBoneScale != null && snap.bustBoneScale.Count > 0;
                    if (!want)
                    {
                        // 不抄乳量：只清掉旧锁，不给这张卡建条目（免得顺带把身高锁也开了）
                        if (e != null) { e.bustBones = null; e.bustScales = null; e.bustSource = null; }
                        return;
                    }

                    var ts = oci.charInfo.transform.GetComponentsInChildren<Transform>(true);
                    if (ts == null) return;
                    var bones = new List<Transform>();
                    var scales = new List<Vector3>();
                    for (int i = 0; i < ts.Length; i++)
                    {
                        var t = ts[i];
                        if (t == null) continue;
                        Vector3 s;
                        if (!snap.bustBoneScale.TryGetValue(t.name, out s)) continue;
                        bones.Add(t);
                        scales.Add(s);
                    }
                    if (bones.Count == 0) return;
                    if (e == null) e = EntryOf(oci);
                    e.bustBones = bones;
                    e.bustScales = scales;
                    e.bustSource = snap;
                }
                catch (Exception ex) { Log("锁定乳量骨骼失败：" + ex.Message); }
            }

            private static HeightEntry EntryOrNull(Studio.OCIChar oci)
            {
                for (int i = 0; i < _heights.Count; i++)
                    if (_heights[i].oci == oci) return _heights[i];
                return null;
            }

            private static HeightEntry EntryOf(Studio.OCIChar oci)
            {
                var e = EntryOrNull(oci);
                if (e != null) return e;
                e = new HeightEntry { oci = oci };
                _heights.Add(e);
                return e;
            }

            // Pushup 在上衣/内衣显隐时会重写滑块与物理参数。
            // 只修正被覆盖的值，避免角色卡的骨骼位置和场景卡的缩放不匹配。
            private static void SyncLockedBust(ChaControl ci, BodySnap source)
            {
                var body = ci.fileBody;
                if (body == null || body.shapeValueBody == null || source?.shape == null) return;
                foreach (int k in BustIdx)
                {
                    if (k >= body.shapeValueBody.Length || k >= source.shape.Length) continue;
                    float value = source.shape[k];
                    if (Mathf.Approximately(body.shapeValueBody[k], value)) continue;
                    body.shapeValueBody[k] = value;
                    ci.SetShapeBodyValue(k, value);
                }
                if (!Mathf.Approximately(body.bustSoftness, source.softness))
                    ci.ChangeBustSoftness(source.softness);
                if (!Mathf.Approximately(body.bustWeight, source.weight))
                    ci.ChangeBustGravity(source.weight);
            }

            /// <summary>每帧压回身高（在动画之后、VideoExport 截帧之前）。</summary>
            public static void TickHeight()
            {
                for (int i = _heights.Count - 1; i >= 0; i--)
                {
                    var e = _heights[i];
                    if (e.oci == null || e.oci.charInfo == null) { _heights.RemoveAt(i); continue; }

                    if (e.bustSource != null)
                    {
                        SyncLockedBust(e.oci.charInfo, e.bustSource);
                        if (e.bustBones == null) LockBust(e.oci, e.bustSource);
                    }
                    if (e.bustBones != null)
                        for (int b = 0; b < e.bustBones.Count; b++)
                        {
                            var tb = e.bustBones[b];
                            if (tb == null) { e.bustBones = null; break; }
                            tb.localScale = e.bustScales[b];
                        }

                    if (!e.wantHeight) continue;
                    if (e.bone == null)
                    {
                        e.bone = FindBone(e.oci.charInfo.transform, Cfg.BoneName.Value);
                        if (e.bone == null) continue;
                    }
                    e.bone.localScale = e.scale;
                }
            }

            private static Transform FindBone(Transform parent, string name)
            {
                if (parent == null) return null;
                if (parent.name == name) return parent;
                for (int i = 0; i < parent.childCount; i++)
                {
                    var r = FindBone(parent.GetChild(i), name);
                    if (r != null) return r;
                }
                return null;
            }
        }
    }
}
