using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace KKPEHeightLock
{
    public static partial class AutoExport
    {
        private sealed class FemaleSlot
        {
            public int Key;                 // dicObjectCtrl 的对象编号（运行时 key）
            public Studio.OCIChar Oci;
            public ArmFit Arms;
            public LimbFit Limbs;
            public LimbReference Reference;
            public ContactFit Contact;
            public bool Visible;            // 当前帧是否显示（眼睛图标）
            public bool InTimeline;         // 存在显隐轨道
        }

        // 仅用于日志。换卡按槽位初始显隐决定，不依赖动画轨道的种类。
        private static HashSet<Studio.ObjectCtrlInfo> VisibilityTargets(Studio.Studio studio, string scenePath)
        {
            var result = new HashSet<Studio.ObjectCtrlInfo>();
            try
            {
                var tracks = global::Timeline.Timeline.GetAllInterpolables(false);
                if (tracks != null)
                {
                    foreach (var item in tracks)
                    {
                        var track = item as global::Timeline.Interpolable;
                        if (track != null && track.id == "objectEnabled" && track.oci != null)
                            result.Add(track.oci);
                    }
                    return result;
                }
            }
            catch (Exception e) { Log("[时间轴] 读取显隐轨道失败：" + e.Message); }

            var revealed = TimelineReader.ReadRevealedObjects(scenePath);
            int index = 0;
            foreach (var kv in new SortedDictionary<int, Studio.ObjectCtrlInfo>(studio.dicObjectCtrl))
                if (revealed.Contains(index++)) result.Add(kv.Value);
            return result;
        }

        private static bool IsFemaleVisible(Studio.OCIChar oc)
        {
            if (oc == null) return false;
            try
            {
                var ci = oc.charInfo;
                if (ci != null && !ci.visibleAll) return false;
            }
            catch (Exception) { }
            try
            {
                var node = oc.treeNodeObject;
                if (node != null && !node.visible) return false;
            }
            catch (Exception) { }
            return true;
        }
        internal static IEnumerator ReplaceFemale(CardContext context)
        {
            var o = context.Options;
            string scenePath = context.ScenePath;
            // 必须在换人之前：KKPE 开着「Enable New Dynamic Bones」时，角色重建后的新动骨
            // 会被自动加进碰撞体影响列表 → 饰品头发被吸走。
            try { ColliderBindingFix.DisableAutoAttachNewBones(); }
            catch (Exception e) { Log("[提示] 关闭自动吸附新动骨失败：" + e.Message); }

            // 场景刚加载完时网格/材质还在构建，这时候 ChangeChara 会换不干净
            for (int i = 0; i < 6; i++) yield return null;

            Studio.Studio studio = null;
            try { studio = UnityEngine.Object.FindObjectOfType<Studio.Studio>(); }
            catch (Exception) { }
            if (studio == null) { Log("找不到 Studio 实例，跳过替换"); yield break; }

            var slots = new List<FemaleSlot>();
            try
            {
                if (studio.dicObjectCtrl != null)
                    foreach (var kv in studio.dicObjectCtrl)
                    {
                        var oc = kv.Value as Studio.OCIChar;
                        if (oc == null || oc.sex != 1 || oc.charInfo == null) continue;
                        bool visible = IsFemaleVisible(oc);
                        slots.Add(new FemaleSlot
                        {
                            Key = kv.Key, Oci = oc,
                            Visible = visible
                        });
                    }
            }
            catch (Exception e) { Log("枚举角色失败：" + e.Message); yield break; }
            slots.Sort(delegate(FemaleSlot a, FemaleSlot b) { return a.Key.CompareTo(b.Key); });

            var targets = slots.Exists(x => !x.Visible) ? VisibilityTargets(studio, scenePath) : null;
            int shownCount = 0, hiddenCount = 0, hiddenInTl = 0;
            for (int s = 0; s < slots.Count; s++)
            {
                if (slots[s].Visible) shownCount++;
                else
                {
                    hiddenCount++;
                    slots[s].InTimeline = targets.Contains(slots[s].Oci);
                    if (slots[s].InTimeline) hiddenInTl++;
                }
            }
            // 只剩隐藏角色也照样换：换装卡第一帧可能就是隐藏态，不换会露出场景原角色
            if (slots.Count == 0)
            {
                Log("[提示] 场景里没有 female，跳过替换");
                yield break;
            }

            // 主卡
            string main = string.IsNullOrEmpty(o.FemaleCard) ? null : o.FemaleCard;
            if (main != null && !File.Exists(main))
            {
                Log("[提示] 主角色卡文件不存在：" + main + "（当作没选）");
                main = null;
            }

            // 次卡池：丢掉不存在的路径，保持原顺序（顺序就是编号）
            var pool = new List<string>();
            if (o.SubCards != null)
                for (int i = 0; i < o.SubCards.Count; i++)
                {
                    string p = o.SubCards[i];
                    if (string.IsNullOrEmpty(p)) continue;
                    if (!File.Exists(p)) { Log("[提示] 次角色卡不存在，已跳过：" + p); continue; }
                    if (pool.Exists(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase))) continue;
                    pool.Add(p);
                }

            if (main == null && pool.Count == 0)
            {
                Log("[提示] 主角色卡和次角色卡都没选，跳过替换");
                yield break;
            }

            Log($"替换方案：{shownCount} 个显示 female"
                + (hiddenCount > 0 ? $" + {hiddenCount} 个隐藏角色（其中 {hiddenInTl} 个有显隐轨道）" : "")
                + $"，主卡={(main != null ? NameOf(main) : "（无）")}，"
                + $"次卡 {pool.Count} 张，顺序={(o.SubRandom ? "随机" : "数字优先")}");

            int done = 0, byMain = 0, bySub = 0, byHidden = 0;
            var swapped = new List<Studio.OCIChar>();
            var scenes = new List<BodySnap>();
            var cards = new List<BodySnap>();
            var hiddenTeeth = SceneVisibility.Read(studio, context.HiddenItemRenderers, context.HiddenTongues, o.InheritHiddenTeeth);
            int shownIndex = 0;

            // 读卡阶段已暂停在起始帧。换人、换装和校准都沿用它。
            Log($"[时序] 起始帧采样 t={ScenePlayerModule.TimelineTime:F6}");
            // Sample all originals at one rendered frame before any ChangeChara.
            if (o.CheckArmFlip || o.TestContactFit || o.LimbRetarget)
            {
                if ((o.LimbRetarget || o.CheckArmFlip) && string.Equals(Path.GetFileName(scenePath), "021.png", StringComparison.OrdinalIgnoreCase) &&
                    Mathf.Abs(ScenePlayerModule.TimelineDuration-32.13f)<0.001f)
                {
                    var left=slots.Find(x=>x.Key==414 && x.Oci.treeNodeObject.textName.Trim()=="F-Height 11");
                    var right=slots.Find(x=>x.Key==541 && x.Oci.treeNodeObject.textName.Trim()=="F-Height 60");
                    if (left!=null && right!=null)
                    {
                        var a=new LimbReference(left.Oci);
                        var b=new LimbReference(right.Oci);
                        if (a.Bind() && b.Bind())
                        {
                            var capture=LimbReference.Prepare(scenePath,new[]{a,b});
                            while(capture.MoveNext()) yield return capture.Current;
                            if(CancelRequested) yield break;
                            a.ArmsOnly=b.ArmsOnly=!o.LimbRetarget;
                            left.Reference=a;
                            right.Reference=b;
                        }
                    }
                }
                yield return new WaitForEndOfFrame();
                foreach (var original in slots)
                {
                    if (original.Reference==null && o.CheckArmFlip && (original.Visible || o.ReplaceHidden))
                        original.Arms = ArmFit.Capture(original.Oci, original.Key);
                    if ((o.LimbRetarget || original.Reference!=null) && (original.Visible || o.ReplaceHidden))
                        original.Limbs = LimbFit.Capture(original.Oci,original.Reference);
                    if (o.TestContactFit && original.Visible)
                        original.Contact = ContactFit.Capture(original.Oci, original.Key, o.HeadContactDistance, o.PelvisContactDistance);
                }
                yield return null;
            }

            if (o.ReuseOriginalSkin)
                foreach (var source in slots)
                    if (source.Visible || o.ReplaceHidden)
                    {
                        var edits = SkinMaterialCache.ExtractFrom(source.Oci);
                        if (edits.HasData) context.OriginalSkins[source.Oci] = edits;
                        Log($"[原皮肤] female obj={source.Key} 材质数={edits.Materials.Count} BodyOver={edits.BodyOver?.Length ?? 0}");
                    }

            foreach (var slot in slots)
            {
                // 停止：立刻中断，不再换后面的角色
                if (CancelRequested) { Log("[停止] 中断替换，剩余角色不再处理"); yield break; }
                // 暂停：只在角色与角色之间停，避免骨架处于半重建状态。
                // SetPhase 会写日志，只在进入暂停时写一次，否则每帧刷屏。
                if (Paused && !CancelRequested) SetPhase(AutoExport.PauseHint);
                while (Paused && !CancelRequested) yield return null;
                if (CancelRequested) { Log("[停止] 中断替换，剩余角色不再处理"); yield break; }
                if (!slot.Visible && !o.ReplaceHidden) continue;

                bool useMain;
                string card = _s.Distribution.PickRole(pool, main, shownIndex, slot.Visible, o.SubRandom, out useMain);
                if (slot.Visible) shownIndex++;
                string tag = useMain ? "主" : "次" + (pool.IndexOf(card) + 1);

                try
                {
                    var oci = slot.Oci;
                    var sceneBody = BodySnap.Capture(oci);
                    var arms = slot.Arms;
                    context.RestoreBpLinks += BpAutoTarget.CaptureLinks(oci);
                    SceneUncensorFix.BeforeReplacement(oci);
                    if (!ColliderBindingFix.HasPivots(oci.charInfo)) context.NewPivotCandidates.Add(oci);
                    StudioBoneCache.Invalidate(oci.charInfo);
                    oci.ChangeChara(card);
                    // 换人后 KKS 有时不会应用卡里的 addMove（每件饰品的位置/旋转/缩放），
                    // 饰品会全贴在父节点原点 → 头发糊在脸上，这里按卡重写一遍。
                    try { oci.charInfo.UpdateAccessoryMoveAllFromInfo(); }
                    catch (Exception e1) { Log("重算饰品变换失败：" + e1.Message); }
                    // 饰品槽显隐会被原角色/AccStateSync 继承，头发类饰品会被一起藏掉。
                    // 先全部显示，再按卡里记录的显隐还原。
                    ShowAllAccessories(oci);
                    var cardBody = BodySnap.Capture(oci);
                    BodySnap.Compose(oci, sceneBody, cardBody, o);
                    if (arms != null) context.Arms.Add(arms);
                    if (slot.Limbs != null) context.Limbs.Add(slot.Limbs);
                    if (slot.Contact != null) context.Contacts.Add(slot.Contact);
                    swapped.Add(oci);
                    if (hiddenTeeth != null && hiddenTeeth.Contains(oci)) context.HiddenTeeth.Add(oci);
                    scenes.Add(sceneBody);
                    cards.Add(cardBody);
                    if (!useMain && _s.FirstSubCard == null) _s.FirstSubCard = card;
                    done++;
                    if (slot.Visible)
                    {
                        if (useMain) byMain++; else bySub++;
                    }
                    else byHidden++;
                    Log($"  female(obj {slot.Key}){(slot.Visible ? "" : (slot.InTimeline ? "·隐藏/在timeline" : "·隐藏"))} ← [{tag}] {NameOf(card)}");
                }
                catch (Exception e) { Log($"替换出错 obj={slot.Key}：" + e); }
                yield return null;
            }

            // ChangeChara 内部的 Reload 是分帧收尾的：立刻写回的身材会被新卡数据盖掉，
            // 所以换完再补写 3 轮（每轮隔 2 帧）。
            for (int round = 0; round < 3; round++)
            {
                for (int i = 0; i < swapped.Count; i++)
                {
                    BodySnap.Compose(swapped[i], scenes[i], cards[i], o);
                }
                for (int f = 0; f < 2; f++) yield return null;
            }

            SceneVisibility.ApplyTeeth(context.HiddenTeeth);
            if (swapped.Count == 1 && slots.Count == 1) context.SingleReplacement = swapped[0];

            // 身材落定之后再记身高基准（骨架刚重建完读到的不是最终值）
            if (o.LockHeight)
                for (int i = 0; i < swapped.Count; i++) BodySnap.LockHeight(swapped[i]);

            // 乳量骨骼要逐帧压：KKPE/HSPE 的骨骼模块每帧回写，只在 Compose 里写一次会被盖掉
            for (int i = 0; i < swapped.Count; i++)
                BodySnap.LockBust(swapped[i], o.BustFromScene ? scenes[i] : null);

            Log($"替换完成：{done} 个 female（显示用主卡 {byMain} / 显示用次卡 {bySub} / 隐藏复用 {byHidden}）");

            // 乳量复刻到底抄了哪些东西 —— 滑块数值一样但胸不一样时，答案通常在这行
            if (o.BustFromScene && scenes.Count > 0)
            {
                var s0 = scenes[0];
                int nb = s0.bustBoneScale != null ? s0.bustBoneScale.Count : 0;
                int np = s0.bustPhysics != null ? s0.bustPhysics.Count : 0;
                Log($"[乳量] 取自场景：滑块 10 项 + 乳晕 + bust 骨骼 {nb} 根 + 物理参数 {np} 项"
                    + (nb == 0 && np == 0 ? "（没读到骨骼/物理，只复刻了滑块和乳晕）" : ""));
            }
        }

        /// <summary>
        /// 换人后把所有饰品槽恢复成「显示」，再按衣服状态和卡里的隐藏标记收一遍。
        /// 不少角色卡把头发做成饰品，不打开的话换人后就是光头。
        /// </summary>
        private static void ShowAllAccessories(Studio.OCIChar oci)
        {
            try
            {
                var ci = oci != null ? oci.charInfo : null;
                if (ci == null) return;

                var coord = ci.nowCoordinate;
                var acc = coord != null ? coord.accessory : null;
                var parts = acc != null ? acc.parts : null;

                // 1) 先全部显示（解决「饰品当头发」的卡换人后变光头）
                ci.SetAccessoryStateAll(true);

                // 2) 再按当前衣服状态收一遍：上衣半脱时挂在衣服上的饰品要跟着藏
                string sync = ApplyClothingStateToAccessories(ci);

                // 3) 卡片自己标了「隐藏」的槽，按卡还原
                int hidden = 0;
                if (parts != null)
                {
                    for (int i = 0; i < parts.Length; i++)
                    {
                        var part = parts[i];
                        if (part == null) continue;
                        if (Convert.ToInt32(part.hideCategory) == 0) continue;
                        try { ci.SetAccessoryState(i, false); hidden++; }
                        catch (Exception) { }
                    }
                }

                Log($"换人后饰品处理：全部显示 → {sync} → 按卡还原隐藏 {hidden} 个（共 {(parts != null ? parts.Length : 0)} 槽）");
            }
            catch (Exception e) { Log("[提示] 显示全部饰品失败：" + e.Message); }
        }

        private const string SyncId = "madevil.kk.ass";
        private const string StatesId = "Accessory_States";
        private static bool _reportedMissingSync, _reportedConflict;
        private static readonly Lazy<bool> StatesInstalled = new Lazy<bool>(() => Installed("KKS_Accessory_States.dll"));
        private static readonly Lazy<bool> SyncInstalled = new Lazy<bool>(() => Installed("KKS_AccStateSync.dll"));

        // HF's Accessory States 1.6 is filtered out of CharaStudio by BepInProcess.
        // Discover installations once without loading either assembly into Studio.
        private static bool Installed(string file)
        {
            try
            {
                foreach (var path in Directory.EnumerateFiles(BepInEx.Paths.PluginPath, file, SearchOption.AllDirectories))
                    if (string.Equals(Path.GetFileName(path), file, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return false;
        }

        // Read only the existing extended-data keys. Never deserialize or apply plugin rules here.
        private static bool HasAccessoryData(ChaControl ci)
        {
            if (ci == null) return false;
            var api = Type.GetType("ExtensibleSaveFormat.ExtendedSave, KKS_ExtensibleSaveFormat", false);
            if (api == null) return false;
            try
            {
                return HasRules(ci.nowCoordinate, typeof(ChaFileCoordinate)) || HasRules(ci.chaFile, typeof(ChaFile));
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogDebug("饰品扩展数据检测失败 " + e.GetBaseException().Message);
                return false;
            }

            bool HasRules(object card, Type type)
            {
                if (card == null) return false;
                var read = api.GetMethod("GetExtendedDataById", new[] { type, typeof(string) });
                foreach (string id in new[] { SyncId, StatesId })
                {
                    var data = read?.Invoke(null, new[] { card, id });
                    if (data == null || !(data.GetType().GetField("data")?.GetValue(data) is IDictionary values)) continue;
                    foreach (var key in new[] { "TriggerPropertyList", "CoordinateData" })
                        if (values[key] is byte[] bytes && bytes.Length > 0) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// 按「当前衣服状态」重算各饰品槽的显隐。
        /// 返回同步结果，零个匹配槽不代表插件未加载。
        /// </summary>
        private static string ApplyClothingStateToAccessories(ChaControl ci)
        {
            try
            {
                var plugins = BepInEx.Bootstrap.Chainloader.PluginInfos;
                bool loaded = plugins.TryGetValue(SyncId, out var plugin) && plugin.Instance != null;
                bool hasStates = plugins.ContainsKey(StatesId) || StatesInstalled.Value;
                bool sync = loaded || SyncInstalled.Value;
                if (hasStates && sync && !_reportedConflict)
                {
                    Log("[饰品] 检测到 AccStateSync 和 Accessory States 同时安装，两个插件声明不兼容");
                    _reportedConflict = true;
                }
                if (!loaded)
                {
                    if (hasStates) return "已检测到 Accessory States";
                    if (sync) return "AccStateSync 已安装，工作室未加载";
                    if (!_reportedMissingSync && HasAccessoryData(ci))
                    {
                        Log("[饰品] 卡片含饰品联动数据，未检测到 AccStateSync 或 Accessory States，仍按卡还原隐藏槽");
                        _reportedMissingSync = true;
                    }
                    return "按卡处理";
                }
                var t = plugin.Instance.GetType();

                // ---- 2) 拿这个角色的状态控制器
                object ctrl = null;
                var mGet = t.GetMethod("GetController",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (mGet != null)
                {
                    try { ctrl = mGet.Invoke(null, new object[] { ci }); }
                    catch (Exception e) { Log("[提示] AccStateSync.GetController 抛错：" + e.Message); }
                }
                else Log("[提示] AccStateSync 里没有 GetController 方法");

                // 兜底：控制器本身就是挂在角色身上的 MonoBehaviour，直接按类型名找（含子物体）
                if (ctrl == null)
                {
                    var comps = ci.GetComponentsInChildren<MonoBehaviour>(true);
                    for (int i = 0; i < comps.Length; i++)
                    {
                        var c = comps[i];
                        if (c == null) continue;
                        if (c.GetType().Name == "AccStateSyncController") { ctrl = c; break; }
                    }
                }
                if (ctrl == null)
                {
                    Log("[提示] 这个角色身上没有 AccStateSync 控制器（插件没对它生效），跳过按衣服状态同步");
                    return "AccStateSync 无角色控制器";
                }

                var ct = ctrl.GetType();
                const BindingFlags Inst =
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

                // ---- 3) 触发系统没开的话同步是空转，先确保它是开的
                var fTrigger = ct.GetField("TriggerEnabled", Inst);
                if (fTrigger != null && fTrigger.FieldType == typeof(bool) &&
                    !(bool)fTrigger.GetValue(ctrl))
                {
                    fTrigger.SetValue(ctrl, true);
                    Log("[提示] AccStateSync 触发系统原本是关的，已临时打开");
                }

                // ---- 4) 按 AccStateSync 的 TriggerPropertyList 自己算每个饰品槽的显隐。
                // 规则 = { Coordinate, Slot, RefKind, RefState, Visible, Priority }：
                // RefKind 是衣服部件编号，RefState 是该部件状态；当前部件状态等于 RefState
                // 时这条生效，同一个槽多条生效时取 Priority 最大的。
                var states = ci.fileStatus != null ? ci.fileStatus.clothesState : null;
                if (states == null) return "AccStateSync 无服装状态";

                int curCoord = -1;
                try
                {
                    var fs = ci.fileStatus;
                    var pr = fs != null ? fs.GetType().GetProperty("coordinateType") : null;
                    if (pr != null) curCoord = Convert.ToInt32(pr.GetValue(fs, null));
                }
                catch (Exception) { }

                var fList = ct.GetField("TriggerPropertyList", Inst);
                var raw = fList != null ? fList.GetValue(ctrl) as IEnumerable : null;
                if (raw == null)
                {
                    Log("[提示] 拿不到 AccStateSync 的 TriggerPropertyList，饰品无法按衣服状态收");
                    return "AccStateSync 规则表不可用";
                }

                // 按槽位归堆（只留当前服装槽的规则）
                var bySlot = new Dictionary<int, List<object>>();
                int total = 0;
                foreach (var p in raw)
                {
                    if (p == null) continue;
                    total++;
                    try
                    {
                        var pt = p.GetType();
                        int coord = Convert.ToInt32(pt.GetProperty("Coordinate").GetValue(p, null));
                        if (curCoord >= 0 && coord != curCoord) continue;
                        int slot = Convert.ToInt32(pt.GetProperty("Slot").GetValue(p, null));
                        List<object> lst;
                        if (!bySlot.TryGetValue(slot, out lst)) { lst = new List<object>(); bySlot[slot] = lst; }
                        lst.Add(p);
                    }
                    catch (Exception) { }
                }

                int changed = 0, hiddenCount = 0;
                var sb = new System.Text.StringBuilder();
                foreach (var kv in bySlot)
                {
                    int slot = kv.Key;
                    object best = null;
                    int bestPri = int.MinValue;
                    foreach (var p in kv.Value)
                    {
                        try
                        {
                            var pt = p.GetType();
                            int refKind = Convert.ToInt32(pt.GetProperty("RefKind").GetValue(p, null));
                            int refState = Convert.ToInt32(pt.GetProperty("RefState").GetValue(p, null));
                            if (refKind < 0 || refKind >= states.Length) continue;
                            if (states[refKind] != refState) continue;      // 这条规则对当前状态不适用
                            int pri = Convert.ToInt32(pt.GetProperty("Priority").GetValue(p, null));
                            if (pri > bestPri) { bestPri = pri; best = p; }
                        }
                        catch (Exception) { }
                    }
                    if (best == null) continue;

                    bool visible = (bool)best.GetType().GetProperty("Visible").GetValue(best, null);
                    try
                    {
                        ci.SetAccessoryState(slot, visible);
                        changed++;
                        if (!visible) hiddenCount++;
                        // 只把前 10 个槽的结果写进日志，方便对面板
                        if (slot < 10) sb.Append(" 槽" + (slot + 1) + "=" + (visible ? "on" : "off"));
                    }
                    catch (Exception) { }
                }

                // 界面上那一排开关也对齐一下（纯 UI）
                var mSync = ct.GetMethod("SyncAllAccToggle", Inst);
                if (mSync != null)
                {
                    try { mSync.Invoke(ctrl, new object[] { "AutoExport" }); }
                    catch (Exception) { }
                }

                Log("[饰品] 规则表共 " + total + " 条，按当前衣服状态生效 " + changed
                    + " 个槽（藏起 " + hiddenCount + " 个，服装槽 #" + curCoord + "）"
                    + (sb.Length > 0 ? "：" + sb.ToString() : ""));
                return changed > 0 ? $"AccStateSync 同步 {changed} 槽" : "AccStateSync 已加载，本次同步 0 槽";
            }
            catch (Exception e)
            {
                Log("[提示] 按衣服状态同步饰品失败：" + e.GetType().Name + " " + e.Message);
                return "AccStateSync 同步异常";
            }
        }

        /// <summary>
        /// 摘掉「衣服动骨」上引用的场景独立碰撞体（[J694] Dynamic Bone Collider 之类）。
        /// 不碰动骨本身：只断吸附，衣服照常摆动，角色自己的碰撞体保留，所以不穿模。
        /// </summary>
        internal static int DetachClothColliders()
        {
            return ClothColliderDetach.DetachAll(CollectFemaleControls());
        }

        /// <summary>
        /// 放大「角色自身」碰撞体（骨盆/大腿/小腿）半径，治裙子插进腿里。
        /// factor = 1 不处理；boneFilter = 逗号分隔的骨骼关键字（空 = kosi,thigh,leg）。
        /// </summary>
        internal static int ScaleBodyColliders(float factor, string boneFilter)
        {
            return BodyColliderScale.ApplyAll(CollectFemaleControls(), factor, boneFilter);
        }

        private static List<ChaControl> CollectFemaleControls()
        {
            var chars = CollectFemales();
            var ctrls = new List<ChaControl>();
            for (int i = 0; i < chars.Count; i++)
            {
                var ci = chars[i] != null ? chars[i].charInfo : null;
                if (ci != null) ctrls.Add(ci);
            }
            return ctrls;
        }

        /// <summary>
        /// 收集要应用服装 / 体型的 female（含隐藏角色：换装卡里它们会入场，
        /// 必须同一套衣服、同一套体型）。
        /// </summary>
        private static List<Studio.OCIChar> CollectFemales()
        {
            var list = new List<Studio.OCIChar>();
            try
            {
                var studio = UnityEngine.Object.FindObjectOfType<Studio.Studio>();
                if (studio == null || studio.dicObjectCtrl == null) return list;
                foreach (var kv in studio.dicObjectCtrl)
                {
                    var oc = kv.Value as Studio.OCIChar;
                    if (oc == null || oc.sex != 1 || oc.charInfo == null) continue;
                    list.Add(oc);
                }
            }
            catch (Exception e) { Log("枚举角色失败：" + e.Message); }
            return list;
        }

        /// <summary>
        /// 应用服装预设 + 部件脱衣状态。
        /// 顺序有讲究：SetCoordinateInfo 会把 shapeValueBody 冲回套装默认值，所以先存身材快照、
        /// 设完服装再按快照写回。部件状态在一个循环里批量设，避免每设一次重建一遍网格。
        /// </summary>
        internal static IEnumerator ApplyClothes(ExportOptions o)
        {
            bool wantOutfit = o.Outfit >= 0 || o.Outfit == -2;   // -2 = 随机
            bool wantParts = false;
            if (o.ClothesParts != null)
                for (int i = 0; i < o.ClothesParts.Length; i++)
                    if (o.ClothesParts[i] >= 0) { wantParts = true; break; }
            if (!wantOutfit && !wantParts) yield break;

            var chars = CollectFemales();
            if (chars.Count == 0)
            {
                Log("[提示] 场景里没有 female，跳过服装设置");
                yield break;
            }

            var snaps = new List<BodySnap>();
            for (int i = 0; i < chars.Count; i++) snaps.Add(BodySnap.Capture(chars[i]));

            // 等 ChangeChara 的 Reload 落地：这期间调 SetCoordinateInfo 会静默失败
            // （不抛异常、也不换装），实测 12 帧约 0.2s 足够。
            for (int f = 0; f < 12; f++) yield return null;

            int nCoord = 0, nParts = 0, nCoordFail = 0;
            var picked = new List<string>();
            for (int i = 0; i < chars.Count; i++)
            {
                // 停止 / 暂停也在角色之间生效（和替换 female 同样的语义）
                if (CancelRequested) { Log("[停止] 中断换装，剩余角色不再处理"); yield break; }
                if (Paused && !CancelRequested) SetPhase(AutoExport.PauseHint);
                while (Paused && !CancelRequested) yield return null;
                if (CancelRequested) { Log("[停止] 中断换装，剩余角色不再处理"); yield break; }

                var oc = chars[i];
                if (wantOutfit)
                {
                    // 挑槽位（随机时只挑「卡片里真的有衣服」的槽，挑到空槽会变裸体）
                    int slot = o.Outfit;
                    string pickDesc = null;
                    try
                    {
                        if (slot == -2)
                        {
                            var slots = OutfitCatalog.AvailableOutfits(oc.charInfo);
                            if (slots.Count == 0)
                                Log("[提示] 读不出可用服装槽位（角色卡可能还在加载），退回 #0 私服");
                            slot = (slots.Count > 0)
                                ? slots[UnityEngine.Random.Range(0, slots.Count)]
                                : 0;
                            pickDesc = "#" + slot + " " + OutfitCatalog.OutfitName(slot);
                        }
                    }
                    catch (Exception e) { Log("挑选服装槽失败：" + e.Message); }

                    // 切槽。yield 不能放在 try/catch 里（C# 限制），所以拆开写
                    bool switched = true;
                    try { oc.SetCoordinateInfo((ChaFileDefine.CoordinateType)slot, true); }
                    catch (Exception e2) { Log("切换套装失败：" + e2.Message); switched = false; }
                    yield return null;

                    // ChangeCoordinateType 失败时不抛异常，只能看 coordinateType 有没有变
                    if (switched) switched = CoordinateIs(oc, slot);
                    if (!switched)
                    {
                        try { oc.SetCoordinateInfo((ChaFileDefine.CoordinateType)slot, true); }
                        catch (Exception) { }
                        yield return null;
                        switched = CoordinateIs(oc, slot);
                    }

                    if (!switched)
                    {
                        nCoordFail++;
                        Log("[提示] 服装槽 #" + slot + " 切换没生效（重试后仍失败）");
                    }
                    else
                    {
                        if (pickDesc != null) picked.Add(pickDesc);
                        nCoord++;
                    }
                }
                if (wantParts)
                {
                    for (int p = 0; p < o.ClothesParts.Length; p++)
                    {
                        int st = o.ClothesParts[p];
                        if (st < 0) continue;
                        try
                        {
                            oc.SetClothesState(p, (byte)st);
                            nParts++;
                        }
                        catch (Exception e) { Log("设置部件状态失败：" + e.Message); }
                    }
                }
                yield return null;
            }

            if (nCoord > 0)
            {
                if (o.Outfit == -2)
                    Log("已随机切换服装预设（" + nCoord + " 个 female）：" + string.Join("、", picked.ToArray()));
                else
                    Log("已切换服装预设 #" + o.Outfit + "（" + nCoord + " 个 female）");
            }
            if (nParts > 0) Log("已设置部件状态 " + nParts + " 处");
            if (nCoordFail > 0)
                Log($"[提示] {nCoordFail} 个角色的服装槽切换失败（已重试一次，仍没生效）");

            // 换装会分帧重建网格，等收尾后按「换装前快照」还原体型 + 乳量
            // （写两遍，防止 SetCoordinateInfo 内部的刷新覆盖）。
            for (int f = 0; f < 6; f++) yield return null;
            for (int i = 0; i < chars.Count; i++)
                if (snaps[i] != null) BodySnap.Compose(chars[i], snaps[i], snaps[i], o);

            for (int f = 0; f < 3; f++) yield return null;
            for (int i = 0; i < chars.Count; i++)
                if (snaps[i] != null) BodySnap.Compose(chars[i], snaps[i], snaps[i], o);

            Log("[体型] 换装后按换装前快照还原（shape + 乳量）");

        }

        /// <summary>角色当前的服装槽位是不是 slot。读不到时按 true 处理，避免误报失败。</summary>
        private static bool CoordinateIs(Studio.OCIChar oc, int slot)
        {
            try
            {
                if (oc == null || oc.charInfo == null || oc.charInfo.fileStatus == null) return true;
                return oc.charInfo.fileStatus.coordinateType == slot;
            }
            catch (Exception) { return true; }
        }

        private static IEnumerator ConcatVideos(List<string> files, string output, bool hevc, Action<bool> done)
        {
            done(false);
            string ffmpeg = ProcRunner.Ffmpeg();
            if (string.IsNullOrEmpty(ffmpeg)) { Log("找不到 ffmpeg，无法合并"); yield break; }

            string listPath = Path.Combine(Path.GetDirectoryName(output),
                "concat_" + DateTime.Now.ToString("HHmmss") + ".txt");
            var sb = new StringBuilder();
            for (int i = 0; i < files.Count; i++)
            {
                if (!File.Exists(files[i])) { Log("合并缺少片段：" + files[i]); yield break; }
                sb.AppendLine("file '" + files[i].Replace("'", "'\\''") + "'");
            }
            try { File.WriteAllText(listPath, sb.ToString(), new UTF8Encoding(false)); }
            catch (Exception e) { Log("写合并列表失败：" + e.Message); yield break; }

            string args = "-y -hide_banner -loglevel error -f concat -safe 0 -i " + ProcRunner.Quote(listPath)
                        + " -c copy -movflags +faststart " + ProcRunner.Quote(output);
            bool ok = false;
            IEnumerator run = ProcRunner.Run(ffmpeg, args, delegate(bool r) { ok = r; });
            while (run.MoveNext()) yield return run.Current;

            if (!ok || !Files.IsMp4Finalized(output, hevc))
            {
                Log("直接拼接失败，改用重编码合并…");
                try { if (File.Exists(output)) File.Delete(output); } catch (Exception) { }
                string args2 = "-y -hide_banner -loglevel error -f concat -safe 0 -i " + ProcRunner.Quote(listPath)
                             + (hevc ? " -c:v libx265 -tag:v hvc1" : " -c:v libx264")
                             + " -preset medium -crf 16 -pix_fmt yuv420p"
                             + " -movflags +faststart " + ProcRunner.Quote(output);
                bool ok2 = false;
                IEnumerator run2 = ProcRunner.Run(ffmpeg, args2, delegate(bool r) { ok2 = r; });
                while (run2.MoveNext()) yield return run2.Current;
                ok = ok2;
            }

            try { File.Delete(listPath); } catch (Exception) { }
            done(ok && Files.IsMp4Finalized(output, hevc));
        }

        /// <summary>日志里那一行「后期：…」。现在只有 ReShade 实时一条路。</summary>
        private static string DescribeFx(ExportOptions o)
        {
            var bits = new List<string>();
            if (o.FadeSeconds > 0f) bits.Add("淡入淡出 " + F(o.FadeSeconds) + "s（直出，不后期）");
            bits.Add("ReShade 实时（泛光/暗角用 ReShade 面板里的当前值，插件不改预设）");
            bits.Add("截图=Reshade");
            bits.Add("后期=跳过（直接出片，不重编码）");
            return string.Join("，", bits.ToArray());
        }

        private static string F(float v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
