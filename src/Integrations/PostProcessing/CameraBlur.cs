using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace KKPEHeightLock
{
    // 只覆盖运行时的两类相机效果，不改场景、PPE 配置或整个后处理层。
    internal static class CameraBlur
    {
        private static readonly HashSet<Behaviour> disabled = new HashSet<Behaviour>();
        private static readonly List<Behaviour> components = new List<Behaviour>();
        private static readonly Dictionary<ScriptableObject, FieldInfo> effects =
            new Dictionary<ScriptableObject, FieldInfo>();
        private static Component plugin;
        private static FieldInfo depth, motion;
        private static bool failed;

        internal static void Tick()
        {
            if (!Cfg.ExportRemoveBlur.Value || SceneSaver.Origin == SceneLoadOrigin.Studio)
            {
                if (disabled.Count + effects.Count > 0 || failed) Restore();
                return;
            }
            if (failed || KKAPI.Studio.SaveLoad.StudioSaveLoadApi.LoadInProgress) return;
            try
            {
                var camera = Camera.main;
                if (camera)
                {
                    camera.GetComponents(components);
                    foreach (var component in components)
                    {
                        if (!component || !component.enabled) continue;
                        switch (component.GetType().Name)
                        {
                            case "DepthOfField":
                            case "DepthOfFieldDeprecated":
                            case "MotionBlur":
                            case "CameraMotionBlur":
                                disabled.Add(component);
                                component.enabled = false;
                                break;
                        }
                    }
                    components.Clear();
                }
                if (!plugin && BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(
                    "org.bepinex.plugins.KKS_PostProcessingEffectsV3", out var info) && info.Instance)
                {
                    plugin = info.Instance;
                    const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    depth = plugin.GetType().GetField("DOF", flags);
                    motion = plugin.GetType().GetField("MB", flags);
                }
                if (!plugin) return;
                Suppress(depth);
                Suppress(motion);
            }
            catch (Exception e)
            {
                Restore();
                failed = true;
                KKPEHeightLockPlugin.Log.LogWarning("[去景深] " + e.Message);
            }
        }

        // PostProcessVolume 只混合 active 的设置，原来的 enabled、强度、焦距保持不变。
        private static void Suppress(FieldInfo field)
        {
            var effect = field?.GetValue(plugin) as ScriptableObject;
            if (!effect) return;
            if (!effects.TryGetValue(effect, out var active))
                active = effect.GetType().GetField("active");
            if (active == null || !(bool)active.GetValue(effect)) return;
            effects[effect] = active;
            active.SetValue(effect, false);
        }

        internal static void Restore()
        {
            foreach (var component in disabled)
                if (component) component.enabled = true;
            foreach (var pair in effects)
                if (pair.Key) pair.Value.SetValue(pair.Key, true);
            disabled.Clear();
            effects.Clear();
            components.Clear();
            failed = false;
        }
    }
}
