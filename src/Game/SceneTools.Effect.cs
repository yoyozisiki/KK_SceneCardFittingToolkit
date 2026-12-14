using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 去掉工作室「System → 画面效果 → 泛光（Bloom）」。
    ///
    /// 泛光不是材质，是挂在主相机上的后处理：
    ///   · `CameraEffector`（相机上的效果总控）持有 `bloomAndFlares`，
    ///     也就是 UnityStandardAssets 那套 `BloomAndFlares`；
    ///   · 菜单里的滑条改的是它的 `bloomIntensity` 一类的数值。
    ///
    /// 所以这里做三件事，任一条生效就看不见泛光了：
    ///   1. `CameraEffector.useBloom = false`（有就设）
    ///   2. `bloomAndFlares.enabled = false`（整个组件停掉）
    ///   3. 它的 bloom 数值全清零（组件被别的东西又打开时还有一道保险）
    ///
    /// 只动相机上的效果组件，不碰场景灯光、不碰 ReShade。
    /// </summary>
    public static partial class SceneTools
    {
        private const BindingFlags Inst =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        /// <summary>关掉泛光，返回改动的组件个数。</summary>
        public static int RemoveBloom()
        {
            int disabled = 0, zeroed = 0, flags = 0;

            try
            {
                // ---- 1) 走 CameraEffector（正式入口）
                foreach (var eff in FindEffectors())
                {
                    if (eff == null) continue;

                    if (SetBool(eff, "useBloom", false)) flags++;

                    object baf = GetMember(eff, "bloomAndFlares");
                    if (baf != null)
                    {
                        var beh = baf as Behaviour;
                        if (beh != null && beh.enabled) { beh.enabled = false; disabled++; }
                        zeroed += ZeroBloomFloats(baf);
                    }

                    object cfg = GetMember(eff, "cameraEffectorConfig");
                    if (cfg != null)
                    {
                        if (SetBool(cfg, "useBloom", false)) flags++;
                        zeroed += ZeroBloomFloats(cfg);
                    }

                    zeroed += ZeroBloomFloats(eff);
                }

                // ---- 2) 兜底：相机上任何名字带 Bloom 的组件直接停掉
                var cams = Camera.allCameras;
                if (cams != null)
                {
                    for (int c = 0; c < cams.Length; c++)
                    {
                        var cam = cams[c];
                        if (cam == null) continue;
                        var comps = cam.GetComponentsInChildren<Behaviour>(true);
                        if (comps == null) continue;
                        for (int i = 0; i < comps.Length; i++)
                        {
                            var b = comps[i];
                            if (b == null) continue;
                            if (b.GetType().Name.IndexOf("Bloom", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            zeroed += ZeroBloomFloats(b);
                            if (!b.enabled) continue;
                            b.enabled = false;
                            disabled++;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("[画面] 去泛光失败：" + e.Message);
            }

            if (disabled + zeroed + flags > 0)
                KKPEHeightLockPlugin.Log.LogMessage("[画面] 已关泛光：停用 " + disabled
                    + " 个组件 / 清零 " + zeroed + " 个数值 / 关开关 " + flags + " 处");
            else
                KKPEHeightLockPlugin.Log.LogMessage("[画面] 没找到泛光组件（这张卡的相机上没有 Bloom）");

            return disabled + zeroed + flags;
        }

        /// <summary>找所有 CameraEffector：先走 Studio 的字段/属性，再从相机上补。</summary>
        private static List<object> FindEffectors()
        {
            var list = new List<object>();
            try
            {
                var studio = global::Studio.Studio.Instance;
                if (studio != null)
                {
                    var eff = GetMember(studio, "cameraEffector");
                    if (eff != null && !list.Contains(eff)) list.Add(eff);
                    eff = GetMember(studio, "_cameraEffector");
                    if (eff != null && !list.Contains(eff)) list.Add(eff);
                }
            }
            catch (Exception) { }

            // 再从相机上扫一遍：名字含 CameraEffector 的组件
            try
            {
                var cams = Camera.allCameras;
                if (cams != null)
                {
                    for (int c = 0; c < cams.Length; c++)
                    {
                        var cam = cams[c];
                        if (cam == null) continue;
                        var comps = cam.GetComponentsInChildren<Behaviour>(true);
                        if (comps == null) continue;
                        for (int i = 0; i < comps.Length; i++)
                        {
                            var b = comps[i];
                            if (b == null) continue;
                            if (b.GetType().Name.IndexOf("CameraEffector", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            if (!list.Contains(b)) list.Add(b);
                        }
                    }
                }
            }
            catch (Exception) { }

            return list;
        }

        /// <summary>取字段或属性（名字对不上就返回 null，不抛）。</summary>
        private static object GetMember(object obj, string name)
        {
            if (obj == null) return null;
            var t = obj.GetType();
            try
            {
                var f = t.GetField(name, Inst);
                if (f != null) return f.GetValue(obj);
                var p = t.GetProperty(name, Inst);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(obj, null);
            }
            catch (Exception) { }
            return null;
        }

        private static bool SetBool(object obj, string name, bool value)
        {
            if (obj == null) return false;
            var t = obj.GetType();
            try
            {
                var f = t.GetField(name, Inst);
                if (f != null && f.FieldType == typeof(bool))
                {
                    if ((bool)f.GetValue(obj) == value) return false;
                    f.SetValue(obj, value);
                    return true;
                }
                var p = t.GetProperty(name, Inst);
                if (p != null && p.CanWrite && p.PropertyType == typeof(bool))
                {
                    if ((bool)p.GetValue(obj, null) == value) return false;
                    p.SetValue(obj, value, null);
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>名字里带 bloom 的 float 字段/属性全部写 0，返回改了几个。</summary>
        private static int ZeroBloomFloats(object obj)
        {
            if (obj == null) return 0;
            int n = 0;
            var t = obj.GetType();

            try
            {
                var fs = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < fs.Length; i++)
                {
                    var f = fs[i];
                    if (f.FieldType != typeof(float)) continue;
                    if (f.Name.IndexOf("bloom", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    try
                    {
                        float v = (float)f.GetValue(obj);
                        if (Mathf.Abs(v) < 0.00001f) continue;
                        f.SetValue(obj, 0f);
                        n++;
                    }
                    catch (Exception) { }
                }

                var ps = t.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < ps.Length; i++)
                {
                    var p = ps[i];
                    if (p.PropertyType != typeof(float) || !p.CanWrite) continue;
                    if (p.GetIndexParameters().Length != 0) continue;
                    if (p.Name.IndexOf("bloom", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    try
                    {
                        float v = (float)p.GetValue(obj, null);
                        if (Mathf.Abs(v) < 0.00001f) continue;
                        p.SetValue(obj, 0f, null);
                        n++;
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return n;
        }
    }
}
