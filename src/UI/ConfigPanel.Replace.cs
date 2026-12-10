using System;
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
public static partial class ConfigPanel
    {
        /// <summary>打开子目录选择窗口(0=场景 1=随机女 2=随机男)。</summary>
        private static void OpenSubdirPicker(int mode)
        {
            _subdirPickerMode = mode;
            _subdirPickerPath = "";
            _subdirPickerVisible = true;
            _subdirScroll = Vector2.zero;
            RefreshSubdirList();
        }

        private static void RefreshSubdirList()
        {
            _subdirList = ScenePlayerModule.ListSubdirsAt(_subdirPickerMode, _subdirPickerPath);
        }
    }
}
