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
    }
}
