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
    /// <summary>道具类场景操作：去无用球体 / 去遮挡物。</summary>
    public static partial class SceneTools
    {
        /// <summary>KK 的球体资源名。</summary>
        private const string SphereRendererKk = "item_O_Sphere";
        /// <summary>KKS 的球体资源名（道具表 group=14 / no=1002 → p_koi_stu_glow00_00）。
        /// 同一族还有 glow01~glow08（円柱/輪/リング/ペンライト），那些是正常装饰，不能一起藏。</summary>
        private const string SphereRendererKks = "p_koi_stu_glow00_00";
        private const int SphereGroup = 14;
        private const int SphereNo = 1002;

        private static bool IsSphereRenderer(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.StartsWith(SphereRendererKk, StringComparison.Ordinal)) return true;
            if (name.StartsWith(SphereRendererKks, StringComparison.Ordinal)) return true;
            return name.Contains("O_Sphere");
        }

        private static bool IsSphereItemInfo(Studio.OCIItem item)
        {
            try
            {
                if (item.itemInfo == null) return false;
                return item.itemInfo.group == SphereGroup && item.itemInfo.no == SphereNo;
            }
            catch (Exception) { return false; }
        }

        /// <summary>场景里所有道具（dicInfo 和 dicObjectCtrl 各取一次，去重）。</summary>
        /// <summary>场景里所有 Studio 道具（dicInfo 和 dicObjectCtrl 两处都收，去重）。</summary>
        public static System.Collections.Generic.List<Studio.OCIItem> AllItems()
        {
            var list = new System.Collections.Generic.List<Studio.OCIItem>();
            var seen = new System.Collections.Generic.HashSet<Studio.OCIItem>();
            var studio = Singleton<Studio.Studio>.Instance;
            if (studio == null) return list;

            try
            {
                if (studio.dicInfo != null)
                {
                    foreach (var kv in studio.dicInfo)
                    {
                        var it = kv.Value as Studio.OCIItem;
                        if (it == null || it.objectItem == null) continue;
                        if (seen.Add(it)) list.Add(it);
                    }
                }
            }
            catch (Exception) { }

            try
            {
                if (studio.dicObjectCtrl != null)
                {
                    foreach (var kv in studio.dicObjectCtrl)
                    {
                        var it = kv.Value as Studio.OCIItem;
                        if (it == null || it.objectItem == null) continue;
                        if (seen.Add(it)) list.Add(it);
                    }
                }
            }
            catch (Exception) { }

            return list;
        }

        /// <summary>隐藏工作室里的无用球体(灯光/阴影辅助球)。只隐藏不删除，树里还能点回来。</summary>
        public static void RemoveUselessSpheres()
        {
            try
            {
                var items = AllItems();
                int removed = 0, scanned = 0, hit = 0, already = 0;
                foreach (var item in items)
                {
                    scanned++;
                    try
                    {
                        var rs = item.objectItem.GetComponentsInChildren<Renderer>(true);
                        if (rs == null || rs.Length == 0) continue;
                        var r0 = rs[0];
                        if (r0 == null) continue;

                        bool byId = IsSphereItemInfo(item);
                        if (!byId && !IsSphereRenderer(r0.name)) continue;

                        hit++;

                        if (!item.visible) { already++; continue; }
                        // 必须走树节点的 SetVisible(false)：它会设 m_Visible → 回调 onVisible
                        // → 才真正把 OCIItem.visible 置 false 并更新树上的眼睛图标。
                        if (item.treeNodeObject != null) item.treeNodeObject.SetVisible(false);
                        else item.visible = false;
                        removed++;
                    }
                    catch (Exception) { }
                }
                KKPEHeightLockPlugin.Log.LogMessage(
                    $"SceneTools: 去无用球体 扫了 {scanned} 个道具，认出球体 {hit} 个"
                    + $"（已隐藏 {already}），这次藏了 {removed} 个");
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools.RemoveUselessSpheres error: " + e);
            }
        }

        /// <summary>
        /// 去掉场景里的遮挡物（只隐藏不删除，树里还能点回来）：
        ///   1. 「胶囊」遮挡道具（多语言显示名都认）；
        ///   2. Studio Text Plugin 生成的文字对象（"-Text Plugin:xxx"）。
        /// </summary>
        public static void RemoveObstructions()
        {
            int capsule = 0, text = 0;
            try
            {
                // ---- 1) 胶囊遮挡道具
                foreach (var item in AllItems())
                {
                    try
                    {
                        // 道具没有名字字段，显示名在树节点上（就是 UI 里看到的「カプセル(通常)」）
                        string nm = null;
                        try { if (item.treeNodeObject != null) nm = item.treeNodeObject.textName; }
                        catch (Exception) { }
                        // 没有树节点就退回 renderer 资源名（部分道具名里带 capsule）
                        if (string.IsNullOrEmpty(nm))
                        {
                            try
                            {
                                var rs0 = item.objectItem != null
                                    ? item.objectItem.GetComponentsInChildren<Renderer>(true) : null;
                                if (rs0 != null && rs0.Length > 0 && rs0[0] != null) nm = rs0[0].name;
                            }
                            catch (Exception) { }
                        }
                        if (!IsCapsuleObstruction(nm)) continue;
                        if (!item.visible) continue;
                        // 走树节点才能同步眼睛图标；没有树节点就直接改 visible
                        if (item.treeNodeObject != null) item.treeNodeObject.SetVisible(false);
                        else item.visible = false;
                        capsule++;
                        KKPEHeightLockPlugin.Log.LogMessage(
                            $"SceneTools: 隐藏胶囊遮挡「{nm}」(group={SafeGroup(item)}, no={SafeNo(item)})");
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools.RemoveObstructions(胶囊) error: " + e);
            }

            try
            {
                // ---- 2) Studio Text Plugin 的文字对象
                // 这些不是 OCIItem（不在 dicObjectCtrl 里），是插件自己建的 GameObject，
                // 名字形如 "-Text Plugin:pre-sex"，子对象是 "-Text Config"/"-Text Font:Arial"。
                // 隐藏根对象即可，子对象跟着一起消失。
                // Unity 5.6 没有 FindObjectsOfType<T>(bool)，用 Resources 版再过滤掉 prefab 资源
                var all = Resources.FindObjectsOfTypeAll<Transform>();
                if (all != null)
                {
                    for (int i = 0; i < all.Length; i++)
                    {
                        var t = all[i];
                        if (t == null) continue;
                        GameObject go;
                        try { go = t.gameObject; } catch (Exception) { continue; }
                        if (go == null) continue;
                        // 只要场景里的实例，不要 prefab/资源模板
                        try { if (!go.scene.IsValid()) continue; } catch (Exception) { }
                        string n = go.name;
                        if (string.IsNullOrEmpty(n)) continue;
                        if (!n.StartsWith("-Text Plugin", StringComparison.Ordinal)) continue;
                        if (!go.activeSelf) continue;
                        go.SetActive(false);
                        text++;
                        KKPEHeightLockPlugin.Log.LogMessage($"SceneTools: 隐藏文字遮挡「{n}」");
                    }
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools.RemoveObstructions(文字) error: " + e);
            }

            KKPEHeightLockPlugin.Log.LogMessage(
                $"SceneTools: 去遮挡物 胶囊 {capsule} 个 / 文字 {text} 个");
        }

        private static int SafeGroup(Studio.OCIItem item)
        {
            try { return item.itemInfo.group; } catch (Exception) { return -1; }
        }

        private static int SafeNo(Studio.OCIItem item)
        {
            try { return item.itemInfo.no; } catch (Exception) { return -1; }
        }

        /// <summary>
        /// 名字是不是「胶囊」遮挡道具。KKS 的显示名会随游戏语言变，所以四种语言都认：
        /// 日语 カプセル / 韩语 캡슐 / 中文 胶囊 / 英语 Capsule。
        /// </summary>
        private static bool IsCapsuleObstruction(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.IndexOf("カプセル", StringComparison.Ordinal) >= 0) return true;
            if (name.IndexOf("캡슐", StringComparison.Ordinal) >= 0) return true;
            if (name.IndexOf("胶囊", StringComparison.Ordinal) >= 0) return true;
            if (name.IndexOf("capsule", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
    }
}
