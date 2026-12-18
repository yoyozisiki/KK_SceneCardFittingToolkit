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
        private static int _lastModal, _lastModalFrame = -2;

        internal static void OnGUI()
        {
            // ReShade 通路下截图抓的是最终画面，本插件的 IMGUI 会被录进视频，导出期间不画
            if (AutoExport.SuppressGui)
            {
                UiClickBlock.Hide();
                return;
            }

            // 缩略图缓存每帧补几张（大图标网格用，不开面板就不干活）
            ThumbCache.Tick(3);

            // 整体缩放(VR 用):矩阵缩放后,所有控件/文字等比放大
            float scale = Mathf.Max(0.5f, Cfg.UIScale.Value);
            var oldMatrix = GUI.matrix;
            if (scale != 1f)
                GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            // 自研窗口交互：不用 GUI.Window 返回值，拖动/resize 在窗口函数内按绝对坐标处理
            if (_windowVisible)
                GUI.Window(WindowId, _windowRect, DrawWindow, L10n.T("场景卡套档工具箱"));

            // 批量导出窗口（同一套缩放矩阵，保证和主窗口比例一致）
            AutoExportPanel.OnGUI();

            // Unity retains the modal ID until the end of the frame. Leave a gap
            // when switching directly from one child window to another.
            int modal = MaterialDialog.Visible ? MaterialDialog.Id : _cardPickerVisible ? CardPickWindowId :
                _subdirPickerVisible ? SubdirPickWindowId : 0;
            if (modal != 0 && (modal == _lastModal || Time.frameCount > _lastModalFrame + 1))
            {
                _lastModal = modal;
                _lastModalFrame = Time.frameCount;
                int oldDepth = GUI.depth;
                GUI.depth = -2100;
                try
                {
                    if (modal == MaterialDialog.Id) MaterialDialog.Show(scale);
                    else if (modal == CardPickWindowId)
                    {
                        _cardPickerRect.width = Mathf.Min(900, Screen.width / scale - 16);
                        _cardPickerRect.height = Mathf.Min(660, Screen.height / scale - 16);
                        _cardPickerRect.x = Mathf.Clamp(_cardPickerRect.x, 0, Screen.width / scale - _cardPickerRect.width);
                        _cardPickerRect.y = Mathf.Clamp(_cardPickerRect.y, 0, Screen.height / scale - _cardPickerRect.height);
                        _cardPickerRect = GUI.ModalWindow(CardPickWindowId, _cardPickerRect, DrawCardPicker,
                            _cardPickTarget == 3 ? L10n.T("选择皮肤模板 · 女角色卡") : _cardPickTarget == 2 ? L10n.T("选择次角色卡（可多选）") : L10n.T("选择角色卡"),
                            AutoExportPanel.ThemeWindow);
                    }
                    else
                        _subdirPickerRect = GUI.ModalWindow(SubdirPickWindowId, _subdirPickerRect, DrawSubdirPicker,
                            L10n.T("选择子目录"), AutoExportPanel.ThemeWindow);
                    GUI.BringWindowToFront(modal);
                }
                finally { GUI.depth = oldDepth; }
            }

            GUI.matrix = oldMatrix;

            // 最后铺点击拦截层：窗口矩形这时才是最新一帧的。
            // 少了这一步，点插件界面会同时点到后面的工作室界面（比如点到「保存」）。
            SyncClickBlock(scale);
        }

        /// <summary>
        /// 把当前所有可见窗口的矩形交给 uGUI 拦截层（窗口矩形是逻辑坐标，乘缩放变屏幕像素）。
        /// </summary>
        private static void SyncClickBlock(float scale)
        {
            try
            {
                var rects = new System.Collections.Generic.List<Rect>();

                if (_windowVisible) rects.Add(ScreenRect(_windowRect, scale));

                // 批量导出面板 + 它的下拉浮层（浮层可能探到主面板外面）
                if (AutoExportPanel.Visible) rects.Add(ScreenRect(AutoExportPanel.PanelRect, scale));
                if (AutoExportPanel.PopupVisible) rects.Add(ScreenRect(AutoExportPanel.PopupRect, scale));

                if (_cardPickerVisible) rects.Add(ScreenRect(_cardPickerRect, scale));
                if (_subdirPickerVisible) rects.Add(ScreenRect(_subdirPickerRect, scale));

                if (MaterialDialog.Visible) rects.Add(ScreenRect(MaterialDialog.Bounds, scale));
                UiClickBlock.Set(rects);
            }
            catch (Exception)
            {
                UiClickBlock.Hide();
            }
        }

        private static Rect ScreenRect(Rect r, float scale)
        {
            return new Rect(r.x * scale, r.y * scale, r.width * scale, r.height * scale);
        }

        private static void DrawWindow(int id)
        {
            // 背景图(如有)
            DrawWindowBackground();

            // 增强皮肤:深色背景上按钮/文字更醒目
            GUISkin oldSkin = GUI.skin;
            GUI.skin = BuildVRSkin(oldSkin);

            // 右上角关闭小按钮(绝对定位)
            var closeRect = new Rect(_windowRect.width - 30, 4, 24, 22);
            if (GUI.Button(closeRect, "×"))
                _windowVisible = false;

            // 内容可上下滚动(垂直滚动条),禁止水平滚动条(左右不滑)
            // 内容可上下滚动;滚动视图宽度=内容区宽度(内容本身不超宽,绝不出现水平滚动条)
            _windowScrollPos = GUILayout.BeginScrollView(_windowScrollPos, false, true, GUILayout.ExpandWidth(true), GUILayout.Height(_windowRect.height - 24));
            GUILayout.BeginVertical();

            // --- 免责声明 ---
            var oldStyle = GUI.skin.label;
            var warnStyle = new GUIStyle(GUI.skin.label);
            warnStyle.normal.textColor = Color.yellow;
            warnStyle.fontStyle = FontStyle.Bold;
            warnStyle.alignment = TextAnchor.MiddleCenter;
            GUILayout.Label(L10n.T("该插件为完全免费发布,倒狗和贩子全家死光。"), warnStyle);
            GUI.skin.label = oldStyle;
            GUILayout.Space(4);

            // --- 场景播放器(ScenePlayer 复刻,菜单最顶端) ---
            DrawSectionBox(L10n.T("场景播放器"), new Color(0.30f, 0.20f, 0.60f, 0.8f), new Color(0.55f, 0.30f, 0.80f, 0.95f));

            // 场景浏览行
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("◀", GUILayout.Width(36), GUILayout.Height(32)))
                ScenePlayerModule.LoadPrevScene();
            if (GUILayout.Button(L10n.T("刷新"), GUILayout.Width(52), GUILayout.Height(32)))
                ScenePlayerModule.RefreshSceneList();
            if (GUILayout.Button(L10n.T("随机"), GUILayout.Width(52), GUILayout.Height(32)))
                ScenePlayerModule.RandomScene();
            GUILayout.Label(ScenePlayerModule.SceneLabel(), GUI.skin.textField, GUILayout.ExpandWidth(true), GUILayout.MaxWidth(280), GUILayout.Height(32));
            if (GUILayout.Button("▶", GUILayout.Width(36), GUILayout.Height(32)))
                ScenePlayerModule.LoadNextScene();
            GUILayout.EndHorizontal();

            // 场景子目录(点"选择"弹出子目录窗口)
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L10n.T("选择子目录"), GUILayout.Height(28)))
                OpenSubdirPicker(0);
            GUILayout.Label(L10n.T("场景: ") + ScenePlayerModule.SceneSubdirLabel(), GUI.skin.textField, GUILayout.ExpandWidth(true), GUILayout.MaxWidth(300), GUILayout.Height(28));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L10n.T("删除"), GUILayout.Width(52), GUILayout.Height(30)))
                ScenePlayerModule.DeleteCurrentScene(true);
            GUILayout.Label(L10n.T("场景播放器:上/下一场景,加载场景"), new GUIStyle(GUI.skin.label) { fontSize = 10, fontStyle = FontStyle.Italic }, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            // 随机替换角色行
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L10n.T("随机女"), GUILayout.Height(32)))
                ScenePlayerModule.RandomReplaceFemale();
            if (GUILayout.Button(L10n.T("随机男"), GUILayout.Height(32)))
                ScenePlayerModule.RandomReplaceMale();
            if (GUILayout.Button(L10n.T("随机全部"), GUILayout.Height(32)))
                ScenePlayerModule.RandomReplaceAll();
            GUILayout.EndHorizontal();

            // 随机子目录(点"选择"弹出子目录窗口)
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L10n.T("女卡目录"), GUILayout.Height(26)))
                OpenSubdirPicker(1);
            GUILayout.Label(ScenePlayerModule.RandomFemaleSubdirLabel(), GUI.skin.textField, GUILayout.ExpandWidth(true), GUILayout.MaxWidth(280), GUILayout.Height(26));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L10n.T("男卡目录"), GUILayout.Height(26)))
                OpenSubdirPicker(2);
            GUILayout.Label(ScenePlayerModule.RandomMaleSubdirLabel(), GUI.skin.textField, GUILayout.ExpandWidth(true), GUILayout.MaxWidth(280), GUILayout.Height(26));
            GUILayout.EndHorizontal();

            // FSS 子场景行
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("FSS", GUILayout.Width(44), GUILayout.Height(30)))
                ScenePlayerModule.RefreshFSS();
            if (GUILayout.Button("◀", GUILayout.Width(32), GUILayout.Height(30)))
                ScenePlayerModule.SwitchFSS(ScenePlayerModule.FssIndex - 1);
            GUILayout.Label(ScenePlayerModule.FssLabel(), GUI.skin.textField, GUILayout.ExpandWidth(true), GUILayout.MaxWidth(280), GUILayout.Height(30));
            if (GUILayout.Button("▶", GUILayout.Width(32), GUILayout.Height(30)))
                ScenePlayerModule.SwitchFSS(ScenePlayerModule.FssIndex + 1);
            GUILayout.EndHorizontal();

            // Timeline 控制行
            GUILayout.BeginHorizontal();
            bool tlPlaying = ScenePlayerModule.TimelinePlaying;
            if (GUILayout.Button(tlPlaying ? "⏸" : "▶", GUILayout.Width(36), GUILayout.Height(32)))
            {
                if (tlPlaying) ScenePlayerModule.TimelinePause();
                else ScenePlayerModule.TimelinePlay();
            }
            if (GUILayout.Button("⏹", GUILayout.Width(36), GUILayout.Height(32)))
                ScenePlayerModule.TimelineStop();
            // CAM 按钮:Timeline 有相机关键帧时显示,切换相机是否受控
            if (ScenePlayerModule.TimelineHasCameraKeyframe)
            {
                if (GUILayout.Button(ScenePlayerModule.TimelineCameraControlled ? "CAM●" : "CAM○", GUILayout.Width(52), GUILayout.Height(32)))
                    ScenePlayerModule.TimelineToggleCamera();
            }
            GUILayout.Label(ScenePlayerModule.TimelineLabel(), GUI.skin.textField, GUILayout.ExpandWidth(true), GUILayout.MaxWidth(280), GUILayout.Height(32));
            GUILayout.EndHorizontal();

            // 服装:预设套装(校服1/校服2/体操/泳装/社团/便服/睡衣),当前选中高亮
            DrawSectionBox(L10n.T("服装预设"), new Color(0.60f, 0.25f, 0.35f, 0.8f), new Color(0.85f, 0.40f, 0.50f, 0.95f));
            var editChara = ScenePlayerModule.CurrentEditChar();
            int curCoord = ScenePlayerModule.GetCoordinateType(editChara);
            string[] coordNames = { L10n.T("校服1"), L10n.T("校服2"), L10n.T("体操"), L10n.T("泳装"), L10n.T("社团"), L10n.T("便服"), L10n.T("睡衣") };
            // 每行 4 个套装按钮(避免一行 7 个超宽出水平滚动条)
            const int coordPerRow = 4;
            for (int ci = 0; ci < coordNames.Length; ci++)
            {
                if (ci % coordPerRow == 0)
                    GUILayout.BeginHorizontal();
                bool isCur = (curCoord == ci);
                if (isCur)
                {
                    // 选中:绿色亮色高亮(原生按钮纹理上染绿)
                    var oldBg = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(0.15f, 0.75f, 0.30f, 1f);
                    if (GUILayout.Button("● " + coordNames[ci], GUILayout.Width(110), GUILayout.Height(30)))
                        ScenePlayerModule.SetCoordinateType(editChara, ci);
                    GUI.backgroundColor = oldBg;
                }
                else
                {
                    if (GUILayout.Button(coordNames[ci], GUILayout.Width(110), GUILayout.Height(30)))
                        ScenePlayerModule.SetCoordinateType(editChara, ci);
                }
                if (ci % coordPerRow == coordPerRow - 1 || ci == coordNames.Length - 1)
                    GUILayout.EndHorizontal();
            }

            // 随机换装：只在该角色卡片里「真的有衣服」的套装之间随机
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L10n.T("随机服装"), GUILayout.Width(140), GUILayout.Height(30)))
            {
                if (editChara != null && editChara.charInfo != null)
                    OutfitCatalog.RandomOutfit(editChara.charInfo);
            }
            GUILayout.Label(L10n.T("从角色自己有的套装里随机一套"), new GUIStyle(GUI.skin.label) { fontSize = 10, fontStyle = FontStyle.Italic }, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            // 部件三态(收纳,默认收起)
            _clothesPartsExpanded = GUILayout.Toggle(_clothesPartsExpanded, L10n.T("部件显隐(展开/收起)"));
            if (_clothesPartsExpanded)
            {
                foreach (int slot in ClothesCatalog.DisplaySlots)
                    DrawClothesPartRow(ClothesCatalog.ClothesKindLabel(slot), slot);
            }

            GUILayout.Space(4);

            // --- 场景替换设置 ---
            DrawSectionBox(L10n.T("场景替换角色"), new Color(0.15f, 0.50f, 0.45f, 0.8f), new Color(0.30f, 0.75f, 0.60f, 0.95f));
            Cfg.AutoReplaceOnLoad.Value = GUILayout.Toggle(Cfg.AutoReplaceOnLoad.Value, L10n.T("加载场景后自动替换"));
            Cfg.ReplaceFemaleOnLoad.Value = GUILayout.Toggle(Cfg.ReplaceFemaleOnLoad.Value, L10n.T("替换女角色"));
            Cfg.ReplaceMaleOnLoad.Value = GUILayout.Toggle(Cfg.ReplaceMaleOnLoad.Value, L10n.T("替换男角色"));
            Cfg.PreservePoseOnReplace.Value = GUILayout.Toggle(Cfg.PreservePoseOnReplace.Value, L10n.T("替换后保留原姿势"));
            Cfg.PreserveClothesOnReplace.Value = GUILayout.Toggle(Cfg.PreserveClothesOnReplace.Value, L10n.T("替换后保留原服装"));

            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("女角色卡"), GUILayout.Width(60), GUILayout.ExpandWidth(false));
            GUILayout.Label(FitPath(Cfg.FemaleCardPath.Value), GUI.skin.textField, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(L10n.T("选择"), GUILayout.Width(60), GUILayout.ExpandWidth(false)))
                PickCard(true);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("男角色卡"), GUILayout.Width(60), GUILayout.ExpandWidth(false));
            GUILayout.Label(FitPath(Cfg.MaleCardPath.Value), GUI.skin.textField, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(L10n.T("选择"), GUILayout.Width(60), GUILayout.ExpandWidth(false)))
                PickCard(false);
            GUILayout.EndHorizontal();

            if (GUILayout.Button(L10n.T("立即替换场景角色")))
                SceneReplacer.ReplaceAllCharacters();

            GUILayout.Space(4);

            // --- 场景工具:去无用球体 / 去码(放大按钮 + 自动开关) ---
            DrawSectionBox(L10n.T("场景工具"), new Color(0.75f, 0.45f, 0.15f, 0.8f), new Color(0.95f, 0.65f, 0.30f, 0.95f));
            if (GUILayout.Button(L10n.T("一键消除无用球体"), GUILayout.Height(36)))
                SceneTools.RemoveUselessSpheres();
            if (GUILayout.Button(L10n.T("一键去马赛克"), GUILayout.Height(36)))
                SceneTools.DecensorScene();
            // 画面效果 → 泛光：相机上的 Bloom 后处理，一键停掉
            if (GUILayout.Button(L10n.T("一键去泛光"), GUILayout.Height(36)))
                SceneTools.RemoveBloom();
            Cfg.AutoRemoveSpheres.Value = GUILayout.Toggle(Cfg.AutoRemoveSpheres.Value, L10n.T("加载场景时自动去无用球体"));
            Cfg.AutoDecensor.Value = GUILayout.Toggle(Cfg.AutoDecensor.Value, L10n.T("加载场景时自动去马赛克"));

            GUILayout.Space(8);

            // --- 身高/身材设置 ---
            DrawSectionBox(L10n.T("身高 / 身材锁定"), new Color(0.50f, 0.20f, 0.55f, 0.8f), new Color(0.75f, 0.40f, 0.80f, 0.95f));
            Cfg.Enabled.Value = GUILayout.Toggle(Cfg.Enabled.Value, L10n.T("启用锁定"));
            Cfg.LockMode.Value = (BodyLockMode)GUILayout.SelectionGrid(
                (int)Cfg.LockMode.Value,
                new[] { L10n.T("仅身高骨骼"), L10n.T("仅体型滑块"), L10n.T("全部体型") },
                3);

            GUILayout.Space(8);

            // --- UI 缩放(VR) ---
            DrawSectionBox(L10n.T("界面缩放(VR)"), new Color(0.25f, 0.35f, 0.55f, 0.8f), new Color(0.45f, 0.60f, 0.85f, 0.95f));
            GUILayout.BeginHorizontal();
            GUILayout.Label(L10n.T("缩放:"), GUILayout.Width(50));
            Cfg.UIScale.Value = GUILayout.HorizontalSlider(Cfg.UIScale.Value, 0.5f, 2.5f);
            GUILayout.Label($"{Cfg.UIScale.Value:0.0}x", GUILayout.Width(40));
            GUILayout.EndHorizontal();
            GUILayout.Label(L10n.T("调整后界面立即生效"), new GUIStyle(GUI.skin.label) { fontSize = 10, fontStyle = FontStyle.Italic });

            GUILayout.Space(8);

            // --- 场景人物(链接工作室选中) ---
            DrawSectionBox(L10n.T("场景人物(点击选中)"), new Color(0.20f, 0.60f, 0.55f, 0.8f), new Color(0.35f, 0.80f, 0.70f, 0.95f));
            var vrChars = ScenePlayerModule.GetSceneCharacters();
            if (vrChars.Count == 0)
            {
                GUILayout.Label(L10n.T("场景中没有角色。"), new GUIStyle(GUI.skin.label) { fontSize = 10, fontStyle = FontStyle.Italic });
            }
            else
            {
                foreach (var c in vrChars)
                {
                    GUILayout.BeginHorizontal();
                    bool isSel = ScenePlayerModule.IsCharacterSelected(c);
                    if (GUILayout.Button(isSel ? L10n.T("● 选中") : L10n.T("○ 选中"), GUILayout.Width(76), GUILayout.Height(30)))
                    {
                        ScenePlayerModule.SelectCharacter(c);
                        isSel = true;
                    }
                    string cname = L10n.T("角色");
                    try
                    {
                        if (c.charInfo != null && c.charInfo.fileParam != null && !string.IsNullOrEmpty(c.charInfo.fileParam.fullname))
                            cname = c.charInfo.fileParam.fullname;
                    }
                    catch (Exception) { }
                    var nameStyle = new GUIStyle(GUI.skin.label);
                    if (isSel) { nameStyle.fontStyle = FontStyle.Bold; nameStyle.normal.textColor = new Color(0.4f, 1f, 0.7f); }
                    GUILayout.Label(cname, nameStyle, GUILayout.ExpandWidth(true));
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.Label(L10n.T("点击角色名左侧按钮,可在工作室中选中该角色(供第一人称/服装预设/替换使用)。"), new GUIStyle(GUI.skin.label) { fontSize = 10, fontStyle = FontStyle.Italic });

            GUILayout.EndVertical();
            GUILayout.EndScrollView();

            // 恢复原皮肤
            GUI.skin = oldSkin;

            // 自研窗口交互:拖动 + 右下角 resize,绝对坐标,稳定跟手
            HandleWindowInteraction();
        }

        /// <summary>窗口交互（拖动 + 右下角 resize）。在窗口函数末尾调用：
        /// 此时按钮/Toggle 已消费各自的 MouseDown，这里只会响应空白处按下。</summary>
        private static void HandleWindowInteraction()
        {
            var e = Event.current;
            if (e == null) return;

            const float handleSize = 22f;
            var handleRect = new Rect(
                _windowRect.x + _windowRect.width - handleSize,
                _windowRect.y + _windowRect.height - handleSize,
                handleSize, handleSize);

            if (e.type == EventType.MouseDown && e.button == 0)
            {
                if (handleRect.Contains(e.mousePosition))
                {
                    // 右下角:开始 resize,捕获鼠标(不 Use,保留事件给后续 MouseDrag)
                    _resizingWindow = true;
                    _draggingWindow = false;
                    _dragStartMouse = e.mousePosition;
                    _dragStartWinPos = new Vector2(_windowRect.width, _windowRect.height);
                    GUIUtility.hotControl = WindowId;
                }
                else if (_windowRect.Contains(e.mousePosition))
                {
                    // 窗口内空白处:开始拖动,捕获鼠标
                    _draggingWindow = true;
                    _resizingWindow = false;
                    _dragStartMouse = e.mousePosition;
                    _dragStartWinPos = new Vector2(_windowRect.x, _windowRect.y);
                    GUIUtility.hotControl = WindowId;
                }
            }
            else if (e.type == EventType.MouseDrag && (_draggingWindow || _resizingWindow))
            {
                if (GUIUtility.hotControl != WindowId) return;
                float scale = Mathf.Max(0.5f, Cfg.UIScale.Value);
                if (_draggingWindow)
                {
                    // 绝对坐标移动:窗口左上 = 鼠标 - 按下时的偏移,完全跟手
                    _windowRect.x = _dragStartWinPos.x + (e.mousePosition.x - _dragStartMouse.x);
                    _windowRect.y = _dragStartWinPos.y + (e.mousePosition.y - _dragStartMouse.y);
                    // 防止完全拖出屏幕(至少保留标题栏在屏内);屏幕边界换算为逻辑坐标
                    _windowRect.x = Mathf.Clamp(_windowRect.x, -_windowRect.width + 200f, Screen.width / scale - 60f);
                    _windowRect.y = Mathf.Clamp(_windowRect.y, -20f, Screen.height / scale - 60f);
                }
                else if (_resizingWindow)
                {
                    // 绝对坐标 resize:右下角跟随鼠标
                    _windowRect.width = Mathf.Max(360f, _dragStartWinPos.x + (e.mousePosition.x - _dragStartMouse.x));
                    _windowRect.height = Mathf.Max(300f, _dragStartWinPos.y + (e.mousePosition.y - _dragStartMouse.y));
                }
            }
            else if (e.type == EventType.MouseUp)
            {
                _draggingWindow = false;
                _resizingWindow = false;
                GUIUtility.hotControl = 0;
            }

            // 画 resize 手柄提示(窗口局部坐标绘制)
            var handleLocal = new Rect(_windowRect.width - handleSize, _windowRect.height - handleSize, handleSize, handleSize);
            if (_resizingWindow || handleRect.Contains(e.mousePosition))
            {
                var oldColor = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, 0.35f);
                GUI.DrawTexture(handleLocal, Texture2D.whiteTexture);
                GUI.color = oldColor;
            }
        }

        /// <summary>绘制配置窗口背景图(plugins/KKPEHeightLock/background.png,可选)。</summary>
        private static void DrawWindowBackground()
        {
            if (!_backgroundAttempted)
            {
                _backgroundAttempted = true;
                try
                {
                    var bgPath = System.IO.Path.Combine(System.IO.Path.Combine(BepInEx.Paths.PluginPath, "KKPEHeightLock"), "background.png");
                    if (System.IO.File.Exists(bgPath))
                    {
                        _windowBackground = PngAssist.LoadTexture(bgPath);
                        if (_windowBackground != null)
                            KKPEHeightLockPlugin.Log.LogInfo("KKPEHeightLock: using window background image");
                    }
                }
                catch (Exception e)
                {
                    KKPEHeightLockPlugin.Log.LogWarning("KKPEHeightLock: failed to load background image: " + e.Message);
                }
            }

            if (_windowBackground != null)
            {
                GUI.DrawTexture(new Rect(0, 0, _windowRect.width, _windowRect.height), _windowBackground, ScaleMode.StretchToFill, true);
                // 极淡深色遮罩保证文字可读,但不发白
                GUI.color = new Color(0f, 0f, 0f, 0.35f);
                GUI.DrawTexture(new Rect(0, 0, _windowRect.width, _windowRect.height), Texture2D.whiteTexture, ScaleMode.StretchToFill, true);
                GUI.color = Color.white;
            }
            else
            {
                // 无背景图时:深色半透明底,避免刺眼白
                GUI.color = new Color(0.1f, 0.1f, 0.15f, 0.92f);
                GUI.DrawTexture(new Rect(0, 0, _windowRect.width, _windowRect.height), Texture2D.whiteTexture, ScaleMode.StretchToFill, true);
                GUI.color = Color.white;
            }
        }

        /// <summary>按窗口宽度动态截断路径,保证不把"选择"按钮挤出窗口。
        /// 窗口宽 560 时 label 60 + button 60 + 边距,textField 可用约 400px,约 55 个字符。</summary>
        private static string FitPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return L10n.T("(未选择)");
            // 随窗口宽度自适应
            int maxChars = Mathf.Max(12, (int)((_windowRect.width - 170f) / 7.2f));
            if (path.Length <= maxChars) return path;
            return "..." + path.Substring(path.Length - (maxChars - 3));
        }
    }
}
