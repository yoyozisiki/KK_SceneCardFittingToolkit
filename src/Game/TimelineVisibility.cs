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
            int n = 0, failed = 0;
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
                    if (!TryMute(ip, out bool changed)) failed++;
                    else if (changed) n++;
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("TimelineVisibility.MuteSuppressed: " + e.Message);
            }

            if (failed > 0)
                KKPEHeightLockPlugin.Log.LogWarning($"[时间轴] 有 {failed} 条匹配的「显示」轨道静音失败");
            return n;
        }

        /// <summary>
        /// 把 Interpolable 的 enabled 置为 false。字段/属性名在不同版本里不一样，都试。
        /// </summary>
        private static bool TryMute(object obj, out bool changed)
        {
            changed = false;
            if (obj == null) return false;
            const BindingFlags f =
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var t = obj.GetType();
            try
            {
                var fi = t.GetField("enabled", f);
                if (fi != null && fi.FieldType == typeof(bool))
                {
                    if ((bool)fi.GetValue(obj) == false) return true;
                    fi.SetValue(obj, false);
                    changed = true;
                    return true;
                }
                var pi = t.GetProperty("enabled", f);
                if (pi != null && pi.PropertyType == typeof(bool) && pi.CanWrite)
                {
                    if ((bool)pi.GetValue(obj, null) == false) return true;
                    pi.SetValue(obj, false, null);
                    changed = true;
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }
    }
}
