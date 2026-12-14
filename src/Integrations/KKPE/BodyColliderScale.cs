using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 放大「角色自身」碰撞体（骨盆 / 大腿 / 小腿）的半径，让裙摆被推出去而不是插进腿里。
    ///
    /// 为什么需要：原生碰撞体是按默认体型配的。换卡改粗了腿、或裙子下摆比作者做的更长，
    /// 碰撞半径就盖不住，腿一动裙骨直接穿进去。放大半径是最直接的一招。
    ///
    /// 只改 radius：height / center / bound 一律不动，所以不会把裙子顶到半空。
    /// 以「第一次见到的半径」为基准乘系数 —— 同一张卡反复处理也不会越乘越大，
    /// 系数改回 1.0 就还原。
    /// </summary>
    internal static class BodyColliderScale
    {
        private const BindingFlags Inst =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        /// <summary>骨骼关键字默认值：骨盆 + 大腿 + 小腿。</summary>
        internal const string DefaultBones = "kosi,thigh,leg";

        /// <summary>半径上限（米）。纯粹是防手滑把系数填成 3 又把小碰撞体放成球。</summary>
        private const float MaxRadius = 0.5f;

        /// <summary>同一组件的原始半径。组件被销毁时条目自动消失。</summary>
        private static readonly ConditionalWeakTable<Component, FloatBox> _base =
            new ConditionalWeakTable<Component, FloatBox>();

        private sealed class FloatBox { public float Value; }

        private static readonly Dictionary<Type, FieldInfo> _radiusField =
            new Dictionary<Type, FieldInfo>();

        /// <summary>对多个角色执行，返回改动的碰撞体个数。</summary>
        internal static int ApplyAll(List<ChaControl> chars, float factor, string boneFilter)
        {
            if (factor <= 1.0001f) return 0;      // 1.0 = 不处理

            string[] keys = ParseKeys(boneFilter);
            if (keys.Length == 0) keys = ParseKeys(DefaultBones);

            int total = 0, scanned = 0, matched = 0;
            if (chars != null)
            {
                for (int i = 0; i < chars.Count; i++)
                    total += Apply(chars[i], factor, keys, ref scanned, ref matched);
            }

            if (total > 0)
            {
                KKPEHeightLockPlugin.Log.LogMessage("[穿模] 碰撞体半径 ×" + factor.ToString("0.##")
                    + "：改了 " + total + " 个（匹配骨骼 " + string.Join("+", keys)
                    + "；共扫到 " + scanned + " 个碰撞体）");
            }
            else if (matched == 0)
            {
                KKPEHeightLockPlugin.Log.LogMessage("[穿模] 没找到挂在 " + string.Join("+", keys)
                    + " 上的碰撞体（扫了 " + scanned + " 个），腿/骨盆碰撞体放大没生效");
            }
            else
            {
                KKPEHeightLockPlugin.Log.LogMessage("[穿模] 骨骼关键字匹配到 " + matched
                    + " 个碰撞体，但半径没能改写（字段名对不上，已跳过）");
            }
            return total;
        }

        /// <summary>处理一个角色，返回改动的碰撞体个数。</summary>
        internal static int Apply(ChaControl ci, float factor, string[] keys)
        {
            int scanned = 0, matched = 0;
            return Apply(ci, factor, keys, ref scanned, ref matched);
        }

        private static int Apply(ChaControl ci, float factor, string[] keys,
            ref int scanned, ref int matched)
        {
            if (ci == null) return 0;

            Behaviour[] comps;
            try { comps = ci.GetComponentsInChildren<Behaviour>(true); }
            catch (Exception) { return 0; }
            if (comps == null) return 0;

            int changed = 0;
            for (int i = 0; i < comps.Length; i++)
            {
                var comp = comps[i];
                if (comp == null) continue;

                string tn = comp.GetType().Name;
                if (tn.IndexOf("DynamicBoneCollider", StringComparison.OrdinalIgnoreCase) < 0) continue;

                FieldInfo f = FindRadiusField(comp.GetType());
                if (f == null) continue;
                scanned++;

                if (!BoneMatches(comp.transform, keys)) continue;
                matched++;

                float cur;
                try { cur = (float)f.GetValue(comp); }
                catch (Exception) { continue; }
                if (cur <= 0.0001f) continue;

                FloatBox box;
                if (!_base.TryGetValue(comp, out box))
                {
                    box = new FloatBox { Value = cur };
                    _base.Add(comp, box);
                }

                float target = box.Value * factor;
                if (target > MaxRadius) target = MaxRadius;
                if (Mathf.Abs(target - cur) < 0.0001f) continue;

                try { f.SetValue(comp, target); changed++; }
                catch (Exception) { }
            }
            return changed;
        }

        /// <summary>骨骼名（含最多两级父级）是否命中任一关键字。</summary>
        private static bool BoneMatches(Transform t, string[] keys)
        {
            for (int depth = 0; depth < 3 && t != null; depth++)
            {
                string n = t.name;
                if (!string.IsNullOrEmpty(n))
                {
                    n = n.ToLowerInvariant();
                    for (int k = 0; k < keys.Length; k++)
                        if (n.IndexOf(keys[k], StringComparison.Ordinal) >= 0) return true;
                }
                t = t.parent;
            }
            return false;
        }

        /// <summary>按 , ; | 空格 拆关键字；统一小写。</summary>
        private static string[] ParseKeys(string filter)
        {
            if (string.IsNullOrEmpty(filter)) return new string[0];
            var parts = filter.Split(new[] { ',', ';', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var list = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string s = parts[i].Trim().ToLowerInvariant();
                if (s.Length > 0 && !list.Contains(s)) list.Add(s);
            }
            return list.ToArray();
        }

        /// <summary>
        /// 找半径字段：不写死名字，`m_Radius`（Ver01）/ `Radius`（Ver02）/ mod 变体都算。
        /// 只认 float 且名字去掉 m_ 前缀后就是 radius 的，避免抓到 m_RadiusScale 之类。
        /// </summary>
        private static FieldInfo FindRadiusField(Type t)
        {
            if (t == null) return null;
            lock (_radiusField)
            {
                FieldInfo cached;
                if (_radiusField.TryGetValue(t, out cached)) return cached;
            }

            FieldInfo found = null;
            var fs = t.GetFields(Inst);
            for (int i = 0; i < fs.Length; i++)
            {
                var f = fs[i];
                if (f.FieldType != typeof(float)) continue;
                string n = f.Name;
                if (n.StartsWith("m_", StringComparison.Ordinal)) n = n.Substring(2);
                if (!string.Equals(n, "radius", StringComparison.OrdinalIgnoreCase)) continue;
                found = f;
                break;
            }

            lock (_radiusField) { _radiusField[t] = found; }
            return found;
        }
    }
}
