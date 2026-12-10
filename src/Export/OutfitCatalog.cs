using System;
using System.Collections.Generic;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 服装槽位目录：哪些槽位卡里真有衣服、槽位显示名、随机换装。
    /// </summary>
    public static class OutfitCatalog
    {
        /// <summary>
        /// 角色卡里「真的有衣服」的服装槽位（任意部件 id &gt; 0）。随机服装只在这些槽位里挑，
        /// 挑到空槽等于把角色扒光。
        /// </summary>
        public static List<int> AvailableOutfits(ChaControl ci)
        {
            var list = new List<int>();
            try
            {
                var chaFile = ci != null ? ci.chaFile : null;
                if (chaFile == null || chaFile.coordinate == null) return list;

                var coord = chaFile.coordinate;
                for (int i = 0; i < coord.Length; i++)
                {
                    var c = coord[i];
                    if (c == null || c.clothes == null || c.clothes.parts == null) continue;
                    var parts = c.clothes.parts;
                    for (int k = 0; k < parts.Length; k++)
                    {
                        if (parts[k].id != 0) { list.Add(i); break; }
                    }
                }
            }
            catch (Exception e)
            {
                AutoExport.Log("[提示] 读取服装槽位失败（随机服装退回默认槽）：" + e.Message);
            }
            return list;
        }

        /// <summary>服装槽位的显示名。</summary>
        public static string OutfitName(int slot)
        {
            switch (slot)
            {
                case 0: return L10n.T("私服");
                case 1: return L10n.T("泳装");
                case 2: return L10n.T("睡衣");
                case 3: return L10n.T("浴衣");
                case 4: return L10n.T("校内");
                case 5: return L10n.T("体操");
                case 6: return L10n.T("社团");
                default: return "#" + slot;
            }
        }

        /// <summary>
        /// 主窗口「服装预设 → 随机」按钮用：给当前角色随机换一套**它自己有的**服装。
        /// 返回换到第几套，-1 = 没有可用槽位。
        /// </summary>
        public static int RandomOutfit(ChaControl ci)
        {
            var slots = AvailableOutfits(ci);
            if (slots.Count == 0)
            {
                AutoExport.Log("[提示] 这个角色的卡片里没有可用的服装槽位，随机服装跳过");
                return -1;
            }
            int pick = slots[UnityEngine.Random.Range(0, slots.Count)];
            try
            {
                ci.ChangeCoordinateTypeAndReload((ChaFileDefine.CoordinateType)pick);
                AutoExport.Log("随机服装 → #" + pick + " " + OutfitName(pick));
            }
            catch (Exception e)
            {
                AutoExport.Log("[提示] 随机换装失败：" + e.Message);
                return -1;
            }
            return pick;
        }
    }
}
