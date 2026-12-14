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
        private static bool IsSphereRenderer(string name)
        {
            return HideRules.IsSphereName(name);
        }

        private static bool IsSphereItemInfo(Studio.OCIItem item)
        {
            try
            {
                if (item.itemInfo == null) return false;
                return HideRules.IsSphereId(item.itemInfo.group, item.itemInfo.no);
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

        /// <summary>
        /// 强制显示命中 [KeepVisible] 的对象（连被关掉的父级文件夹一起打开）。
        /// 放在清场最后一步：它要盖过「去码/去球」和「卡里作者存成隐藏」两种来源。
        /// 返回真正被打开的对象数。
        /// </summary>
        public static int KeepVisibleObjects()
        {
            int shown = 0;
            try
            {
                HideRules.Load();
                HideLog.Begin("[强制显示] [KeepVisible] 白名单");
                var items = AllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    if (item == null) continue;

                    string path = TreePathNames(item);
                    // 名字没在树上时（还没建节点）退回 renderer 名，别让规则漏判
                    if (!HideRules.IsKeepVisible(path))
                    {
                        string rn = FirstRendererName(item);
                        if (!HideRules.IsKeepVisible(rn)) continue;
                    }

                    bool wasHidden = !IsShown(item);

                    // 父级文件夹：Studio 的 SetVisible 会连子节点一起显示（SetVisibleChild），
                    // 强行打开父级会把整组东西放出来 —— 包括卡里刻意藏着的另一个 female。
                    // 所以默认**不动父级**（open_parent = false），只切自己那一格。
                    int opened = 0;
                    if (HideRules.KeepVisibleOpenParent)
                    {
                        try
                        {
                            var node = item.treeNodeObject != null ? item.treeNodeObject.parent : null;
                            int d = 0;
                            while (node != null && d < 5)
                            {
                                if (IsCharacterNode(node)) break;   // 角色节点一律不碰
                                bool vis = true;
                                try { vis = node.visible; } catch (Exception) { }
                                if (!vis) { node.SetVisible(true); opened++; }
                                node = node.parent;
                                d++;
                            }
                        }
                        catch (Exception) { }
                    }

                    if (!wasHidden && opened == 0) continue;
                    // 角色节点永远不在这里打开：那会把本该隐藏的 female 拉出来
                    if (IsCharacterNode(item.treeNodeObject)) continue;
                    try
                    {
                        if (wasHidden)
                        {
                            if (item.treeNodeObject != null) item.treeNodeObject.SetVisible(true);
                            else item.visible = true;
                        }
                    }
                    catch (Exception) { }

                    shown++;
                    Unsuppress(item);   // 白名单优先：别让它的显示轨道被静音
                    // 父级被关着时提示一句，免得"怎么没显示"来回猜
                    bool parentOff = false;
                    if (!HideRules.KeepVisibleOpenParent)
                    {
                        try
                        {
                            var p = item.treeNodeObject != null ? item.treeNodeObject.parent : null;
                            int d = 0;
                            while (p != null && d < 5)
                            {
                                bool vis = true;
                                try { vis = p.visible; } catch (Exception) { }
                                if (!vis) { parentOff = true; break; }
                                p = p.parent;
                                d++;
                            }
                        }
                        catch (Exception) { }
                    }
                    KKPEHeightLockPlugin.Log.LogMessage(
                        "[显示] 强制显示「" + path + "」"
                        + (wasHidden ? "（原本是关的）" : "")
                        + (opened > 0 ? "，同时打开 " + opened + " 层被关的父级文件夹" : "")
                        + (parentOff ? "（父级文件夹是关的，open_parent=false 没打开）" : ""));
                    HideLog.Add("显示 " + path + "（原本" + (wasHidden ? "关" : "开")
                        + "，开父级 " + opened + " 层" + (parentOff ? "，父级仍关" : "") + "）");
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools.KeepVisibleObjects error: " + e.Message);
            }
            HideLog.Flush();
            return shown;
        }

        /// <summary>这个树节点是不是某个角色（female/male）的根节点。角色节点绝不由清场逻辑开关。</summary>
        private static bool IsCharacterNode(Studio.TreeNodeObject node)
        {
            if (node == null) return false;
            try
            {
                var studio = Singleton<Studio.Studio>.Instance;
                if (studio == null || studio.dicObjectCtrl == null) return false;
                foreach (var kv in studio.dicObjectCtrl)
                {
                    var oc = kv.Value as Studio.OCIChar;
                    if (oc == null) continue;
                    if (ReferenceEquals(oc.treeNodeObject, node)) return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        private static bool IsShown(Studio.OCIItem item)
        {
            try
            {
                if (item.treeNodeObject != null) return item.treeNodeObject.visible;
                return item.visible;
            }
            catch (Exception) { return true; }
        }

        private static string FirstRendererName(Studio.OCIItem item)
        {
            try
            {
                if (item.objectItem == null) return null;
                var rs = item.objectItem.GetComponentsInChildren<Renderer>(true);
                return (rs != null && rs.Length > 0 && rs[0] != null) ? rs[0].name : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>隐藏工作室里的无用球体(灯光/阴影辅助球)。只隐藏不删除，树里还能点回来。</summary>
        public static void RemoveUselessSpheres()
        {
            try
            {
                HideRules.Load();
                var items = AllItems();
                int removed = 0, scanned = 0, hit = 0, already = 0;
                foreach (var item in items)
                {
                    scanned++;
                    try
                    {
                        var rs = item.objectItem.GetComponentsInChildren<Renderer>(true);
                        if (rs == null || rs.Length == 0) continue;

                        // 判球要「半数以上渲染器都是球体名字」：只要子树里有球就算的话，
                        // 挂了球当装饰/液体的父级道具（bike 那类）会被整个藏掉。
                        // 道具编号精确命中的（14:1002）仍然无条件算。
                        bool byId = IsSphereItemInfo(item);
                        int named = 0, total = 0;
                        string firstHit = null;
                        for (int k = 0; k < rs.Length; k++)
                        {
                            var rk = rs[k];
                            if (rk == null) continue;
                            total++;
                            if (!IsSphereRenderer(rk.name)) continue;
                            named++;
                            if (firstHit == null) firstHit = rk.name;
                        }
                        if (total == 0) continue;
                        if (!byId && !(named > 0 && named * 2 >= total)) continue;

                        hit++;

                        // 白名单优先：命中了 [KeepVisible] 的碰都不碰
                        string path = TreePathNames(item);
                        if (HideRules.IsKeepVisible(path)) continue;

                        if (!item.visible) { already++; Suppress(item); continue; }
                        // 只藏不删：删除不可逆，误判一次就找不回来。
                        // 走树节点才会同步眼睛图标和 OCIItem.visible。
                        if (item.treeNodeObject != null) item.treeNodeObject.SetVisible(false);
                        else item.visible = false;
                        removed++;
                        Suppress(item);
                        if (removed <= 10)
                            KKPEHeightLockPlugin.Log.LogMessage(
                                "[去球] 藏「" + path + "」← "
                                + (byId ? "道具编号 14:1002" : ("渲染器 " + named + "/" + total + " 叫 " + firstHit)));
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
            HideRules.Load();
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
                        if (!HideRules.IsCapsuleName(nm)) continue;
                        string cpath = TreePathNames(item);
                        if (HideRules.IsKeepVisible(cpath)) continue;

                        // 只藏不删，理由同去球
                        if (!item.visible) { Suppress(item); continue; }
                        if (item.treeNodeObject != null) item.treeNodeObject.SetVisible(false);
                        else item.visible = false;
                        Suppress(item);
                        capsule++;
                        KKPEHeightLockPlugin.Log.LogMessage(
                            $"[去遮挡] 藏胶囊「{nm}」(group={SafeGroup(item)}, no={SafeNo(item)})");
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
                        if (!HideRules.IsTextObject(n)) continue;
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
    }
}
