using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;

namespace KKPEHeightLock
{
    internal static class PostProcessingDof
    {
        private const string PluginGuid = "org.bepinex.plugins.KKS_PostProcessingEffectsV3";
        private static readonly string[] Names = {
            "DOFenable", "DOFaperture", "DOFfocall", "DOFfocusd", "DOFmaxblur", "DOFautofocus", "DOFAFmode"
        };

        internal struct Snapshot
        {
            internal List<Action> Restore;
            internal bool Ok => Restore != null && Restore.Count > 0;
        }

        internal static Snapshot Capture()
        {
            var snapshot = new Snapshot();
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(PluginGuid, out var info)
                || info.Instance == null) return snapshot;
            object plugin = info.Instance;
            snapshot.Restore = new List<Action>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            foreach (string name in Names)
            {
                try
                {
                    var property = plugin.GetType().GetProperty(name, flags);
                    if (property == null || !property.CanRead) continue;
                    object raw = property.GetValue(plugin, null);
                    // V3 返回 ConfigEntry<T>，保存其值，避免快照跟着配置一起变动。
                    var entry = raw as ConfigEntryBase;
                    object saved = entry != null ? entry.BoxedValue : raw;
                    snapshot.Restore.Add(() =>
                    {
                        if (entry != null)
                        {
                            if (!Equals(entry.BoxedValue, saved)) entry.BoxedValue = saved;
                        }
                        else if (property.CanWrite && !Equals(property.GetValue(plugin, null), saved))
                            property.SetValue(plugin, saved, null);
                    });
                }
                catch (Exception e) { AutoExport.Log("[景深] 读取 " + name + " 失败：" + e.Message); }
            }
            return snapshot;
        }

        internal static void Apply(Snapshot snapshot)
        {
            if (!snapshot.Ok) return;
            foreach (var restore in snapshot.Restore)
            {
                try { restore(); }
                catch (Exception e) { AutoExport.Log("[景深] 还原失败：" + e.Message); }
            }
        }
    }
}
