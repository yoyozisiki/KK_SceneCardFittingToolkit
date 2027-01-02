using System;
using Binding = BepInEx.Configuration.ConfigEntry<BepInEx.Configuration.KeyboardShortcut>;
using System.IO;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>角色卡、全局皮肤和导出设置页。</summary>
    public static partial class AutoExportPanel
    {
        private static void DistanceRow(string label, BepInEx.Configuration.ConfigEntry<float> setting)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T(label), _label, GUILayout.Width(132), GUILayout.Height(28));
            FloatField(setting, 68, "0.000");
            float current = setting.Value;
            float next = GUILayout.HorizontalSlider(current, 0f, 10f,
                GUILayout.Width(150), GUILayout.Height(20));
            if (Math.Abs(next - current) >= 0.0005f)
                setting.Value = Mathf.Round(next * 1000f) / 1000f;
            GUILayout.EndHorizontal();
        }

        // 0~3 对上 CoordinateType 的私服/泳装/睡衣/浴衣，4~6 是 mod 扩出来的槽位。
        // 最后一项「随机」= 每个 female 从自己卡片里真有衣服的槽位里挑一套。
        // 译文缓存：语言切换后重建一次，别每帧 new 数组。
        private static string[] _outfitNames;
        private static int _outfitNamesVer = -1;
        private static string[] OutfitNames
        {
            get
            {
                if (_outfitNames == null || _outfitNamesVer != L10n.Version)
                {
                    _outfitNamesVer = L10n.Version;
                    _outfitNames = new[]
                    {
                        L10n.T("不改变"), L10n.T("私服"), L10n.T("泳装"), L10n.T("睡衣"),
                        L10n.T("浴衣"), L10n.T("校内"), L10n.T("体操"), L10n.T("社团"),
                        L10n.T("随机（从已有服饰里挑）")
                    };
                }
                return _outfitNames;
            }
        }

        /// <summary>Outfit 值 → 下拉框下标（-2 随机 排在最后）。</summary>
        private static int OutfitToIndex(int v)
        {
            var names = OutfitNames;
            if (v == -2) return names.Length - 1;
            return Mathf.Clamp(v + 1, 0, names.Length - 2);
        }

        /// <summary>下拉框下标 → Outfit 值。</summary>
        private static int IndexToOutfit(int i)
        {
            var names = OutfitNames;
            return (i >= names.Length - 1) ? -2 : (i - 1);
        }

        /// <summary>分段按钮：选中（当前生效）的那个刷成绿色，一眼能看出现在用的是哪种。</summary>
        private static void DrawSegButton(string text, bool active, float width, Action onClick)
        {
            var oldBg = GUI.backgroundColor;
            if (active) GUI.backgroundColor = new Color(0.15f, 0.75f, 0.30f, 1f);
            if (GUILayout.Button((active ? "● " : "") + text, _btn,
                    GUILayout.Width(width), GUILayout.Height(26)))
                onClick();
            GUI.backgroundColor = oldBg;
        }
        private static readonly Vector2[] Scroll = new Vector2[5];
        private static Texture2D _previewTex;
        private static string _previewPath;

        private static void DrawSettings(float height)
        {
            GUILayout.BeginVertical(_panel);
            Scroll[_tab] = GUILayout.BeginScrollView(Scroll[_tab], false, true,
                GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, GUILayout.Height(height - 16f));
            if (_tab == 1) DrawCharacters();
            else if (_tab == 2) DrawSkin();
            else if (_tab == 3)
            {
                DrawExport();
                GUILayout.Space(12);
                DrawHideRules();
            }
            else DrawShortcuts();
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            // Studio 相机可能先收到滚轮事件，每帧只在重绘时补读一次。
            if (!_popupOpen && Event.current.type == EventType.Repaint &&
                new Rect(8, 60, _rect.width - 16, height).Contains(Event.current.mousePosition))
                Scroll[_tab].y = Mathf.Max(0, Scroll[_tab].y - Input.mouseScrollDelta.y * 40);
        }

        private static void DrawCharacters()
        {
            GUILayout.Label(L10n.T("替换角色卡"), _section);
            GUILayout.Space(4);

            string card = CardPool.Main;
            var subs = CardPool.Subs;

            GUILayout.BeginHorizontal();
            DrawCardPreview();
            GUILayout.Space(8);
            GUILayout.BeginVertical();
            GUILayout.Label(L10n.T("主角色卡（只换第一个 female）"), _labelSm);
            // 走 PathFix：cfg 里的 `\a` 会被 BepInEx 当成 BEL 读回来，
            // 直接喂给 Path.GetFileNameWithoutExtension 会抛 Illegal characters in path，
            // 整个面板就黑掉（v2.0.2 修复）。
            GUILayout.Label(string.IsNullOrEmpty(card) ? L10n.T("(未选择)") : SafeFileName(card), _labelBold);
            GUILayout.Label(string.IsNullOrEmpty(card)
                ? L10n.T("不选 = 全部按次角色卡替换")
                : ShortPath(card), _labelSm);
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L10n.T("选择主角色卡…"), _btn, GUILayout.Width(140), GUILayout.Height(28)))
                ConfigPanel.PickCardForExport();
            if (!string.IsNullOrEmpty(card)
                && GUILayout.Button(L10n.T("清除"), _btn, GUILayout.Width(60), GUILayout.Height(28)))
                CardPool.ClearMain();
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            HLine();

            GUILayout.Label(L10n.T("次角色卡") + "  (" + subs.Count + ")", _labelBold);

            // 替换顺序：两个分段按钮，当前生效的高亮 —— 用下拉框太不显眼，容易以为没做
            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("替换顺序"), _label, GUILayout.Width(64));
            DrawSegButton(L10n.T("数字优先"), !CardPool.RandomOrder, 96f,
                delegate { CardPool.RandomOrder = false; });
            DrawSegButton(L10n.T("随机"), CardPool.RandomOrder, 76f,
                delegate { CardPool.RandomOrder = true; });
            GUILayout.EndHorizontal();

            GUILayout.Label(CardPool.RandomOrder
                ? L10n.T("均匀随机，每张场景只统计首张次卡")
                : L10n.T("数字优先：按次卡编号 1、2、3… 依次替换"), _labelSm);

            GUILayout.Label(SubCardsPreview(), _labelSm);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L10n.T("选择次角色卡…"), _btn, GUILayout.Width(140), GUILayout.Height(28)))
                ConfigPanel.PickSubCards();
            if (subs.Count > 0
                && GUILayout.Button(L10n.T("清空"), _btn, GUILayout.Width(60), GUILayout.Height(28)))
                CardPool.ClearSubs();
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            Cfg.ExportReplaceFemale.Value = GUILayout.Toggle(
                Cfg.ExportReplaceFemale.Value,
                L10n.T("  替换所有 female（保留 male）"), _toggle, GUILayout.Height(28));
            HLine();

            GUILayout.Label(L10n.T("体型来源：选中 = 场景原角色，未选中 = 角色卡"), _labelSm);
            GUILayout.BeginHorizontal();
            Cfg.ExportShapeFromScene.Value = GUILayout.Toggle(
                Cfg.ExportShapeFromScene.Value, L10n.T("  体型滑块"), _toggle,
                GUILayout.Width(128), GUILayout.Height(28));
            Cfg.ExportBustFromScene.Value = GUILayout.Toggle(
                Cfg.ExportBustFromScene.Value, L10n.T("  乳量+骨骼"), _toggle,
                GUILayout.Width(128), GUILayout.Height(28));
            Cfg.ExportBoneFromScene.Value = GUILayout.Toggle(
                Cfg.ExportBoneFromScene.Value, L10n.T("  骨架类型"), _toggle,
                GUILayout.Width(128), GUILayout.Height(28));
            GUILayout.EndHorizontal();

            Cfg.FixBustAttraction.Value = GUILayout.Toggle(Cfg.FixBustAttraction.Value,
                L10n.T("  胸部碰撞修复"), _toggle, GUILayout.Height(28));
            Cfg.TestContactFit.Value = GUILayout.Toggle(Cfg.TestContactFit.Value,
                L10n.T("  双点对位"), _toggle, GUILayout.Height(28));
            if (Cfg.TestContactFit.Value)
            {
                DistanceRow("头部触发距离", Cfg.HeadContactDistance);
                DistanceRow("骨盆触发距离", Cfg.PelvisContactDistance);
                foreach (var status in ContactFit.Status)
                    GUILayout.Label(status, _labelSm);
            }
            Cfg.LimbRetarget.Value = GUILayout.Toggle(Cfg.LimbRetarget.Value,
                L10n.T("  女性四肢姿态继承"), _toggle, GUILayout.Height(28));
            Cfg.ExportArmCheck.Value = GUILayout.Toggle(Cfg.ExportArmCheck.Value,
                L10n.T("  手臂/手腕翻转矫正"), _toggle, GUILayout.Height(28));

            Cfg.ExportLockHeight.Value = GUILayout.Toggle(
                Cfg.ExportLockHeight.Value,
                L10n.T("  锁定身高 cf_n_height"), _toggle, GUILayout.Width(240), GUILayout.Height(28));

            HLine();

            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("服装预设"), _label, GUILayout.Width(78));
            Dropdown("outfit", 150f, OutfitNames,
                OutfitToIndex(Cfg.ExportOutfit.Value),
                delegate(int i) { Cfg.ExportOutfit.Value = IndexToOutfit(i); });
            GUILayout.Label(Cfg.ExportOutfit.Value == -2
                ? L10n.T("每人都从自己有的套装里随机")
                : L10n.T("不改 = 保留场景原服装"), _labelSm);
            GUILayout.EndHorizontal();

            DrawPartsRows();
            HLine();

            // 裙子/腿穿模：放大角色自身碰撞体半径（放最下面，前面都是常用项）
            GUILayout.Label(L10n.T("裙子/腿穿模"), _labelBold);
            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("腿部碰撞体"), _label, GUILayout.Width(96), GUILayout.Height(24));
            FloatField(Cfg.ExportSkirtColliderScale, 58);
            GUILayout.Label("× " + L10n.T("半径，1 = 不处理"), _labelSm, GUILayout.Height(24));
            // 文本框旁边再来个滑条：输入框万一被输入法/焦点问题挡住，拖也能调
            float sk = Cfg.ExportSkirtColliderScale.Value;
            float skNew = GUILayout.HorizontalSlider(sk, 1f, 3f,
                GUILayout.Width(150), GUILayout.Height(20));
            if (Math.Abs(skNew - sk) > 0.005f)
                Cfg.ExportSkirtColliderScale.Value = Mathf.Round(skNew * 100f) / 100f;
            GUILayout.Label(sk.ToString("0.00"), _labelSm, GUILayout.Width(44), GUILayout.Height(24));
            GUILayout.EndHorizontal();
            GUILayout.Label(L10n.T("放大骨盆/大腿/小腿碰撞体，治裙子插进腿里（1.3~1.6 常见有效）"),
                _labelSm);
        }

        private static void DrawSkin()
        {
            GUILayout.Label(L10n.T("全局皮肤"), _section);
            bool original = Cfg.ExportOriginalSkin.Value = GUILayout.Toggle(
                Cfg.ExportOriginalSkin.Value, L10n.T("  复用原皮肤"), _toggle, GUILayout.Height(28));
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !original;
            var path = PathFix.Read(Cfg.ExportGlobalSkinCard.Value);
            GUILayout.Label(string.IsNullOrEmpty(path) ? L10n.T("(未选择)") : ShortPath(path), _label);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L10n.T("选择皮肤模板…"), _btn, GUILayout.Width(170), GUILayout.Height(28)))
                ConfigPanel.PickSkinCard();
            if (GUILayout.Button(L10n.T("清除"), _btn, GUILayout.Width(80), GUILayout.Height(28)))
                Cfg.ExportGlobalSkinCard.Value = "";
            GUILayout.EndHorizontal();
            GUI.enabled = enabled;
            Cfg.ExportAuditSkin.Value = GUILayout.Toggle(Cfg.ExportAuditSkin.Value,
                L10n.T("录制前检查皮肤亮度并写入日志"), _toggle, GUILayout.Height(28));
            HLine();
            DrawMaterialSettings();
            HLine();
            Cfg.ExportShoeLegSkin.Value = GUILayout.Toggle(Cfg.ExportShoeLegSkin.Value,
                L10n.T("鞋袜独立腿部材质跟随全局皮肤"), _toggle, GUILayout.Height(28));
            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("尾巴和腰饰透明度"), _label, GUILayout.Width(165));
            FloatField(Cfg.ExportWaistAlpha, 60);
            GUILayout.Label(L10n.T("0 全透明，1 保持原样"), _labelSm);
            GUILayout.EndHorizontal();
            HLine();
            // male 半透明：总开关关掉就完全不碰 male 材质；打开才用数值（0 = 不处理，越小越透）
            GUILayout.BeginHorizontal();
            Cfg.ExportMaleAlphaEnabled.Value = GUILayout.Toggle(
                Cfg.ExportMaleAlphaEnabled.Value, L10n.T("  male 半透明"), _toggle,
                GUILayout.Width(140), GUILayout.Height(28));
            bool maleOn = Cfg.ExportMaleAlphaEnabled.Value;
            bool maleOldEnabled = GUI.enabled;
            GUI.enabled = maleOn;
            float maleA = Cfg.ExportMaleAlpha.Value;
            float maleNew = GUILayout.HorizontalSlider(maleA, 0f, 1f,
                GUILayout.Width(160), GUILayout.Height(20));
            if (Math.Abs(maleNew - maleA) > 0.001f)
                Cfg.ExportMaleAlpha.Value = maleNew;
            GUILayout.Label(!maleOn
                    ? L10n.T("不启用")
                    : (maleA < 0.01f ? L10n.T("不处理") : maleA.ToString("0.00")),
                _labelSm, GUILayout.Width(64), GUILayout.Height(24));
            GUI.enabled = maleOldEnabled;
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("光照下限"), _label, GUILayout.Width(96));
            FloatField(Cfg.ExportMinCharLight, 58);
            GUILayout.Label(L10n.T("光照上限"), _label, GUILayout.Width(96), GUILayout.Height(24));
            FloatField(Cfg.ExportClampCharLight, 58);
            GUILayout.Label(L10n.T("仅全局皮肤时生效，0 = 不处理"), _labelSm, GUILayout.Height(24));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("P-MODMAP 点光上限"), _label, GUILayout.Width(190));
            FloatField(Cfg.ExportModMapLightMax, 58);
            GUILayout.Label(L10n.T("0 = 不处理"), _labelSm);
            GUILayout.EndHorizontal();
        }

        private static string _hideStatus = "";

        private static void DrawShortcut(string action, Binding key, bool showReplace = false)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T(action), _label, GUILayout.Width(280), GUILayout.Height(32));
            bool active = ShortcutEditor.Editing(key);
            if (GUILayout.Button(active ? L10n.T("请按新键…") : ShortcutEditor.Label(key),
                    active ? _btnAccent : _btn, GUILayout.Width(225), GUILayout.Height(32)))
                ShortcutEditor.Begin(key);
            if (GUILayout.Button(L10n.T("默认"), _btnSm, GUILayout.Width(68), GUILayout.Height(32)))
                ShortcutEditor.Assign(key, (BepInEx.Configuration.KeyboardShortcut)key.DefaultValue);
            if (showReplace)
                Cfg.ShortcutReplaceFemale.Value = GUILayout.Toggle(Cfg.ShortcutReplaceFemale.Value,
                    L10n.T("  替换 female"), _toggle, GUILayout.Height(32));
            GUILayout.EndHorizontal();
        }

        private static void DrawShortcuts()
        {
            GUILayout.Label(L10n.T("快捷键"), _section);
            GUILayout.Label(L10n.T(ShortcutEditor.Notice ?? "点击键位按钮后按新键，支持 Ctrl、Shift、Alt 组合键。"), _labelBold, GUILayout.Height(32));
            DrawShortcut("上一张场景卡", Cfg.PrevSceneKey, true);
            DrawShortcut("下一张场景卡", Cfg.NextSceneKey);
            GUILayout.Label(L10n.T("勾选后，快捷键切卡会执行完整的替换预览流程。"), _labelSm);
            GUILayout.Space(8);
            DrawShortcut("覆盖保存当前场景卡", Cfg.OverwriteSceneKey);
            DrawShortcut("切换插件启用状态", Cfg.ToggleKey);
            DrawShortcut("按性别替换角色", Cfg.ReplaceKey);
            DrawShortcut("取消排队切卡", Cfg.CancelQueueKey);
            DrawShortcut("暂停 / 继续预览或导出", Cfg.PauseKey);
            DrawShortcut("材质窗口中粘贴预览图", Cfg.MaterialPasteKey);
            DrawShortcut("关闭材质窗口", Cfg.MaterialCloseKey);
            DrawShortcut("整组选中或取消场景卡", Cfg.SceneFolderKey);
            DrawShortcut("多选时整组加入次角色卡", Cfg.CardFolderKey);
        }

        private static void DrawHideRules()
        {
            GUILayout.Label(L10n.T("部件隐藏"), _section);
            GUILayout.BeginHorizontal();
            Cfg.ExportDecensor.Value = GUILayout.Toggle(
                Cfg.ExportDecensor.Value, L10n.T("  去马赛克/圣光"), _toggle,
                GUILayout.Width(190), GUILayout.Height(28));
            Cfg.ExportRemoveSpheres.Value = GUILayout.Toggle(
                Cfg.ExportRemoveSpheres.Value, L10n.T("  去无用球体"), _toggle,
                GUILayout.Width(160), GUILayout.Height(28));
            GUILayout.EndHorizontal();

            GUILayout.Label(HideRules.FilePath, _labelSm);
            GUILayout.BeginHorizontal();
            try
            {
                if (GUILayout.Button(L10n.T("编辑 INI"), _btn, GUILayout.Height(30)))
                {
                    HideRules.Load();
                    System.Diagnostics.Process.Start("notepad.exe", "\"" + HideRules.FilePath + "\"");
                }
                if (GUILayout.Button(L10n.T("重新加载"), _btn, GUILayout.Height(30)))
                {
                    HideRules.Reload();
                    _hideStatus = DateTime.Now.ToString("HH:mm:ss");
                }
            }
            catch (Exception e) { _hideStatus = e.Message; }
            GUILayout.EndHorizontal();
            GUILayout.Label(_hideStatus, _labelSm);
            GUILayout.Label(L10n.T("保存后下次清场生效。* 匹配任意长度，? 匹配单个字符。"), _labelSm);
            GUILayout.Label("[Item] / [Sphere] / [Capsule] / [Text] / [Censor]", _labelSm);
            GUILayout.Label("glob = helper_*_?    equals = スフィア(影)", _labelSm);
        }

        internal static bool ToggleTimelineAudio()
        {
            try
            {
                if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("org.fox.thebirdofhermes", out var info)
                    || !info.Instance) return false;
                var plugin = info.Instance;
                var window = HarmonyLib.AccessTools.Field(plugin.GetType(), "_audioWindow")?.GetValue(plugin);
                if (window == null) return false;
                var open = HarmonyLib.AccessTools.Property(window.GetType(), "IsOpen");
                if (open == null || !open.CanWrite) return false;
                bool next = !(bool)open.GetValue(window, null);
                open.SetValue(window, next, null);
                return (bool)open.GetValue(window, null) == next;
            }
            catch (Exception e) { AutoExport.Log("[音频] " + e.Message); return false; }
        }

        private static bool audioUnavailable;
        private static void DrawExport()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("语言"), _label, GUILayout.Width(72));
            Dropdown("lang", 150f, L10n.LanguageNames,
                Mathf.Clamp((int)Cfg.UiLanguage.Value, 0,
                            L10n.LanguageNames.Length - 1),
                delegate(int i) { Cfg.UiLanguage.Value = (UiLang)i; });
            GUILayout.EndHorizontal();

            Cfg.TimelineAudioSync.Value = GUILayout.Toggle(Cfg.TimelineAudioSync.Value,
                L10n.T("Timeline 同步音频"), _toggle, GUILayout.Height(28));
            if (Cfg.TimelineAudioSync.Value && TimelineAudioSync.Status.Length > 0)
                GUILayout.Label(L10n.T(TimelineAudioSync.Status), _labelSm);
            if (GUILayout.Button(L10n.T("打开/关闭音轨窗口"), _btn, GUILayout.Width(190), GUILayout.Height(28)))
                audioUnavailable = !ToggleTimelineAudio();
            if (audioUnavailable) GUILayout.Label("The Bird of Hermes unavailable", _labelSm);

            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("输出尺寸"), _label, GUILayout.Width(72));
            IntField(Cfg.ExportResizeWidth, 62);
            GUILayout.Label("×", _label, GUILayout.Width(14));
            IntField(Cfg.ExportResizeHeight, 62);
            GUILayout.Label(L10n.T("0 = 窗口原尺寸"), _labelSm);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("帧率"), _label, GUILayout.Width(72));
            IntField(Cfg.ExportFps, 62);
            GUILayout.Label("fps", _labelSm, GUILayout.Width(28));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("录制速度"), _label, GUILayout.Width(90));
            FloatField(Cfg.ExportTimelineSpeed, 60);
            GUILayout.Label("× Timeline", _labelSm, GUILayout.Width(90));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("MP4", _label, GUILayout.Width(90));
            DrawSegButton("H.264", !Cfg.ExportH265.Value, 120, delegate { Cfg.ExportH265.Value = false; });
            DrawSegButton("H.265", Cfg.ExportH265.Value, 120, delegate { Cfg.ExportH265.Value = true; });
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("时长"), _label, GUILayout.Width(46));
            GUILayout.Label(L10n.T("按 Timeline，不足补齐到"), _label, GUILayout.Width(176));
            FloatField(Cfg.ExportMinSeconds, 58);
            GUILayout.Label(L10n.T("秒"), _labelSm, GUILayout.Width(24));
            GUILayout.EndHorizontal();
            GUILayout.Label(L10n.T("时间轴更长按时间轴；更短或没有时间轴就录这么久（循环补齐）"),
                _labelSm);

            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("头尾各多录"), _label, GUILayout.Width(92));
            FloatField(Cfg.ExportFadeSeconds, 58);
            GUILayout.Label(L10n.T("秒"), _labelSm);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("换人后等待"), _label, GUILayout.Width(92));
            FloatField(Cfg.ExportReplaceSettle, 58);
            GUILayout.Label(L10n.T("秒（等头发/裙子物理稳定）"), _labelSm);
            GUILayout.EndHorizontal();
            HLine();

            GUILayout.BeginHorizontal();
            Cfg.ExportRemoveBlur.Value = GUILayout.Toggle(
                Cfg.ExportRemoveBlur.Value, L10n.T("  去景深和运动模糊"), _toggle,
                GUILayout.Width(190), GUILayout.Height(28));
            GUILayout.Label(L10n.T("工具箱读卡、预览、导出时生效，保留泛光"), _labelSm, GUILayout.Height(28));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            Cfg.ExportRemoveBloom.Value = GUILayout.Toggle(
                Cfg.ExportRemoveBloom.Value, L10n.T("  去泛光(画面效果)"), _toggle,
                GUILayout.Width(190), GUILayout.Height(28));
            GUILayout.Label(L10n.T("关掉相机上的 Bloom 后处理，会明显影响观感"), _labelSm,
                GUILayout.Height(28));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            Cfg.ExportMerge.Value = GUILayout.Toggle(
                Cfg.ExportMerge.Value, L10n.T("  合并成一个视频"), _toggle,
                GUILayout.Width(190), GUILayout.Height(28));
            Cfg.ExportKeepSegments.Value = GUILayout.Toggle(
                Cfg.ExportKeepSegments.Value, L10n.T("  保留分段视频"), _toggle,
                GUILayout.Width(180), GUILayout.Height(28));
            GUILayout.EndHorizontal();

            // 续导：内存由随插件启动的 Python 监控，不足时会在卡间重启游戏接着导
            GUILayout.BeginHorizontal();
            Cfg.ExportResume.Value = GUILayout.Toggle(
                Cfg.ExportResume.Value, L10n.T("  续导：跳过已导出的卡"), _toggle,
                GUILayout.Width(230), GUILayout.Height(28));
            GUILayout.EndHorizontal();
            GUILayout.Label(L10n.T("续导：导出中途重启游戏后，自动跳过已完成的卡继续导出。"), _labelSm);
        }

        private static void DrawPartsRows()
        {
            var parts = ClothesPartSettings.Values;
            int col = 0;
            foreach (int i in ClothesCatalog.DisplaySlots)
            {
                if (col == 0) GUILayout.BeginHorizontal();
                GUILayout.Label(ClothesCatalog.ClothesKindLabel(i), _label, GUILayout.Width(58));

                var states = ClothesCatalog.ClothesKindStates(i);
                var items = new string[states.Length + 1];
                items[0] = L10n.T("不改");
                int cur = 0;
                for (int s = 0; s < states.Length; s++)
                {
                    items[s + 1] = ClothesCatalog.ClothesStateLabel(states[s]);
                    if (parts[i] == states[s]) cur = s + 1;
                }

                int slot = i;
                Dropdown("part" + slot, 116f, items, cur, delegate(int pick)
                {
                    var st = ClothesCatalog.ClothesKindStates(slot);
                    ClothesPartSettings.Set(slot, (pick == 0) ? -1 : st[pick - 1]);
                }, 26f);

                if (++col >= 2) { GUILayout.EndHorizontal(); col = 0; }
            }
            if (col != 0) GUILayout.EndHorizontal();
        }

        /// <summary>
        /// 取文件名做显示。路径里有非法字符时 Path.GetFileNameWithoutExtension 会抛异常，
        /// 而这里在 OnGUI 里 —— 一抛就是整块面板变黑，所以必须兜住。
        /// </summary>
        private static string SafeFileName(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            try { return Path.GetFileNameWithoutExtension(p); }
            catch (Exception) { return p; }
        }

        private static void DrawCardPreview()
        {
            const int S = 100;
            string card = PathFix.Read(Cfg.ExportFemaleCard.Value);
            if (!string.IsNullOrEmpty(card) && card != _previewPath)
            {
                if (_previewTex != null) { UnityEngine.Object.Destroy(_previewTex); _previewTex = null; }
                _previewPath = card;
                try { _previewTex = LoadCardPng(card); }
                catch (Exception) { _previewTex = null; }
            }

            var r = GUILayoutUtility.GetRect(S, S, GUILayout.Width(S), GUILayout.Height(S));
            GUI.DrawTexture(r, _texField);
            if (_previewTex != null)
            {
                float ar = _previewTex.width / (float)_previewTex.height;
                float w = S, h = S;
                if (ar > 1f) h = S / ar; else w = S * ar;
                GUI.DrawTexture(new Rect(r.x + (S - w) * 0.5f, r.y + (S - h) * 0.5f, w, h), _previewTex);
            }
            else GUI.Label(r, L10n.T("  无预览"), _labelSm);
        }

        /// <summary>次角色卡列表的简短预览：「1 卡A · 2 卡B · 3 卡C …」。</summary>
        private static string SubCardsPreview()
        {
            var list = CardPool.Subs;
            if (list.Count == 0) return L10n.T("没选次卡：只有第一个 female 会被主卡替换");
            var sb = new System.Text.StringBuilder();
            int show = Mathf.Min(3, list.Count);
            for (int i = 0; i < show; i++)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append(i + 1).Append(' ').Append(SafeFileName(list[i]));
            }
            if (list.Count > show) sb.Append(" · …");
            return sb.ToString();
        }
    }
}
