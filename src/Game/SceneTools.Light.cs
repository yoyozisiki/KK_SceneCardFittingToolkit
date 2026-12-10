using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using HSPE.AMModules;
using KKAPI.Studio.SaveLoad;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>光照类场景操作：角色灯亮度封顶。</summary>
    public static partial class SceneTools
    {
        /// <summary>
        /// 把角色光照亮度压到 max 以内：只压 CameraLightCtrl 里那盏角色灯
        /// （KKUSS/KKUTS 材质几乎只吃它），不动场景灯光和环境光。
        /// LightCalc 是私有嵌套字段，走反射，并同步面板上的 slider / input。
        /// </summary>
        public static void ClampCharacterLighting(float max)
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

                float before = light != null ? light.intensity : -1f;
                bool changed = false;
                if (light != null && light.intensity > max)
                {
                    light.intensity = max;
                    changed = true;
                }

                if (calc != null && changed)
                {
                    try
                    {
                        var fSlider = calc.GetType().GetField("sliderIntensity", F);
                        var slider = fSlider != null ? fSlider.GetValue(calc) as UnityEngine.UI.Slider : null;
                        if (slider != null && slider.value > max) slider.value = max;
                    }
                    catch (Exception) { }
                    try
                    {
                        var fInput = calc.GetType().GetField("inputIntensity", F);
                        var input = fInput != null ? fInput.GetValue(calc) as UnityEngine.UI.InputField : null;
                        if (input != null) input.text = max.ToString("0.##");
                    }
                    catch (Exception) { }
                    // 关键：LightCalc.UpdateUI() 会用内部值重刷 slider / input。
                    // 不调它的话，面板上还显示改之前的大数值（用户看到 1.2 就是这个原因）。
                    try
                    {
                        var mUi = calc.GetType().GetMethod("UpdateUI", F);
                        if (mUi != null) mUi.Invoke(calc, null);
                    }
                    catch (Exception) { }
                    try
                    {
                        var mRef = calc.GetType().GetMethod("Reflect", F);
                        if (mRef != null) mRef.Invoke(calc, null);
                    }
                    catch (Exception) { }
                }

                // Reflect() 是按 LightCalc 内部值重刷灯的，会把上面压下去的值盖回去
                // （日志里出现过「1 → 1，上限 0.9，已下调」）。所以最后再直接压一次。
                if (light != null && light.intensity > max) light.intensity = max;

                float after = light != null ? light.intensity : -1f;
                bool ok = light == null || after <= max + 0.001f;
                KKPEHeightLockPlugin.Log.LogMessage(
                    "SceneTools: 角色光照亮度 "
                    + (light != null ? (before.ToString("0.##") + " → " + after.ToString("0.##")) : "（没找到灯）")
                    + "（上限 " + max.ToString("0.##") + "，"
                    + (ok ? (changed ? "已下调" : "无需调整") : "压制失败，当前仍是 " + after.ToString("0.##"))
                    + "）");
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools.ClampCharacterLighting error: " + e);
            }
        }
    }
}
