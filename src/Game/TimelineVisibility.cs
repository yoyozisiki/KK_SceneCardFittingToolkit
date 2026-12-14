using System;
using System.Collections.Generic;
using System.Reflection;

namespace KKPEHeightLock
{
    /// <summary>静音被隐藏道具的 objectEnabled 轨道，防止播放时重新显示。</summary>
    internal static class TimelineVisibility
    {
        /// <summary>Timeline 的对象显示通道 id。</summary>
        private const string ChannelId = "objectEnabled";

        /// <summary>静音被规则挡掉对象的「显示」轨道，返回静音条数。</summary>
        internal static int MuteSuppressed()
        {
            if (SceneTools.SuppressedCount == 0) return 0;
            int n = 0;
            try
            {
                var all = global::Timeline.Timeline.GetAllInterpolables(false);
                if (all == null) return 0;

                foreach (var entry in all)
                {
                    var ip = entry as global::Timeline.Interpolable;
                    if (ip == null || ip.oci == null) continue;

                    string id = null;
                    try { id = ip.id; } catch (Exception) { }
                    if (!string.Equals(id, ChannelId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!SceneTools.IsSuppressed(ip.oci)) continue;
                    if (SetEnabled(ip, false)) n++;
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("TimelineVisibility.MuteSuppressed: " + e.Message);
            }

            if (n > 0)
                KKPEHeightLockPlugin.Log.LogMessage("[时间轴] 静音 " + n
                    + " 条「显示」轨道（被规则挡掉的部件不会在片子中间冒出来）");
            else if (SceneTools.SuppressedCount > 0)
                KKPEHeightLockPlugin.Log.LogWarning("[时间轴] 该藏 " + SceneTools.SuppressedCount
                    + " 个对象，但一条「显示」轨道都没静音成功"
                    + "（通道 id 或 enabled 字段对不上，时间轴可能仍会把它们打开）");
            return n;
        }

        /// <summary>
        /// 把 Interpolable 的 enabled 置为 false。字段/属性名在不同版本里不一样，都试。
        /// </summary>
        private static bool SetEnabled(object obj, bool on)
        {
            if (obj == null) return false;
            const BindingFlags f =
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var t = obj.GetType();
            try
            {
                var fi = t.GetField("enabled", f);
                if (fi != null && fi.FieldType == typeof(bool))
                {
                    if ((bool)fi.GetValue(obj) == on) return false;
                    fi.SetValue(obj, on);
                    return true;
                }
                var pi = t.GetProperty("enabled", f);
                if (pi != null && pi.PropertyType == typeof(bool) && pi.CanWrite)
                {
                    if ((bool)pi.GetValue(obj, null) == on) return false;
                    pi.SetValue(obj, on, null);
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }
    }
}
