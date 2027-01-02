using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>读取和应用 MaterialEditor 材质编辑记录。</summary>
    internal class TexSnap
    {
        public string name;
        public Vector2 offset, scale;
        public bool hasOffset, hasScale;
        public byte[] png;
    }

    /// <summary>单个材质上「作者改过的属性」。没进列表的项就是作者没动过，不要写。</summary>
    internal class MatSnap
    {
        public string name;
        public string shader;
        public int? renderQueue;
        public List<KeyValuePair<string, float>> floats = new List<KeyValuePair<string, float>>();
        public List<KeyValuePair<string, Color>> colors = new List<KeyValuePair<string, Color>>();
        public List<KeyValuePair<string, bool>> keywords = new List<KeyValuePair<string, bool>>();
        public List<KeyValuePair<string, Vector4>> vectors = new List<KeyValuePair<string, Vector4>>();
        public List<KeyValuePair<string, byte[]>> cubemaps = new List<KeyValuePair<string, byte[]>>();
        public List<TexSnap> textures = new List<TexSnap>();
    }

    /// <summary>
    /// MaterialEditor 的反射桥：只跟它的角色控制器（MaterialEditorCharaController）打交道。
    ///
    /// 为什么非走反射：只有它的 CopyData 里存着作者的完整编辑，贴图连**字节**都在里面
    /// （mat.GetTexture 拿到的是显存对象，落不了盘）；zipmod 的 shader 也只有它的
    /// LoadedShaders 查得到，Shader.Find 找不到。
    ///
    /// 依赖方向单一：上层只调这里的语义方法（CopyEdits / MakeSnap / Apply / FindShader），
    /// 反射细节与失败降级全在这一层，取不到就往回退，不抛给调用方。
    /// </summary>
    internal static class MaterialEditorBridge
    {
        private const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private const BindingFlags MS = BindingFlags.Public | BindingFlags.Instance;

        private static bool _init;
        private static object _charEnum;
        private static MethodInfo _copyEdits, _copyRemove, _setShader, _setQueue, _setFloat, _setColor,
                                  _setKeyword, _setVector, _setCubemap, _setTexture, _setTexOffset, _setTexScale;
        private static FieldInfo _clipboard;
        private static object _copyData;
        private static IDictionary _loadedShaders;
        private static FieldInfo _shaderField;

        /// <summary>桥是否可用（控制器类型、CopyEdits、SetShader 任一取不到都算不可用）。</summary>
        internal static bool Available
        {
            get { return _copyEdits != null && _setShader != null && _charEnum != null; }
        }

        /// <summary>
        /// 一次性探测：不加载材质也能知道这座桥通不通，用于启动时打能力日志。
        /// 静态 CopyData / LoadedShaders 要等插件自己初始化完才有，所以探测没拿到就撤掉 _init
        /// 标记，等第一次真正用到控制器时按原路径重新初始化。
        /// </summary>
        internal static bool Probe()
        {
            try
            {
                if (!_init)
                {
                    var t = FindControllerType();
                    if (t == null) return false;
                    Init(t);
                    if (_copyData == null || _loadedShaders == null) _init = false;
                }
                return Available;
            }
            catch (Exception) { return false; }
        }

        private static Type FindControllerType()
        {
            var asms = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < asms.Length; i++)
            {
                Type[] ts;
                try { ts = asms[i].GetTypes(); }
                catch (Exception) { continue; }
                for (int k = 0; k < ts.Length; k++)
                    if (ts[k] != null && ts[k].Name == "MaterialEditorCharaController") return ts[k];
            }
            return null;
        }

        private static void Init(MonoBehaviour ctrl)
        {
            if (ctrl == null) return;
            Init(ctrl.GetType());
        }

        private static void Init(Type t)
        {
            if (_init || t == null) return;
            _init = true;
            try
            {
                foreach (var m in t.GetMethods(MS))
                {
                    int n = m.GetParameters().Length;
                    var ps = m.GetParameters();
                    if (m.Name == "MaterialCopyEdits" && n == 4) _copyEdits = m;
                    else if (m.Name == "MaterialCopyRemove" && n == 4) _copyRemove = m;
                    else if (m.Name == "SetMaterialShader" && n == 6) _setShader = m;
                    else if (m.Name == "SetMaterialShaderRenderQueue" && n == 6) _setQueue = m;
                    else if (m.Name == "SetMaterialFloatProperty" && n == 7) _setFloat = m;
                    else if (m.Name == "SetMaterialKeywordProperty" && n == 7) _setKeyword = m;
                    else if (m.Name == "SetMaterialVectorProperty" && n == 7) _setVector = m;
                    else if (m.Name == "SetMaterialCubemap" && n == 6 && ps[4].ParameterType == typeof(byte[])) _setCubemap = m;
                    else if (m.Name == "SetMaterialColorProperty" && n == 7) _setColor = m;
                    else if (m.Name == "SetMaterialTexture" && n == 6 && ps[4].ParameterType == typeof(byte[])) _setTexture = m;
                    else if (m.Name == "SetMaterialTextureOffset" && n == 7 && ps[4].ParameterType == typeof(Vector2)) _setTexOffset = m;
                    else if (m.Name == "SetMaterialTextureScale" && n == 7 && ps[4].ParameterType == typeof(Vector2)) _setTexScale = m;
                }
                if (_setShader != null)
                {
                    var ot = _setShader.GetParameters()[1].ParameterType;
                    if (ot.IsEnum) _charEnum = Enum.Parse(ot, "Character");
                }

                // 静态 CopyData / LoadedShaders 在基类上
                var baseType = t.Assembly.GetType("MaterialEditorAPI.MaterialEditorPluginBase", false);
                if (baseType != null)
                {
                    _clipboard = baseType.GetField("CopyData", BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
                    _copyData = _clipboard == null ? null : Activator.CreateInstance(_clipboard.FieldType);
                    var ls = baseType.GetField("LoadedShaders", BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
                    _loadedShaders = ls != null ? ls.GetValue(null) as IDictionary : null;
                }

                KKPEHeightLockPlugin.Log.LogMessage("SceneTools: MaterialEditor 接口已就绪"
                    + "（CopyEdits=" + (_copyEdits != null) + "，SetShader=" + (_setShader != null)
                    + "，SetTexture=" + (_setTexture != null) + "，LoadedShaders="
                    + (_loadedShaders != null ? _loadedShaders.Count.ToString() : "无") + "）");
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools: 反射 MaterialEditor 失败：" + e.Message);
            }
        }

        private static GameObject _lastGo;
        private static MonoBehaviour _lastCtrl;

        private static MonoBehaviour Controller(GameObject go)
        {
            if (go == null) return null;
            if (_lastGo == go) return _lastCtrl;
            _lastGo = go;
            _lastCtrl = null;
            var mbs = go.GetComponents<MonoBehaviour>();
            for (int i = 0; i < mbs.Length; i++)
                if (mbs[i] != null && mbs[i].GetType().Name == "MaterialEditorCharaController") { _lastCtrl = mbs[i]; break; }
            if (_lastCtrl != null) Init(_lastCtrl);
            return _lastCtrl;
        }

        // ME 的 Copy Edits 会先清空静态剪贴板。只在同步调用期间借用入口。
        internal static MatSnap Capture(GameObject go, Material mat, string name)
        {
            var ctrl = Controller(go);
            if (ctrl == null || _copyEdits == null || _charEnum == null || _copyData == null) return null;
            var previous = _clipboard.GetValue(null);
            try
            {
                _clipboard.SetValue(null, _copyData);
                _copyEdits.Invoke(ctrl, new object[] { 0, _charEnum, mat, go });
                return MakeSnap(name);
            }
            catch (Exception e) { AutoExport.Log("CopyEdits failed: " + e.GetBaseException().Message); return null; }
            finally { _clipboard.SetValue(null, previous); }
        }

        internal static bool AddLayer(GameObject go, Material primary)
        {
            // MaterialCopyRemove 对副本执行删除，只允许传入主层。
            if (primary.name.IndexOf(".MECopy", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            var ctrl = Controller(go);
            if (ctrl == null || _copyRemove == null || _charEnum == null) return false;
            try { _copyRemove.Invoke(ctrl, new object[] { 0, _charEnum, primary, go }); return true; }
            catch (Exception e) { AutoExport.Log("Skin layer: " + e.GetBaseException().Message); return false; }
        }

        /// <summary>读 CopyData → MatSnap。没有记录返回 null。</summary>
        private static MatSnap MakeSnap(string name)
        {
            if (_copyData == null) return null;
            try
            {
                var t = _copyData.GetType();
                var s = new MatSnap { name = name };

                var shaders = Get(t, "MaterialShaderList");
                if (shaders != null)
                    foreach (var it in shaders)
                    {
                        var ft = it.GetType();
                        var fn = ft.GetField("ShaderName");
                        var fr = ft.GetField("RenderQueue");
                        s.shader = fn != null ? fn.GetValue(it) as string : null;
                        var rq = fr != null ? fr.GetValue(it) : null;
                        if (rq is int) s.renderQueue = (int)rq;
                        break;
                    }

                ReadProperties(t, "MaterialFloatPropertyList", s.floats);
                ReadProperties(t, "MaterialColorPropertyList", s.colors);
                ReadProperties(t, "MaterialKeywordPropertyList", s.keywords);
                ReadProperties(t, "MaterialVectorPropertyList", s.vectors);
                ReadProperties(t, "MaterialCubemapPropertyList", s.cubemaps, "Data");

                var texs = Get(t, "MaterialTexturePropertyList");
                if (texs != null)
                    foreach (var it in texs)
                    {
                        var ft = it.GetType();
                        var fp = ft.GetField("Property");
                        var fd = ft.GetField("Data");
                        var fo = ft.GetField("Offset");
                        var fs = ft.GetField("Scale");
                        if (fp == null) continue;
                        var p = fp.GetValue(it) as string;
                        if (string.IsNullOrEmpty(p)) continue;
                        var tx = new TexSnap { name = p, png = fd != null ? fd.GetValue(it) as byte[] : null };
                        var o = fo != null ? fo.GetValue(it) : null;
                        var sc = fs != null ? fs.GetValue(it) : null;
                        if (o is Vector2) { tx.offset = (Vector2)o; tx.hasOffset = true; }
                        if (sc is Vector2) { tx.scale = (Vector2)sc; tx.hasScale = true; }
                        s.textures.Add(tx);
                    }

                if (string.IsNullOrEmpty(s.shader) && !s.renderQueue.HasValue && s.floats.Count == 0
                    && s.keywords.Count == 0 && s.vectors.Count == 0 && s.cubemaps.Count == 0
                    && s.colors.Count == 0 && s.textures.Count == 0) return null;
                return s;
            }
            catch (Exception e) { AutoExport.Log("Skin snapshot " + name + ": " + e.Message); return null; }
        }

        private static void ReadProperties<T>(Type t, string field, List<KeyValuePair<string, T>> values, string member = "Value")
        {
            var items = Get(t, field);
            if (items == null) return;
            foreach (var item in items)
            {
                var type = item.GetType();
                string key = type.GetField("Property", F)?.GetValue(item) as string;
                if (!string.IsNullOrEmpty(key) && type.GetField(member, F)?.GetValue(item) is T value)
                    values.Add(new KeyValuePair<string, T>(key, value));
            }
        }

        private static IEnumerable Get(Type t, string field)
        {
            var f = t.GetField(field, F);
            return f != null ? f.GetValue(_copyData) as IEnumerable : null;
        }

        /// <summary>把快照写到目标材质；返回 shader 是否已生效。</summary>
        internal static bool Apply(GameObject go, Material mat, MatSnap s)
        {
            var ctrl = Controller(go);
            if (ctrl == null || _setShader == null || _charEnum == null) return false;
            try
            {
                string before = mat.shader != null ? mat.shader.name : "?";

                if (!string.IsNullOrEmpty(s.shader))
                    _setShader.Invoke(ctrl, new object[] { 0, _charEnum, mat, s.shader, go, true });

                if (_setQueue != null && s.renderQueue.HasValue)
                    try { _setQueue.Invoke(ctrl, new object[] { 0, _charEnum, mat, s.renderQueue.Value, go, true }); }
                    catch (Exception) { }

                void Write<T>(MethodInfo setter, List<KeyValuePair<string, T>> values, bool setProperty = true)
                {
                    foreach (var pair in values)
                    {
                        try
                        {
                            var args = setProperty ? new object[] { 0, _charEnum, mat, pair.Key, pair.Value, go, true }
                                                   : new object[] { 0, _charEnum, mat, pair.Key, pair.Value, go };
                            setter.Invoke(ctrl, args);
                        }
                        catch (Exception e) { AutoExport.Log($"Skin {mat.name}/{pair.Key}: {e.GetBaseException().Message}"); }
                    }
                }
                Write(_setFloat, s.floats);
                Write(_setColor, s.colors);
                Write(_setVector, s.vectors);
                Write(_setCubemap, s.cubemaps, false);
                Write(_setKeyword, s.keywords);

                for (int i = 0; i < s.textures.Count; i++)
                {
                    var tx = s.textures[i];
                    if (tx.png != null && tx.png.Length > 0)
                        try
                        {
                            _setTexture.Invoke(ctrl, new object[] { 0, _charEnum, mat, tx.name, tx.png, go });
                            if (!_copiedTex.Contains(tx.name)) _copiedTex.Add(tx.name);
                        }
                        catch (Exception) { }
                    if (tx.hasOffset && _setTexOffset != null)
                        try { _setTexOffset.Invoke(ctrl, new object[] { 0, _charEnum, mat, tx.name, tx.offset, go, true }); }
                        catch (Exception) { }
                    if (tx.hasScale && _setTexScale != null)
                        try { _setTexScale.Invoke(ctrl, new object[] { 0, _charEnum, mat, tx.name, tx.scale, go, true }); }
                        catch (Exception) { }
                }

                bool ok = mat.shader != null && string.Equals(mat.shader.name, s.shader, StringComparison.OrdinalIgnoreCase);
                if (ok) NoteShader(before + " → " + (mat.shader != null ? mat.shader.name : "?"));
                return ok;
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools: 写材质失败：" + e.Message);
                return false;
            }
        }

        /// <summary>从 MaterialEditor 的 LoadedShaders 取真实 Shader 对象（zipmod shader 用 Shader.Find 找不到）。</summary>
        internal static Shader FindShader(string name)
        {
            if (string.IsNullOrEmpty(name) || _loadedShaders == null) return null;
            try
            {
                foreach (DictionaryEntry e in _loadedShaders)
                {
                    string key = e.Key as string;
                    if (key == null || key.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var data = e.Value;
                    if (data == null) continue;
                    if (_shaderField == null) _shaderField = data.GetType().GetField("Shader");
                    var sh = _shaderField != null ? _shaderField.GetValue(data) as Shader : null;
                    if (sh != null) return sh;
                }
            }
            catch (Exception) { }
            return null;
        }

        // 只是给日志用的一行摘要：换了哪些 shader、写进了哪些贴图。放在桥里边，
        // 因为写发生在 Apply 里，汇总日志由调用方打。

        private static string _shaderLog = "";
        private static readonly List<string> _copiedTex = new List<string>();

        internal static string ShaderLog { get { return _shaderLog; } }
        internal static List<string> CopiedTextures { get { return _copiedTex; } }

        internal static void ResetReport()
        {
            _shaderLog = "";
            _copiedTex.Clear();
        }

        internal static void NoteShader(string pair)
        {
            if (string.IsNullOrEmpty(pair) || _shaderLog.Length > 300) return;
            if (_shaderLog.IndexOf(pair, StringComparison.OrdinalIgnoreCase) >= 0) return;
            _shaderLog += (_shaderLog.Length > 0 ? " | " : "") + pair;
        }
    }
}
