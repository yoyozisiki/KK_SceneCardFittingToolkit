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
    /// <summary>
    /// 场景工具：去无用球体 / 去遮挡物 / 去码 / 光照与过曝处理 / male 半透明。
    /// 直接改 Renderer 上的材质实例，不依赖 KK_MaterialEditor。
    /// 按对象类型拆成 partial：SceneTools.Item / SceneTools.Material / SceneTools.Light。
    /// </summary>
    public static partial class SceneTools
    {
        /// <summary>
        /// 本张卡里「按规则该藏」的对象（含卡里本来就藏着的）。
        ///
        /// 用途：Timeline 有些轨道会在后面把部件重新打开（前面藏、后面显示）。
        /// 规则既然判定它该藏，就不能让时间轴把它放出来 —— 导出前把这些对象的
        /// 「显示」轨道静音（只做一次，不逐帧检查）。
        /// </summary>
        private static readonly HashSet<Studio.ObjectCtrlInfo> _suppressed =
            new HashSet<Studio.ObjectCtrlInfo>();

        /// <summary>每张卡清场前清空。</summary>
        public static void ClearSuppressed()
        {
            _suppressed.Clear();
        }

        /// <summary>登记一个「该藏」的对象（已经被藏 / 本来就没显示都要登记）。</summary>
        public static void Suppress(Studio.ObjectCtrlInfo oci)
        {
            if (oci != null) _suppressed.Add(oci);
        }

        /// <summary>这个对象是不是被规则挡掉了。</summary>
        public static bool IsSuppressed(Studio.ObjectCtrlInfo oci)
        {
            return oci != null && _suppressed.Contains(oci);
        }

        /// <summary>[KeepVisible] 强行打开的对象从名单里摘掉，免得它的显示轨道被静音。</summary>
        public static void Unsuppress(Studio.ObjectCtrlInfo oci)
        {
            if (oci != null) _suppressed.Remove(oci);
        }

        public static int SuppressedCount
        {
            get { return _suppressed.Count; }
        }
    }
}
