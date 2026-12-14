using System;
using System.Reflection;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 后期处理（KKS PostProcessingEffects V3）的景深参数快照 / 还原。
    ///
    /// 换人、换装、驱动时间轴都会重建相机或改 FOV，而这个插件的 DoF 焦距按相机 FOV
    /// 反算 —— FOV 一动，焦距就跟着变，画面于是在替换之后“自己变糊”。这里在场景刚读完、
    /// 什么都还没动的时候拍一份，等全部替换结束后写回去。
    ///
    /// 只碰 DoF 那几个值，不碰别的后期项；插件没装/版本对不上就静默跳过。
    /// </summary>
    internal static class PostProcessingDof
    {
        private const string PluginGuid = "org.bepinex.plugins.KKS_PostProcessingEffectsV3";

        private static bool _resolved;
        private static object _plugin;
        private static PropertyInfo _pEnable, _pAperture, _pFocal, _pFocus, _pMaxBlur, _pAutoFocus, _pAfMode;

        /// <summary>一份快照（Ok=false 表示没拍到，还原时直接跳过）。</summary>
        internal struct Snapshot
        {
            internal bool Ok;
            internal bool Enable;
            internal float Aperture;
            internal float Focal;
            internal float Focus;
            internal object MaxBlur;
            internal bool AutoFocus;
            internal int AfMode;
        }

        internal static bool Available { get { Resolve(); return _plugin != null; } }

        private static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            try
            {
                foreach (var kv in BepInEx.Bootstrap.Chainloader.PluginInfos)                {
                    if (kv.Key != PluginGuid) continue;
                    if (kv.Value != null) _plugin = kv.Value.Instance;
                    break;
                }
                if (_plugin == null) return;

                Type t = _plugin.GetType();
                const BindingFlags inst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                _pEnable = t.GetProperty("DOFenable", inst);
                _pAperture = t.GetProperty("DOFaperture", inst);
                _pFocal = t.GetProperty("DOFfocall", inst);
                _pFocus = t.GetProperty("DOFfocusd", inst);
                _pMaxBlur = t.GetProperty("DOFmaxblur", inst);
                _pAutoFocus = t.GetProperty("DOFautofocus", inst);
                _pAfMode = t.GetProperty("DOFAFmode", inst);

                if (_pEnable == null || _pAperture == null || _pFocal == null || _pFocus == null)
                {
                    _plugin = null;
                }
            }
            catch (Exception e)
            {
                _plugin = null;
                KKPEHeightLockPlugin.Log.LogWarning("[后期] 取景深参数失败：" + e.Message);
            }
        }

        internal static Snapshot Capture()
        {
            var s = new Snapshot();
            Resolve();
            if (_plugin == null) return s;
            try
            {
                s.Enable = (bool)_pEnable.GetValue(_plugin, null);
                s.Aperture = (float)_pAperture.GetValue(_plugin, null);
                s.Focal = (float)_pFocal.GetValue(_plugin, null);
                s.Focus = (float)_pFocus.GetValue(_plugin, null);
                if (_pMaxBlur != null) s.MaxBlur = _pMaxBlur.GetValue(_plugin, null);
                if (_pAutoFocus != null) s.AutoFocus = (bool)_pAutoFocus.GetValue(_plugin, null);
                if (_pAfMode != null) s.AfMode = (int)_pAfMode.GetValue(_plugin, null);
                s.Ok = true;
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("[后期] 读景深失败：" + e.Message);
            }
            return s;
        }

        /// <summary>把快照写回去。返回实际改动过的参数个数（0 = 本来就没变）。</summary>
        internal static int Apply(Snapshot s)
        {
            if (!s.Ok) return 0;
            Resolve();
            if (_plugin == null) return 0;

            int changed = 0;
            try
            {
                if ((bool)_pEnable.GetValue(_plugin, null) != s.Enable)
                {
                    _pEnable.SetValue(_plugin, s.Enable, null);
                    changed++;
                }
                if (Math.Abs((float)_pAperture.GetValue(_plugin, null) - s.Aperture) > 0.001f)
                {
                    _pAperture.SetValue(_plugin, s.Aperture, null);
                    changed++;
                }
                float focalNow = (float)_pFocal.GetValue(_plugin, null);
                if (Math.Abs(focalNow - s.Focal) > 0.01f)
                {
                    _pFocal.SetValue(_plugin, s.Focal, null);
                    changed++;
                    KKPEHeightLockPlugin.Log.LogMessage("[后期] 景深焦距被改动：" + focalNow.ToString("0.##")
                        + " → 还原 " + s.Focal.ToString("0.##") + "mm");
                }
                if (Math.Abs((float)_pFocus.GetValue(_plugin, null) - s.Focus) > 0.001f)
                {
                    _pFocus.SetValue(_plugin, s.Focus, null);
                    changed++;
                }
                if (_pMaxBlur != null && s.MaxBlur != null)
                {
                    object now = _pMaxBlur.GetValue(_plugin, null);
                    if (!Equals(now, s.MaxBlur))
                    {
                        _pMaxBlur.SetValue(_plugin, s.MaxBlur, null);
                        changed++;
                    }
                }
                if (_pAutoFocus != null && (bool)_pAutoFocus.GetValue(_plugin, null) != s.AutoFocus)
                {
                    _pAutoFocus.SetValue(_plugin, s.AutoFocus, null);
                    changed++;
                }
                if (_pAfMode != null && (int)_pAfMode.GetValue(_plugin, null) != s.AfMode)
                {
                    _pAfMode.SetValue(_plugin, s.AfMode, null);
                    changed++;
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("[后期] 还原景深失败：" + e.Message);
            }

            if (changed > 0)
                KKPEHeightLockPlugin.Log.LogMessage("[后期] 景深已按场景卡原值还原（" + changed + " 项）");
            return changed;
        }
    }
}
