using System;
using System.IO;
using System.Xml.Linq;
using System.Linq;
using UnityEngine;

namespace KKPEHeightLock
{
    internal static partial class PartMaterials
    {
        // SMT stores the base material. Only extra draws need additional properties.
        private sealed class StackSnapshot
        {
            public object First;
            public string Description;
            public XElement Document;
        }

        private static string StackPath(string name) => Path.ChangeExtension(PreviewPath(name), ".layers.xml");

        private static int MeshCount(Renderer renderer)
        {
            var mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;
            return mesh == null ? 0 : mesh.subMeshCount;
        }

        private static byte[] DetailBytes(Texture texture)
        {
            if (texture == null || texture.dimension != UnityEngine.Rendering.TextureDimension.Tex2D) return null;
            var old = RenderTexture.active;
            var temp = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Texture2D image = null;
            try
            {
                Graphics.Blit(texture, temp);
                RenderTexture.active = temp;
                image = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false, true);
                image.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                image.Apply();
                return image.EncodeToPNG();
            }
            finally
            {
                RenderTexture.active = old;
                RenderTexture.ReleaseTemporary(temp);
                if (image != null) UnityEngine.Object.Destroy(image);
            }
        }

        private static object NewEntry(Type type)
        {
            var entry = Activator.CreateInstance(type);
            foreach (var f in type.GetFields())
                if (f.GetValue(entry) == null) f.SetValue(entry, Activator.CreateInstance(f.FieldType));
            return entry;
        }

        internal static object Capture(Renderer renderer)
        {
            var materials = renderer.sharedMaterials;
            int n = MeshCount(renderer);
            if (n < 1 || materials.Length < n || materials.Length > 64)
                throw new InvalidOperationException("无法匹配子网格与材质槽");
            var stack = new StackSnapshot { Document = new XElement("Renderer", new XAttribute("submeshes", n)) };
            var type = Tool().GetType().GetNestedType("CopyContainerCP");
            for (int i = 0; i < materials.Length; i++)
            {
                var m = materials[i];
                if (m == null || m.shader == null) throw new InvalidOperationException("材质槽为空 " + i);
                var entry = NewEntry(type);
                CollectSurface(entry, m);
                var layer = new XElement("Layer", new XAttribute("shader", m.shader.name), new XAttribute("queue", m.renderQueue));
                stack.Document.Add(layer);
                if (i >= n && m.HasProperty("_Alpha")) layer.SetAttributeValue("alpha", m.GetFloat("_Alpha"));
                if (m.HasProperty("_NormalMapDetail"))
                {
                    var scale = m.GetTextureScale("_NormalMapDetail");
                    var bytes = DetailBytes(m.GetTexture("_NormalMapDetail"));
                    if (i == 0)
                    {
                        var textures = List(entry, "TextureProperty");
                        textures.Add(Record(textures, "NormalMapDetail", bytes, null, null, scale.x, scale.y));
                    }
                    else layer.Add(new XElement("Detail", new XAttribute("x", scale.x), new XAttribute("y", scale.y),
                        bytes == null ? "" : Convert.ToBase64String(bytes)));
                }
                if (i == 0) { stack.First = entry; continue; }
                foreach (var f in List(entry, "FloatProperty"))
                    layer.Add(new XElement("Float", new XAttribute("key", Property(f)), Field(f, "Value")));
                foreach (var c in List(entry, "ColorProperty"))
                    layer.Add(new XElement("Color", new XAttribute("key", Property(c)),
                        new XAttribute("r", Field(c, "r")), new XAttribute("g", Field(c, "g")), new XAttribute("b", Field(c, "b"))));
            }
            stack.Description = $"{renderer.name}   ·   {n} 个子网格   ·   {materials.Length} 个材质槽\n"
                + string.Join(" → ", Array.ConvertAll(materials, x => x.shader.name));
            return stack;
        }

        private static object ReadExtra(Type type, XElement layer)
        {
            var entry = NewEntry(type);
            var shaders = List(entry, "Shader");
            shaders.Add(Record(shaders, (string)layer.Attribute("shader"), null));
            var floats = List(entry, "FloatProperty");
            foreach (var f in layer.Elements("Float"))
                floats.Add(Record(floats, (string)f.Attribute("key"), (float)f));
            var colors = List(entry, "ColorProperty");
            foreach (var c in layer.Elements("Color"))
                colors.Add(Record(colors, (string)c.Attribute("key"), (float)c.Attribute("r"),
                    (float)c.Attribute("g"), (float)c.Attribute("b"), 1f));
            var detail = layer.Element("Detail");
            if (detail != null)
            {
                var textures = List(entry, "TextureProperty");
                textures.Add(Record(textures, "NormalMapDetail", Convert.FromBase64String(detail.Value),
                    null, null, (float)detail.Attribute("x"), (float)detail.Attribute("y")));
            }
            return entry;
        }

        private static Preset ReadStack(string name, object entry)
        {
            string path = StackPath(name);
            if (!File.Exists(path)) return Read(entry);
            var stack = XElement.Load(path);
            int n = (int)stack.Attribute("submeshes");
            var layers = stack.Elements("Layer").ToArray();
            if (n < 1 || layers.Length < n || layers.Length > 64) throw new InvalidDataException("无效的材质槽数量");
            var group = new Preset { Submeshes = n, Layers = new Preset[layers.Length] };
            for (int i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                var p = group.Layers[i] = Read(i == 0 ? entry : ReadExtra(entry.GetType(), layer));
                if (p.Shader == null || p.Shader.name != (string)layer.Attribute("shader"))
                    throw new InvalidDataException("着色器不匹配 " + (string)layer.Attribute("shader"));
                p.Queue = (int)layer.Attribute("queue");
                if (i >= n && layer.Attribute("alpha") != null) p.Floats["_Alpha"] = (float)layer.Attribute("alpha");
            }
            return group;
        }

        private static int _skipped;
        private const string OverlayTag = "SCTGeneratedOverlay";
        private static bool IsOverlay(Material material) => material.GetTag(OverlayTag, false) == "1";

        private static int ApplyStack(GameObject root, Preset group, bool replaceColor)
        {
            int count = 0;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer) || SceneTools.IsLegOverlay(r.name)) continue;
                var old = r.sharedMaterials;
                if (MeshCount(r) != group.Submeshes || old.Length < group.Submeshes)
                {
                    _skipped++;
                    AutoExport.Log("[全局材质] 子网格数量不匹配，跳过 " + r.name);
                    continue;
                }
                if (Array.Exists(old, m => m == null || m.shader == null || SceneTools.IsLegOverlay(m.name)
                    || SkinMaterialCache.SkinBase(m.name) != null)) continue;
                // Extra slots redraw the last submesh. Replace the stack, never append on reapply.
                old = r.materials;
                var next = new Material[group.Layers.Length];
                for (int i = 0; i < next.Length; i++)
                {
                    var p = group.Layers[i];
                    var target = old[Math.Min(i, group.Submeshes - 1)];
                    var m = next[i] = i < group.Submeshes ? target : new Material(target);
                    m.name = target.name + (i < group.Submeshes ? "" : ".SCTLayer" + i);
                    ApplyOne(m, p, replaceColor);
                    if (i >= group.Submeshes) m.SetOverrideTag(OverlayTag, "1");
                    m.renderQueue = p.Queue;
                }
                r.sharedMaterials = next;
                for (int i = group.Submeshes; i < old.Length; i++)
                    if (IsOverlay(old[i])) UnityEngine.Object.Destroy(old[i]);
                count += next.Length;
            }
            return count;
        }
    }
}
