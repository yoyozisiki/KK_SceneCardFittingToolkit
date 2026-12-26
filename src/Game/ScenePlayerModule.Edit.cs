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
    public static partial class ScenePlayerModule
    {

        /// <summary>0 穿，1/2 半脱，3 脱。鞋子联动室内外槽。</summary>
        public static void SetClothesPart(Studio.OCIChar chara, int part, int state)
        {
            try
            {
                if (chara == null) return;
                chara.SetClothesState(part, (byte)state);
                if (part == 8) chara.SetClothesState(7, (byte)state);
            }
            catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning(e.ToString()); }
        }

        /// <summary>按 OutfitCatalog 的槽位切换预设套装。</summary>
        public static void SetCoordinateType(Studio.OCIChar chara, int type)
        {
            try
            {
                if (chara == null || chara.charInfo == null) return;
                chara.SetCoordinateInfo((ChaFileDefine.CoordinateType)type, true);
            }
            catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning(e.ToString()); }
        }

        /// <summary>当前预设套装索引(-1=无)。</summary>
        public static int GetCoordinateType(Studio.OCIChar chara)
        {
            try
            {
                if (chara == null || chara.charInfo == null) return -1;
                return (int)chara.charInfo.fileStatus.coordinateType;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>设置角色可见性。</summary>
        public static void SetVisible(Studio.OCIChar chara, bool visible)
        {
            try
            {
                if (chara == null) return;
                chara.SetVisibleSimple(visible);
            }
            catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning(e.ToString()); }
        }
    }
}
