using System;
using System.IO;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using static KKPEHeightLock.AutoExportPanel;

namespace KKPEHeightLock
{
    [HarmonyPatch(typeof(Studio.CharaList), "InitFemaleList")]
    internal static class FemaleListFilter
    {
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Postfix(Studio.CharaFileSort ___charaFileSort)
        {
            var list = ___charaFileSort?.cfiList;
            if (list == null) return;
            int count = list.RemoveAll(info => info != null && info.file != null &&
                ("/" + info.file.Replace('\\', '/')).IndexOf("/DefaultData/chara/female/", StringComparison.OrdinalIgnoreCase) >= 0);
            if (count > 0) KKPEHeightLockPlugin.Log.LogInfo("Female List 移除官方卡 " + count);
        }
    }

    internal static class MaterialDialog
    {
        internal const int Id = 891286;
        internal static Rect Bounds;
        internal static bool Visible { get; private set; }
        private static int _slot;
        private static string _name, _message, _confirm, _search, _summary;
        private static Vector2 _scroll;
        private static Texture2D _image;
        private static object _snapshot;
        private static readonly List<string> Names = new List<string>();
        private static bool _center;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var type = AccessTools.TypeByName("MaterialEditorAPI.MaterialEditorEditService");
                var copy = AccessTools.Method(type, "CopyMaterialEdits", new[] { typeof(Material), typeof(Projector) });
                if (copy == null) throw new MissingMethodException("CopyMaterialEdits");
                harmony.Patch(copy, postfix: new HarmonyMethod(typeof(MaterialDialog), nameof(OnCopy)));
                KKPEHeightLockPlugin.Log.LogInfo("MaterialEditor Copy Edits 已接入");
                var binder = AccessTools.TypeByName("MaterialEditorAPI.RendererRowTypeBinder");
                harmony.Patch(AccessTools.Method(binder, "BindRenderer"),
                    postfix: new HarmonyMethod(typeof(MaterialDialog), nameof(BindRenderer)));
            }
            catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("请从全局材质页手动保存材质 " + e); }
        }

        private static bool _reported;
        private static void BindRenderer(object __instance, object __0)
        {
            // Rows are recycled. Always discard the previous renderer's listener.
            const string id = "SCTRendererCopy";
            UnityEngine.UI.Button button = null;
            try
            {
                var set = AccessTools.Field(__instance.GetType(), "_controls").GetValue(__instance);
                var row = AccessTools.Property(set.GetType(), "Renderer").GetValue(set, null);
                var uv = (UnityEngine.UI.Button)AccessTools.Property(row.GetType(), "ExportUvsButton").GetValue(row, null);
                var existing = uv.transform.parent.Find(id);
                if (existing == null)
                {
                    button = UnityEngine.Object.Instantiate(uv, uv.transform.parent, false);
                    button.name = id;
                    button.transform.SetSiblingIndex(uv.transform.GetSiblingIndex());
                    button.GetComponentInChildren<UnityEngine.UI.Text>(true).text = "保存组";
                    var layout = button.GetComponent<UnityEngine.UI.LayoutElement>() ?? button.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
                    layout.minWidth = layout.preferredWidth = 48;
                    layout.flexibleWidth = 0;
                    var tip = button.GetComponent("Tooltip");
                    if (tip != null) UnityEngine.Object.Destroy(tip);
                }
                else button = existing.GetComponent<UnityEngine.UI.Button>();
                button.onClick = new UnityEngine.UI.Button.ButtonClickedEvent();
                var export = (Delegate)AccessTools.Property(__0.GetType(), "ExportUv").GetValue(__0, null);
                var renderer = (Renderer)AccessTools.Field(export.Target.GetType(), "renderer").GetValue(export.Target);
                button.gameObject.SetActive(renderer != null);
                button.interactable = true;
                button.onClick.AddListener(() => { if (!AutoExport.Running && renderer != null) Open(-1, null, renderer); });
            }
            catch (Exception ex)
            {
                if (button != null) button.gameObject.SetActive(false);
                if (!_reported) KKPEHeightLockPlugin.Log.LogWarning("Renderer Copy 绑定失败 " + ex);
                _reported = true;
            }
        }

        private static void OnCopy(Material __0)
        {
            if (!AutoExport.Running && __0 != null) Open(-1, __0);
        }

        internal static void Open(int slot, Material source = null, Renderer renderer = null)
        {
            Close();
            _slot = slot;
            _name = _message = _search = _confirm = _summary = "";
            _scroll = Vector2.zero;
            _center = Visible = true;
            try
            {
                if (slot < 0)
                {
                    _snapshot = renderer == null ? PartMaterials.Snapshot(source) : PartMaterials.Capture(renderer);
                    _summary = PartMaterials.Summary(_snapshot);
                }
                else
                {
                    Names.Clear();
                    foreach (string key in PartMaterials.Entries().Keys) Names.Add(key);
                    Names.Sort(StringComparer.CurrentCultureIgnoreCase);
                }
            }
            catch (Exception e) { _message = e.GetBaseException().Message; }
        }

        private static void Close()
        {
            Visible = false;
            _snapshot = null;
            CardImages.Destroy(ref _image);
        }

        internal static void Show(float scale)
        {
            bool save = _slot < 0;
            float w = Screen.width / scale, h = Screen.height / scale;
            if (_center)
            {
                float width = Mathf.Min(w-16, save ? 580 : 900), height = Mathf.Min(h-16, save ? 418 : 620);
                float x = save ? (Input.mousePosition.x < Screen.width / 2f ? w-width-8 : 8) : (w-width)/2;
                Bounds = new Rect(x, (h-height)/2, width, height);
                _center = false;
            }
            string title = save ? "保存通用材质" : "选择材质 · " + PartMaterials.Labels[_slot];
            Bounds = save ? GUI.Window(Id, Bounds, Draw, title, ThemeWindow)
                          : GUI.ModalWindow(Id, Bounds, Draw, title, ThemeWindow);
        }

        private static void Draw(int id)
        {
            var e = Event.current;
            if (ShortcutEditor.Matches(e, Cfg.MaterialCloseKey)) { e.Use(); Close(); return; }
            if (GUI.Button(new Rect(Bounds.width-30, 4, 24, 22), "×", ThemeButtonSm)) { Close(); return; }
            if (_slot < 0) DrawSave();
            else DrawPicker();
            GUI.DragWindow(new Rect(0,0,Bounds.width-36,26));
        }

        private static void DrawSave()
        {
            var e = Event.current;
            float width = Bounds.width - 36, h = Bounds.height;
            bool paste = new Rect(0, 0, width+36, h).Contains(e.mousePosition) && ShortcutEditor.Matches(e, Cfg.MaterialPasteKey);
            if (paste) e.Use();
            GUI.Label(new Rect(18,38,62,30), "名称", ThemeLabelBold);
            _name = GUI.TextField(new Rect(82,38,width-64,30), _name, 48, ThemeField);
            Rect box = new Rect(18,80,width,Mathf.Max(50,h-222));
            GUI.Box(box, GUIContent.none, ThemePanel);
            if (_image != null) GUI.DrawTexture(box, _image, ScaleMode.ScaleToFit);
            else GUI.Label(new Rect(32,box.center.y-14,width-28,28), ShortcutEditor.Label(Cfg.MaterialPasteKey) + " 粘贴预览图（可选）", ThemeLabelSm);
            if (GUI.Button(new Rect(18,h-132,150,28), "粘贴预览图", ThemeButton) || paste)
            {
                try
                {
                    var image = ClipboardPreview.Paste();
                    CardImages.Destroy(ref _image);
                    _image = image;
                    _message = "";
                }
                catch (Exception ex) { _message = ex.GetBaseException().Message; }
            }
            if (_image != null && GUI.Button(new Rect(176,h-132,72,28), "清除", ThemeButton))
                CardImages.Destroy(ref _image);
            string key = _name.Trim();
            if (_confirm.Length > 0 && _confirm != key) { _confirm = ""; _message = ""; }
            GUI.Label(new Rect(18,h-98,width,44), _message.Length == 0 ? _summary : _message, ThemeLabelSm);
            if (GUI.Button(new Rect(Bounds.width-250,h-46,90,30), "取消", ThemeButton)) { Close(); return; }
            if (!GUI.Button(new Rect(Bounds.width-150,h-46,132,30), _confirm.Length > 0 ? "确认覆盖" : "确认保存", ThemeButton)) return;
            try
            {
                if (_snapshot == null) throw new InvalidOperationException("请重新复制材质");
                if (key.Length == 0 || key.Contains("\\") || key.Contains("\n")) throw new InvalidOperationException("请输入有效名称");
                if (PartMaterials.Entries().Contains(key) && _confirm != key)
                {
                    _confirm = key;
                    _message = "已有同名预设。再次确认会覆盖材质，未粘贴图片时保留原预览。";
                    return;
                }
                var path = PartMaterials.PreviewPath(key);
                byte[] preview = _image == null ? null : _image.EncodeToPNG();
                if (preview != null) Directory.CreateDirectory(Path.GetDirectoryName(path));
                PartMaterials.Save(key, _snapshot, _confirm == key);
                MaterialStatus = "已保存 " + key;
                if (preview != null)
                {
                    try
                    {
                        File.WriteAllBytes(path, preview);
                        ThumbCache.Clear();
                    }
                    catch (Exception ex) { MaterialStatus += "，预览图保存失败 " + ex.Message; }
                }
                KKPEHeightLockPlugin.Log.LogMessage(MaterialStatus);
                Close();
            }
            catch (Exception ex) { _message = ex.GetBaseException().Message; }
        }

        private static void DrawPicker()
        {
            if (!string.IsNullOrEmpty(_confirm))
            {
                GUI.Label(new Rect(24,54,Bounds.width-48,30), "删除材质「" + _confirm + "」？", ThemeLabelBold);
                GUI.Label(new Rect(24,92,Bounds.width-48,48), _message.Length > 0 ? _message :
                    "将移除预设及预览图，清除所有引用它的节点。删除前自动备份。", ThemeLabel);
                if (GUI.Button(new Rect(24,152,112,30), "取消", ThemeButton)) _confirm = _message = "";
                if (GUI.Button(new Rect(148,152,124,30), "确认删除", ThemeButton))
                {
                    try
                    {
                        PartMaterials.Delete(_confirm);
                        Names.Remove(_confirm);
                        MaterialStatus = "已删除 " + _confirm;
                        _confirm = _message = "";
                    }
                    catch (Exception ex) { _message = ex.GetBaseException().Message; }
                }
                return;
            }
            GUI.Label(new Rect(14,38,54,28), "搜索", ThemeLabel);
            string query = GUI.TextField(new Rect(68,38,Bounds.width-90,28), _search, ThemeField);
            if (query != _search) { _search = query; _scroll = Vector2.zero; }
            var names = Names.FindAll(n => n.IndexOf(_search,StringComparison.OrdinalIgnoreCase) >= 0);
            if (names.Count == 0)
                GUI.Label(new Rect(18,84,Bounds.width-36,40), _message.Length == 0 ? "暂无匹配材质" : _message, ThemeLabelSm);
            float width = Bounds.width - 48;
            var viewport = new Rect(12,78,Bounds.width-24,Bounds.height-94);
            var content = new Rect(0,0,width,TileGrid.ContentHeight(names.Count,width));
            _scroll = GUI.BeginScrollView(viewport, _scroll, content);
            for (int i=0; i<names.Count; i++)
            {
                var tile = TileGrid.Cell(i,width);
                if (tile.yMax < _scroll.y || tile.y > _scroll.y + viewport.height) continue;
                string name = names[i];
                var setting = Cfg.PartCards[_slot];
                bool selected = setting.Value == name;
                var selectRect = new Rect(tile.x, tile.y, tile.width, tile.height - 26);
                if (GUI.Button(new Rect(tile.xMax-64, tile.yMax-25, 62, 24), "删除", ThemeButtonSm)) _confirm = name;
                if (GUI.Button(selectRect, GUIContent.none, selected ? ThemeTileOn : ThemeTile))
                {
                    setting.Value = name;
                    Close();
                }
                string path = PartMaterials.PreviewPath(name);
                var box = TileGrid.ThumbRect(tile);
                if (File.Exists(path)) TileGrid.DrawImage(box, ThumbCache.Get(path));
                else GUI.Label(box, "无预览图", ThemeTileName);
                GUI.Label(TileGrid.NameRect(tile), name, ThemeTileName);
                if (selected) GUI.Label(new Rect(tile.x, tile.yMax-25, tile.width-66, 24), "当前使用", ThemeTileSub);
            }
            GUI.EndScrollView();
        }
    }

    public static partial class AutoExportPanel
    {
        internal static string MaterialStatus = "";
        private static readonly int[] MaterialOrder = { 0,1,2,3,5,4,6,7,8 };

        private static void DrawMaterialSettings()
        {
            GUILayout.Label("全局材质(测试版)", _section);
            GUILayout.Label("ME 点 Copy 后可直接粘贴，也可在弹窗保存单层。Renderer 行点「保存组」保存整组。", _labelSm);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存已复制的材质…", _btn, GUILayout.Width(176), GUILayout.Height(28)))
                MaterialDialog.Open(-1);
            if (!AutoExport.Running && GUILayout.Button("应用到选中角色", _btn, GUILayout.Width(152), GUILayout.Height(28)))
            {
                try { MaterialStatus = PartMaterials.ApplySelected(); }
                catch (Exception ex) { MaterialStatus = ex.GetBaseException().Message; }
            }
            GUILayout.EndHorizontal();
            if (MaterialStatus.Length > 0) GUILayout.Label(MaterialStatus, _labelSm);
            foreach (int slot in MaterialOrder)
            {
                HLine();
                var setting = Cfg.PartCards[slot];
                GUILayout.BeginHorizontal();
                string name = setting.Value;
                var box = GUILayoutUtility.GetRect(68,68,GUILayout.Width(68),GUILayout.Height(68));
                GUI.Box(box, GUIContent.none, _panel);
                if (!string.IsNullOrEmpty(name))
                {
                    string path = PartMaterials.PreviewPath(name);
                    if (File.Exists(path)) TileGrid.DrawImage(box, ThumbCache.Get(path));
                }
                GUILayout.Space(8);
                GUILayout.BeginVertical();
                GUILayout.Label(PartMaterials.Labels[slot], _labelBold);
                GUILayout.Label(string.IsNullOrEmpty(name) ? "(未选择)" : name, _labelSm);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("选择材质…", _btn, GUILayout.Width(140), GUILayout.Height(28))) MaterialDialog.Open(slot);
                if (GUILayout.Button("清除", _btn, GUILayout.Width(60), GUILayout.Height(28))) setting.Value = "";
                var tint = Cfg.PartColors[slot];
                tint.Value = GUILayout.Toggle(tint.Value, "替换颜色", _toggle, GUILayout.Width(116), GUILayout.Height(28));
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();
            }
        }
    }
}
