using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 摘掉「衣服部件动骨」上引用的**外部**碰撞体（场景里独立摆放的
    /// `[J694] Dynamic Bone Collider` 这类道具）。
    ///
    /// 与「禁动骨」的区别：
    ///   · 动骨组件保持 enabled，粒子照常受重力/风/运动摆动 —— 不会冻结在绑定姿势，
    ///     所以衣服和身体不会穿模；
    ///   · 只把 colliders 列表里不属于该角色的那一项摘掉 —— 碰撞器再也拉不到衣服骨骼；
    ///   · 角色自己的碰撞体（挂在身体/胸/臀上的）原样保留，衣服照旧被身体挡住；
    ///   · 只碰 `objClothes` 子树，male、头发、饰品一条都不动。
    ///
    /// 摘掉后按动骨版本重建粒子（Ver01 `SetupParticles` / Ver02 `InitLocalPosition`，
    /// 再统一 `ResetParticlesPosition`），让衣服回到与 body 贴合的初始姿态。
    /// </summary>
    internal static class ClothColliderDetach
    {
        private const BindingFlags Inst =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        /// <summary>对多个角色执行，返回摘掉的绑定总数。</summary>
        internal static int DetachAll(List<ChaControl> chars)
        {
            int total = 0, bones = 0;
            if (chars != null)
            {
                for (int i = 0; i < chars.Count; i++)
                {
                    int b;
                    total += Detach(chars[i], out b);
                    bones += b;
                }
            }

            if (bones == 0)
            {
                KKPEHeightLockPlugin.Log.LogMessage("[碰撞体] 衣服上没有可处理的动骨（跳过外部碰撞体摘除）");
            }
            else if (total == 0)
            {
                KKPEHeightLockPlugin.Log.LogMessage("[碰撞体] 衣服动骨 " + bones
                    + " 个，未发现外部碰撞体绑定（无吸附可断，动骨保持原样）");
            }
            else
            {
                KKPEHeightLockPlugin.Log.LogMessage("[碰撞体] 衣服动骨已摘除 " + total
                    + " 处外部碰撞体绑定（扫了 " + bones
                    + " 个衣服动骨；动骨保持启用，角色自身碰撞体保留）");
            }
            return total;
        }

        /// <summary>处理一个角色，返回摘掉的绑定数。</summary>
        internal static int Detach(ChaControl ci, out int boneCount)
        {
            boneCount = 0;
            if (ci == null) return 0;

            var roots = CollectClothRoots(ci);
            if (roots.Count == 0) return 0;

            int removed = 0;
            for (int r = 0; r < roots.Count; r++)
            {
                var go = roots[r];
                if (go == null) continue;

                var comps = go.GetComponentsInChildren<Behaviour>(true);
                if (comps == null) continue;
                for (int i = 0; i < comps.Length; i++)
                {
                    var db = comps[i];
                    if (db == null) continue;
                    string tn = db.GetType().Name;
                    if (tn.IndexOf("DynamicBone", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (tn.IndexOf("Collider", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    boneCount++;
                    removed += StripExternal(db, ci.transform);
                }
            }
            return removed;
        }

        /// <summary>衣服根节点：优先 objClothes，取不到时按 Body* 子节点兜底。</summary>
        private static List<GameObject> CollectClothRoots(ChaControl ci)
        {
            var list = new List<GameObject>();
            try
            {
                var arr = ci.objClothes;
                if (arr != null)
                {
                    foreach (var go in arr)
                        if (go != null && !list.Contains(go)) list.Add(go);
                }
            }
            catch (Exception) { }
            if (list.Count > 0) return list;

            // objClothes 为 null 时按层级找：角色根下直接挂 BodyTop / BodyBot / BodyBra ...
            try
            {
                var ts = ci.GetComponentsInChildren<Transform>(true);
                if (ts != null)
                    for (int i = 0; i < ts.Length; i++)
                    {
                        var t = ts[i];
                        if (t == null || t == ci.transform) continue;
                        string n = t.name;
                        if (!n.StartsWith("Body", StringComparison.Ordinal)) continue;
                        if (n == "Body" || n == "BodyBase") continue;
                        if (!list.Contains(t.gameObject)) list.Add(t.gameObject);
                    }
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>从单个动骨的 colliders 列表里摘掉不属于该角色的项；有改动才重建粒子。</summary>
        private static int StripExternal(Behaviour db, Transform charRoot)
        {
            FieldInfo field = FindColliderList(db.GetType());
            if (field == null) return 0;

            IList list;
            try { list = field.GetValue(db) as IList; }
            catch (Exception) { return 0; }
            if (list == null) return 0;

            int removed = 0;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                object item;
                try { item = list[i]; }
                catch (Exception) { continue; }

                var comp = item as Component;   // Unity 里已销毁的对象 as 后为 null
                bool external = comp == null || comp.transform == null
                    || !comp.transform.IsChildOf(charRoot);
                if (!external) continue;

                try { list.RemoveAt(i); removed++; }
                catch (Exception) { }
            }

            if (removed > 0) Rebuild(db);
            return removed;
        }

        private static readonly Dictionary<Type, FieldInfo> _listFieldCache =
            new Dictionary<Type, FieldInfo>();

        /// <summary>
        /// 找 colliders 列表字段：不写死名字，凡是 `List&lt;*DynamicBoneCollider*&gt;` 就算。
        /// Ver01 的 `m_Colliders` 与 Ver02 的 `Colliders` 都能命中，mod 自带的变体也行。
        /// </summary>
        private static FieldInfo FindColliderList(Type t)
        {
            if (t == null) return null;
            lock (_listFieldCache)
            {
                FieldInfo cached;
                if (_listFieldCache.TryGetValue(t, out cached)) return cached;
            }

            FieldInfo found = null;
            var fs = t.GetFields(Inst);
            for (int i = 0; i < fs.Length; i++)
            {
                var f = fs[i];
                if (!f.FieldType.IsGenericType) continue;
                if (f.FieldType.GetGenericTypeDefinition() != typeof(List<>)) continue;
                var arg = f.FieldType.GetGenericArguments();
                if (arg.Length != 1 || arg[0] == null) continue;
                if (arg[0].Name.IndexOf("DynamicBoneCollider", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                found = f;
                break;
            }

            lock (_listFieldCache) { _listFieldCache[t] = found; }
            return found;
        }

        /// <summary>按动骨版本重建粒子，让衣服回到与身体贴合的初始姿态。</summary>
        private static void Rebuild(Behaviour db)
        {
            Invoke(db, "SetupParticles");        // Ver01：重建骨骼/粒子数组
            Invoke(db, "InitLocalPosition");     // Ver02：回到绑定局部位置
            Invoke(db, "ResetParticlesPosition");// 两个版本都有：粒子复位到初始
        }

        private static void Invoke(object o, string name)
        {
            try
            {
                var m = o.GetType().GetMethod(name, Inst);
                if (m == null) return;
                if (m.GetParameters().Length != 0) return;
                m.Invoke(o, null);
            }
            catch (Exception) { }
        }
    }
}
