using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Bootstrap;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KKPEHeightLock
{
    internal static partial class PartMaterials
    {
        internal static readonly string[] Keys = { "Top", "Bottom", "Bra", "Shorts", "Gloves", "Pantyhose", "Socks", "Shoes", "Accessory" };
        internal static readonly string[] Labels = { "上衣", "下衣", "胸罩", "内裤", "手套", "连裤袜", "袜子", "鞋子", "饰品" };
        private static IEnumerable<GameObject> Roots(ChaControl ci, int slot)
        {
            if (slot == Accessory)
            {
                var roots = ci.objAccessory;
                if (roots != null) foreach (var root in roots) if (root != null) yield return root;
                yield break;
            }
            var names = ClothesCatalog.Names;
            for (int i = 0; ci.objClothes != null && i < ci.objClothes.Length && i < names.Length; i++)
            {
                string key = names[i].ToLowerInvariant();
                if (key.StartsWith("shoes")) key = "shoes";
                if (key == "bot") key = "bottom";
                if (key == "panst" || key == "pantst") key = "pantyhose";
                if (ci.objClothes[i] != null && string.Equals(key, Keys[slot], StringComparison.OrdinalIgnoreCase))
                    yield return ci.objClothes[i];
            }
        }

        private static IEnumerable<Material> Materials(GameObject root)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer) || SceneTools.IsLegOverlay(r.name)) continue;
                var materials = r.materials;
                int n = materials.Length;
                while (n > 0 && materials[n-1] != null && IsOverlay(materials[n-1])) n--;
                if (n < materials.Length)
                {
                    var kept = new Material[n];
                    Array.Copy(materials, kept, n);
                    r.sharedMaterials = kept;
                    for (int j = n; j < materials.Length; j++) Object.Destroy(materials[j]);
                    materials = kept;
                }
                foreach (var m in materials)
                {
                    if (m == null || m.shader == null || SceneTools.IsLegOverlay(m.name)
                        || SkinMaterialCache.SkinBase(m.name) != null) continue;
                    yield return m;
                }
            }
        }


        private const int Accessory = 8;
        private static readonly Preset[] Templates = new Preset[Keys.Length];
        internal static bool Active { get; private set; }

        private sealed class Preset
        {
            public Shader Shader;
            public Preset[] Layers;
            public int Queue, Submeshes;
            public readonly Dictionary<string, float> Floats = new Dictionary<string, float>();
            public readonly Dictionary<string, Color> Colors = new Dictionary<string, Color>();
            public Texture2D Detail;
            public Vector2? DetailScale;
        }

        internal static void Clear()
        {
            // A preview may still reference the detail texture until the scene unloads.
            Array.Clear(Templates, 0, Templates.Length);
            Active = false;
            _skipped = 0;
        }

        private static object Field(object obj, string key) => obj.GetType().GetField(key).GetValue(obj);
        private static IList List(object obj, string key) => (IList)Field(obj, "Material" + key + "List");
        private static string Property(object prop) => ((string)Field(prop, "Property")).TrimStart('_');

        private static object Tool()
        {
            if (!Chainloader.PluginInfos.TryGetValue("org.bepinex.plugins.ShaderManagementTool", out var plugin)
                || plugin.Instance == null) throw new InvalidOperationException("未加载 KKS ShaderManagementTool");
            // SMT 2.2 otherwise resolves this against the launcher's working directory.
            var field = plugin.Instance.GetType().GetField("filePath", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field != null) field.SetValue(plugin.Instance, Path.Combine(BepInEx.Paths.PluginPath, "ShaderManagementTool.sav"));
            return plugin.Instance;
        }

        private static IDictionary Library(object tool)
        {
            if (Field(tool, "saveData") == null)
            {
                // SMT 2.2 initializes lazily. Preserve a backup before its readfile error handler can reset the file.
                string path = Path.Combine(BepInEx.Paths.PluginPath, "ShaderManagementTool.sav");
                if (File.Exists(path)) File.Copy(path, path + ".bak", true);
                tool.GetType().GetMethod("init2", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(tool, null);
            }
            return (IDictionary)Field(Field(tool, "saveData"), "saveDic");
        }

        // Explicit properties, not prefix matches: NormalMapScale, MatCapBumpScale,
        // DetailMaskScale and texture/channel switches must stay on their own assets.
        private static readonly HashSet<string> Surface = new HashSet<string>(StringComparer.Ordinal)
        {
            "DetailNormalMapScale", "NormalMapDetailScale", "DetailNormalScale",
            "FresnelAlpha", "FresnelScale", "FresnelBias", "FresnelPower",
            "Metallic", "Metalness", "Smoothness", "Glossiness", "Roughness", "Shininess",
            "Reflectance", "UseReflection", "ApplyReflection", "ReflectionNormalStrength",
            "ReflectionStrength", "ReflectionIntensity", "ReflectionBlendMode", "GSAAStrength",
            "UseSpecular", "ApplySpecular", "SpecularToon", "SpecularNormalStrength", "SpecularPower",
            "SpecularStrength", "SpecularIntensity", "SpecularBorder", "SpecularBlur", "SpecularScale",
            "StylizedMetallicBoost", "ApplySpecularFA", "UseAnisotropy", "AnisotropyScale",
            "AnisotropyTangentWidth", "AnisotropyBitangentWidth", "AnisotropyShift", "AnisotropySpecularStrength",
            "Anisotropy2ndTangentWidth", "Anisotropy2ndBitangentWidth", "Anisotropy2ndShift", "Anisotropy2ndSpecularStrength",
            "UseShadow", "ShadowStrength", "ShadowBorder", "ShadowBlur", "ShadowExtend", "ShadowNormalStrength",
            "ShadowFlatBorder", "ShadowFlatBlur", "ShadowReceive", "Shadow2ndAlpha", "Shadow2ndBorder",
            "Shadow2ndBlur", "Shadow2ndNormalStrength", "Shadow2ndReceive", "Shadow3rdAlpha", "Shadow3rdBorder",
            "Shadow3rdBlur", "Shadow3rdNormalStrength", "Shadow3rdReceive",
            "UseRimShade", "RimShadeNormalStrength", "RimShadeBorder", "RimShadeBlur", "RimShadeFresnelPower",
            "UseRim", "RimLight", "RimPower", "RimStrength", "RimIntensity", "RimMainStrength", "RimNormalStrength",
            "RimBorder", "RimBlur", "RimFresnelPower", "RimEnableLighting", "RimDirStrength", "RimDirRange",
            "RimIndirRange", "RimIndirBorder", "RimIndirBlur", "RimBlendMode",
            "UseBacklight", "BacklightMainStrength", "BacklightNormalStrength", "BacklightBorder",
            "BacklightBlur", "BacklightDirectivity", "BacklightViewStrength", "BacklightReceiveShadow"
        };

        private static readonly HashSet<string> Tints = new HashSet<string>(StringComparer.Ordinal)
        {
            "Color", "Color4", "Albedo", "BaseColor", "SpecColor", "SpecularColor", "RimColor", "RimShadeColor",
            "RimIndirColor", "ReflectionColor", "ShadowColor", "Shadow2ndColor", "Shadow3rdColor", "BacklightColor"
        };

        private static object Record(IList list, params object[] args)
            => Activator.CreateInstance(list.GetType().GetGenericArguments()[0], args);

        private static void CollectSurface(object entry, Material source)
        {
            var floats = List(entry, "FloatProperty");
            var colors = List(entry, "ColorProperty");
            for (int i = floats.Count - 1; i >= 0; i--)
                if (!Surface.Contains(Property(floats[i]))) floats.RemoveAt(i);
            for (int i = colors.Count - 1; i >= 0; i--)
                if (!Tints.Contains(Property(colors[i]))) colors.RemoveAt(i);
                else colors[i].GetType().GetField("a").SetValue(colors[i], 1f);
            if (source == null) return;

            // The clipboard contains edits only. Capture defaults as well for known
            // scalar/color properties of the actual material under the Copy button.
            var shaders = List(entry, "Shader");
            if (source.shader != null)
            {
                shaders.Clear();
                shaders.Add(Record(shaders, source.shader.name, null));
            }
            foreach (string key in Surface)
            {
                if (!source.HasProperty("_" + key)) continue;
                bool found = false;
                foreach (var f in floats) if (Property(f) == key) { found = true; break; }
                if (!found) floats.Add(Record(floats, key, source.GetFloat("_" + key)));
            }
            foreach (string key in Tints)
            {
                if (!source.HasProperty("_" + key)) continue;
                bool found = false;
                foreach (var c in colors) if (Property(c) == key) { found = true; break; }
                if (found) continue;
                var value = source.GetColor("_" + key);
                colors.Add(Record(colors, key, value.r, value.g, value.b, 1f));
            }
        }

        private static void ApplyColors(Material m, Dictionary<string, Color> colors)
        {
            foreach (var pair in colors)
            {
                var key = pair.Key;
                if (!m.HasProperty(key))
                {
                    if (key == "_BaseColor") key = "_Color";
                    else if (key == "_Color") key = "_BaseColor";
                    else continue;
                    if (!m.HasProperty(key) || colors.ContainsKey(key)) continue;
                }
                var color = pair.Value;
                color.a = m.GetColor(key).a;
                m.SetColor(key, color);
            }
        }

        internal static IDictionary Entries() => Library(Tool());

        internal static object Snapshot(Material source)
        {
            object tool = Tool();
            var translate = tool.GetType().GetMethod("translation");
            var api = translate.GetParameters()[0].ParameterType.Assembly.GetType("MaterialEditorAPI.MaterialEditorPluginBase");
            var copy = api.GetField("CopyData").GetValue(null);
            if (copy == null) throw new InvalidOperationException("请先在 MaterialEditor 复制编辑");
            // translation returns a detached container, leaving ME's clipboard intact.
            var entry = translate.Invoke(tool, new[] { copy });
            CollectSurface(entry, source);
            var textures = List(entry, "TextureProperty");
            object detail = null;
            for (int i = textures.Count - 1; i >= 0; i--)
            {
                var tex = textures[i];
                if (Property(tex) != "NormalMapDetail" || detail != null) { textures.RemoveAt(i); continue; }
                detail = tex;
                foreach (var key in new[] { "Offsetx", "Offsety" })
                    tex.GetType().GetField(key).SetValue(tex, null);
            }
            // Copy Edits can omit an unchanged scale or the entire texture record.
            if (source != null && source.HasProperty("_NormalMapDetail"))
            {
                if (detail == null)
                {
                    var type = textures.GetType().GetGenericArguments()[0];
                    detail = Activator.CreateInstance(type, new object[] { "NormalMapDetail", null, null, null, null, null });
                    textures.Add(detail);
                }
                Vector2 scale = source.GetTextureScale("_NormalMapDetail");
                detail.GetType().GetField("Scalex").SetValue(detail, scale.x);
                detail.GetType().GetField("Scaley").SetValue(detail, scale.y);
            }
            foreach (var shader in List(entry, "Shader")) shader.GetType().GetField("RenderQueue").SetValue(shader, null);
            if (List(entry, "FloatProperty").Count + List(entry, "ColorProperty").Count + textures.Count + List(entry, "Shader").Count == 0)
                throw new InvalidOperationException("复制内容没有可用的着色器、数值或细节法线");
            return entry;
        }

        internal static string Summary(object entry)
        {
            if (entry is StackSnapshot stack) return stack.Description;
            var shaders = List(entry, "Shader");
            string shader = shaders.Count == 0 ? "沿用目标着色器" : Field(shaders[0], "ShaderName") as string;
            string detail = "无细节法线";
            foreach (var texture in List(entry, "TextureProperty"))
            {
                var x = (float?)Field(texture, "Scalex");
                var y = (float?)Field(texture, "Scaley");
                detail = Field(texture, "Data") is byte[] ? "细节法线贴图" : "沿用目标细节法线";
                if (x.HasValue && y.HasValue) detail += $"   Scale X {x.Value:0.###}   Y {y.Value:0.###}";
            }
            return $"{shader}   ·   {List(entry, "FloatProperty").Count} 项质感参数   ·   {List(entry, "ColorProperty").Count} 项可选颜色\n{detail}";
        }

        internal static void Save(string name, object entry, bool replace)
        {
            object tool = Tool();
            var library = Library(tool);
            if (entry == null || string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("请先复制材质并输入名称");
            object previous = library[name];
            if (previous != null && !replace) throw new InvalidOperationException("同名预设已存在，请确认覆盖");
            var stack = entry as StackSnapshot;
            var path = StackPath(name);
            var old = File.Exists(path) ? File.ReadAllBytes(path) : null;
            try
            {
                if (stack != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    stack.Document.Save(path);
                }
                else if (old != null) File.Delete(path);
                WriteEntry(tool, library, name, stack?.First ?? entry);
            }
            catch
            {
                if (old != null) File.WriteAllBytes(path, old);
                else if (File.Exists(path)) File.Delete(path);
                throw;
            }
        }

        private static void WriteEntry(object tool, IDictionary library, string name, object entry)
        {
            string path = Path.Combine(BepInEx.Paths.PluginPath, "ShaderManagementTool.sav");
            object previous = library[name];
            bool hadFile = File.Exists(path);
            if (hadFile) File.Copy(path, path + ".bak", true);
            if (entry == null) library.Remove(name);
            else library[name] = entry;
            try { tool.GetType().GetMethod("writefile", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(tool, null); }
            catch
            {
                if (previous == null) library.Remove(name);
                else library[name] = previous;
                if (hadFile) File.Copy(path + ".bak", path, true);
                throw;
            }
        }

        internal static void Delete(string name)
        {
            if (AutoExport.Running) throw new InvalidOperationException("请等导出结束后再删除");
            var tool = Tool();
            var library = Library(tool);
            if (string.IsNullOrEmpty(name) || !library.Contains(name)) throw new InvalidOperationException("预设不存在");
            string folder = Path.Combine(BepInEx.Paths.ConfigPath, "MaterialBackups", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            File.Copy(Path.Combine(BepInEx.Paths.PluginPath, "ShaderManagementTool.sav"), Path.Combine(folder, "ShaderManagementTool.sav"));
            string image = PreviewPath(name);
            string archived = Path.Combine(folder, Path.GetFileName(image));
            if (File.Exists(image)) File.Move(image, archived);
            string stack = StackPath(name), backup = Path.Combine(folder, Path.GetFileName(stack));
            try
            {
                if (File.Exists(stack)) File.Move(stack, backup);
                WriteEntry(tool, library, name, null);
            }
            catch
            {
                if (File.Exists(backup)) File.Move(backup, stack);
                if (File.Exists(archived)) File.Move(archived, image);
                throw;
            }
            foreach (var setting in Cfg.PartCards)
                if (setting.Value == name) setting.Value = "";
            ThumbCache.Clear();
            KKPEHeightLockPlugin.Log.LogMessage("已删除材质 " + name + "，备份 " + folder);
        }

        private static Preset Read(object entry)
        {
            var preset = new Preset();
            foreach (var shader in List(entry, "Shader"))
            {
                var name = (string)Field(shader, "ShaderName");
                if (string.IsNullOrEmpty(name)) continue;
                preset.Shader = Shader.Find(name) ?? MaterialEditorBridge.FindShader(name);
                if (preset.Shader == null || !preset.Shader.isSupported)
                    throw new InvalidDataException("缺少着色器 " + name);
            }
            foreach (var prop in List(entry, "FloatProperty"))
            {
                var key = Property(prop);
                if (Surface.Contains(key)) preset.Floats["_" + key] = (float)Field(prop, "Value");
            }
            foreach (var color in List(entry, "ColorProperty"))
            {
                var key = Property(color);
                if (Tints.Contains(key))
                    preset.Colors["_" + key] = new Color((float)Field(color, "r"), (float)Field(color, "g"), (float)Field(color, "b"));
            }
            foreach (var tex in List(entry, "TextureProperty"))
            {
                if (Property(tex) != "NormalMapDetail") continue;
                var x = (float?)Field(tex, "Scalex");
                var y = (float?)Field(tex, "Scaley");
                if (x.HasValue && y.HasValue) preset.DetailScale = new Vector2(x.Value, y.Value);
                var bytes = Field(tex, "Data") as byte[];
                if (bytes == null || bytes.Length == 0) continue;
                var image = new Texture2D(2, 2, TextureFormat.RGBA32, true, true);
                if (!image.LoadImage(bytes)) { Object.Destroy(image); throw new InvalidDataException("法线贴图读取失败"); }
                preset.Detail = image;
                break;
            }
            if (preset.Shader == null && preset.Detail == null && !preset.DetailScale.HasValue && preset.Floats.Count == 0 && preset.Colors.Count == 0)
                throw new InvalidDataException("过滤后没有可应用的属性");
            return preset;
        }

        internal static IEnumerator Prepare(string[] names)
        {
            Clear();
            if (names == null || !Array.Exists(names, x => !string.IsNullOrEmpty(x))) yield break;
            MaterialEditorBridge.Probe();
            var cache = new Dictionary<string, Preset>();
            for (int i = 0; i < Math.Min(names.Length, Keys.Length); i++)
            {
                string name = names[i];
                if (string.IsNullOrEmpty(name)) continue;
                try
                {
                    if (!cache.ContainsKey(name))
                    {
                        var entry = Library(Tool())[name];
                        if (entry == null) throw new InvalidDataException("找不到预设 " + name);
                        cache[name] = ReadStack(name, entry);
                    }
                    Templates[i] = cache[name];
                    Active = true;
                }
                catch (Exception e) { AutoExport.Log("[全局材质] " + Labels[i] + " " + e.GetBaseException().Message); }
            }
        }

        internal static int Apply(ChaControl ci, bool[] colors)
        {
            int total = 0;
            for (int i = 0; i < Keys.Length; i++)
            {
                var preset = Templates[i];
                if (preset == null) continue;
                int count = 0;
                foreach (var root in Roots(ci, i))
                {
                    bool replaceColor = colors != null && i < colors.Length && colors[i];
                    if (preset.Layers != null)
                    {
                        int applied = ApplyStack(root, preset, replaceColor);
                        count += applied;
                        total += applied;
                        continue;
                    }
                    foreach (var m in Materials(root))
                    {
                        ApplyOne(m, preset, replaceColor);
                        count++;
                        total++;
                    }
                }
                if (preset != null) AutoExport.Log($"[全局材质] {Labels[i]} 应用 {count} 个材质");
            }
            return total;
        }

        private static void ApplyOne(Material m, Preset preset, bool replaceColor)
        {
            // Change only the shader and whitelisted values on the target instance.
            int queue = m.renderQueue;
            if (preset.Shader != null && preset.Shader != m.shader)
            {
                var color = m.HasProperty("_BaseColor") ? "_BaseColor" : "_Color";
                var main = m.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex";
                bool hasColor = m.HasProperty(color);
                Color tint = hasColor ? m.GetColor(color) : Color.white;
                bool hasMain = m.HasProperty(main);
                var texture = hasMain ? m.GetTexture(main) : null;
                var scale = hasMain ? m.GetTextureScale(main) : Vector2.one;
                var offset = hasMain ? m.GetTextureOffset(main) : Vector2.zero;
                // Some shaders expose both names. Fill a new alias only when
                // it had no independent value on the original material.
                string colorAlias = color == "_Color" ? "_BaseColor" : "_Color";
                string alias = main == "_MainTex" ? "_BaseMap" : "_MainTex";
                bool copyColor = hasColor && !m.HasProperty(colorAlias);
                bool copyMain = hasMain && !m.HasProperty(alias);
                m.shader = preset.Shader;
                if (copyColor && m.HasProperty(colorAlias)) m.SetColor(colorAlias, tint);
                if (copyMain && m.HasProperty(alias))
                {
                    m.SetTexture(alias, texture);
                    m.SetTextureScale(alias, scale);
                    m.SetTextureOffset(alias, offset);
                }
                m.renderQueue = queue;
            }
            if (replaceColor) ApplyColors(m, preset.Colors);
            foreach (var prop in preset.Floats)
                if (m.HasProperty(prop.Key)) m.SetFloat(prop.Key, prop.Value);
            if (preset.Detail != null && m.HasProperty("_NormalMapDetail"))
                m.SetTexture("_NormalMapDetail", preset.Detail);
            if (preset.DetailScale.HasValue && m.HasProperty("_NormalMapDetail"))
                m.SetTextureScale("_NormalMapDetail", preset.DetailScale.Value);
        }

        internal static string ApplySelected()
        {
            var studio = Singleton<Studio.Studio>.Instance;
            if (studio == null || studio.treeNodeCtrl == null || studio.treeNodeCtrl.selectNodes == null)
                throw new InvalidOperationException("请先在工作区选中角色");
            try
            {
                var prep = Prepare(Array.ConvertAll(Cfg.PartCards, c => c.Value));
                while (prep.MoveNext()) { }
                if (!Active) throw new InvalidOperationException("没有可用预设，请检查节点选择和着色器");
                int count = 0;
                var colors = Array.ConvertAll(Cfg.PartColors, c => c.Value);
                foreach (var node in studio.treeNodeCtrl.selectNodes)
                    if (studio.dicInfo.TryGetValue(node, out var obj) && obj is Studio.OCIChar oc && oc.charInfo != null)
                        count += Apply(oc.charInfo, colors);
                if (_skipped > 0) return $"已处理 {count} 个材质，跳过 {_skipped} 个子网格数量不匹配的节点";
                return count > 0 ? $"已处理 {count} 个材质" : "请选中含对应部件的角色";
            }
            finally { Clear(); }
        }

        internal static string PreviewPath(string name)
        {
            string id = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(name))
                .TrimEnd('=').Replace('/', '_').Replace('+', '-');
            return Path.Combine(BepInEx.Paths.ConfigPath, "MaterialPreviews", id + ".png");
        }

    }
}
