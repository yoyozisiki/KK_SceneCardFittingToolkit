using System;
using System.Reflection;
using UnityEngine;

namespace KKPEHeightLock
{
    public static partial class SceneTools
    {
        internal static void ApplyLightLimits(ExportOptions o)
        {
            if (!string.IsNullOrEmpty(o.GlobalSkinCard) && (o.ClampCharLight > 0 || o.MinCharLight > 0))
                SetCharacterLight(o.MinCharLight, o.ClampCharLight);
            if (o.ModMapLightMax <= 0) return;
            try
            {
                int changed = 0;
                foreach (var obj in Singleton<Studio.Studio>.Instance.dicObjectCtrl.Values)
                {
                    var entry = obj as Studio.OCILight;
                    if (entry == null || entry.light == null || entry.light.type != LightType.Point) continue;
                    for (var node = entry.treeNodeObject; node != null; node = node.parent)
                    {
                        if (!IsModMap(node.textName)) continue;
                        if (entry.light.intensity > o.ModMapLightMax)
                        {
                            entry.SetIntensity(o.ModMapLightMax, true);
                            changed++;
                        }
                        break;
                    }
                }
                // 地图自带的点光不一定有 Studio 树节点。
                foreach (var light in Resources.FindObjectsOfTypeAll<Light>())
                {
                    if (!light.gameObject.scene.isLoaded || light.type != LightType.Point
                        || light.intensity <= o.ModMapLightMax) continue;
                    for (var t = light.transform; t != null; t = t.parent)
                    {
                        if (!IsModMap(t.name)) continue;
                        light.intensity = o.ModMapLightMax;
                        changed++;
                        break;
                    }
                }
                if (changed > 0) AutoExport.Log($"[P-MODMAP] {changed} 个点光降至 {o.ModMapLightMax}");
            }
            catch (Exception e) { AutoExport.Log("[P-MODMAP] " + e.Message); }
        }

        private static bool IsModMap(string name) =>
            string.Equals(name?.Replace("(Clone)", "").Trim(), "P-MODMAP", StringComparison.OrdinalIgnoreCase);

        private static void SetCharacterLight(float min, float max)
        {
            try
            {
                var studio = Singleton<Studio.Studio>.Instance;
                var ctrl = studio != null ? studio.cameraLightCtrl : null;
                if (ctrl == null)
                {
                    KKPEHeightLockPlugin.Log.LogMessage(
                        "SceneTools: 没找到角色光照控制器（CameraLightCtrl），跳过");
                    return;
                }

                const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                object calc = null;
                var fCalc = ctrl.GetType().GetField("lightChara", F);
                if (fCalc != null) calc = fCalc.GetValue(ctrl);

                Light light = null;
                if (calc != null)
                {
                    var fLight = calc.GetType().GetField("light", F);
                    if (fLight != null) light = fLight.GetValue(calc) as Light;
                }

                if (light == null) return;
                float before = light.intensity;
                float target = Mathf.Max(min, before);
                if (max > 0) target = Mathf.Min(target, max);
                if (target == before) return;

                var slider = calc.GetType().GetField("sliderIntensity", F)?.GetValue(calc) as UnityEngine.UI.Slider;
                if (slider != null) slider.value = target;
                var input = calc.GetType().GetField("inputIntensity", F)?.GetValue(calc) as UnityEngine.UI.InputField;
                if (input != null) input.text = target.ToString("0.###");
                light.intensity = target;
                AutoExport.Log($"角色光照亮度 {before:0.###} → {light.intensity:0.###}");
            }
            catch (Exception e) { AutoExport.Log("角色灯调整失败：" + e.Message); }
        }
    }
}
