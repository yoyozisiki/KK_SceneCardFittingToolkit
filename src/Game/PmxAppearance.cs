using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KKPEHeightLock
{
    // PMX 2.0 的几何与蒙皮。仅在当前 Studio 场景生效，不写入原角色卡。
    internal sealed class PmxAppearance : MonoBehaviour
    {
        private Studio.OCIChar _owner;
        private SkinnedMeshRenderer _skin;
        private readonly List<Object> _assets = new List<Object>();
        private readonly List<Renderer> _hidden = new List<Renderer>();
        private BinaryReader _r;
        private Encoding _encoding;
        private string _dir;
        private int _boneSize;
        private readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        internal static void RestoreAll()
        {
            foreach (var part in Resources.FindObjectsOfTypeAll<PmxAppearance>())
            {
                if (part == null || !part.gameObject.scene.isLoaded) continue;
                foreach (var r in part._hidden) if (r != null) r.forceRenderingOff = false;
                part._hidden.Clear();
                part.gameObject.SetActive(false);
                part.transform.SetParent(null, false);
                Destroy(part.gameObject);
            }
        }

        internal static void Apply(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            MaterialEditorBridge.Probe();
            var studio = Singleton<Studio.Studio>.Instance;
            if (studio == null || studio.dicObjectCtrl == null || !File.Exists(path))
            {
                AutoExport.Log("[PMX] 场景未就绪或模型文件不存在：" + path);
                return;
            }
            RestoreAll();
            foreach (var entry in studio.dicObjectCtrl)
            {
                var oc = entry.Value as Studio.OCIChar;
                if (oc == null || oc.sex != 1 || oc.charInfo == null) continue;
                var body = oc.charInfo.rendBody as SkinnedMeshRenderer;
                if (body == null || body.GetComponentInChildren<PmxAppearance>(true) != null) continue;
                var go = new GameObject("PMX Appearance");
                go.transform.SetParent(body.transform, false);
                go.layer = body.gameObject.layer;
                var part = go.AddComponent<PmxAppearance>();
                try
                {
                    part._owner = oc;
                    part._dir = Path.GetDirectoryName(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
                    using (part._r = new BinaryReader(File.OpenRead(path))) part.Read(body);
                    foreach (var r in oc.charInfo.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r == part._skin || r.forceRenderingOff || !(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
                        if (r.GetComponentInParent<ChaControl>() != oc.charInfo) continue;
                        part._hidden.Add(r);
                        r.forceRenderingOff = true;
                    }
                    part.LateUpdate();
                    AutoExport.Log($"[PMX] obj={entry.Key} {part._skin.sharedMesh.vertexCount} 顶点，{part._skin.sharedMaterials.Length} 材质，{part._textures.Count} 贴图");
                }
                catch (Exception e)
                {
                    AutoExport.Log("[PMX] 保留原外观：" + e.Message);
                    Destroy(go);
                }
            }
        }

        private void LateUpdate()
        {
            if (_skin != null && _owner.charInfo != null)
                _skin.enabled = _owner.charInfo.visibleAll && (_owner.treeNodeObject?.visible ?? true);
        }

        private void OnDestroy()
        {
            foreach (var r in _hidden) if (r != null) r.forceRenderingOff = false;
            foreach (var obj in _assets) if (obj != null) Destroy(obj);
        }

        private int Count(int limit)
        {
            int n = _r.ReadInt32();
            if (n < 0 || n > limit) throw new InvalidDataException("PMX 数据长度越界");
            return n;
        }

        private string Text() => _encoding.GetString(_r.ReadBytes(Count(1048576)));
        private void Skip(int n) => _r.BaseStream.Seek(n, SeekOrigin.Current);
        private int Index(int size) => size == 1 ? (int)_r.ReadSByte() : size == 2 ? _r.ReadInt16() : _r.ReadInt32();
        private Vector3 Vector() => new Vector3(-_r.ReadSingle(), _r.ReadSingle(), -_r.ReadSingle());

        private Texture2D LoadTexture(string name)
        {
            string file = Path.GetFullPath(Path.Combine(_dir, name.Replace('\\', '/')));
            if (!file.StartsWith(_dir, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("贴图超出模型目录");
            if (_textures.TryGetValue(file, out var old)) return old;
            if (!File.Exists(file) || new FileInfo(file).Length > 67108864) throw new IOException("贴图缺失或过大：" + name);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            _assets.Add(tex);
            if (!tex.LoadImage(File.ReadAllBytes(file), true)) throw new InvalidDataException("不支持的贴图：" + name);
            tex.name = name;
            return _textures[file] = tex;
        }

        private void Read(SkinnedMeshRenderer body)
        {
            if (_r.ReadUInt32() != 0x20584D50 || _r.ReadSingle() != 2f || _r.ReadByte() != 8)
                throw new InvalidDataException("仅支持 PMX 2.0");
            _encoding = _r.ReadByte() == 0 ? Encoding.Unicode : Encoding.UTF8;
            int extra = _r.ReadByte(), vi = _r.ReadByte(), ti = _r.ReadByte();
            Skip(1);
            _boneSize = _r.ReadByte();
            Skip(2);
            for (int i = 0; i < 4; i++) Text();
            int n = Count(500000);
            var vertices = new Vector3[n];
            var normals = new Vector3[n];
            var uv = new Vector2[n];
            var weights = new BoneWeight[n];
            for (int i = 0; i < n; i++)
            {
                vertices[i] = Vector() * .08f;
                normals[i] = Vector();
                uv[i] = new Vector2(_r.ReadSingle(), 1f - _r.ReadSingle());
                Skip(extra * 16);
                int mode = _r.ReadByte();
                if (mode > 3) throw new InvalidDataException("不支持的蒙皮类型");
                var w = new BoneWeight { boneIndex0 = Index(_boneSize), weight0 = 1 };
                if (mode != 0) w.boneIndex1 = Index(_boneSize);
                if (mode == 2)
                {
                    w.boneIndex2 = Index(_boneSize);
                    w.boneIndex3 = Index(_boneSize);
                    w.weight0 = _r.ReadSingle(); w.weight1 = _r.ReadSingle();
                    w.weight2 = _r.ReadSingle(); w.weight3 = _r.ReadSingle();
                }
                else if (mode != 0)
                {
                    w.weight0 = _r.ReadSingle(); w.weight1 = 1 - w.weight0;
                    if (mode == 3) Skip(36);
                }
                weights[i] = w;
                Skip(4);
            }
            int[] triangles = new int[Count(3000000)];
            for (int i = 0; i < triangles.Length; i++)
                triangles[i] = vi == 1 ? (int)_r.ReadByte() : vi == 2 ? _r.ReadUInt16() : _r.ReadInt32();
            var textures = new string[Count(2048)];
            for (int i = 0; i < textures.Length; i++) textures[i] = Text();
            var materials = new Material[Count(512)];
            var mesh = new Mesh { name = "PMX", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            _assets.Add(mesh);
            mesh.vertices = vertices; mesh.normals = normals; mesh.uv = uv;
            mesh.subMeshCount = materials.Length;
            int start = 0;
            for (int i = 0; i < materials.Length; i++)
            {
                string name = Text();
                Text();
                var color = new Color(_r.ReadSingle(), _r.ReadSingle(), _r.ReadSingle(), _r.ReadSingle());
                Skip(49);
                int id = Index(ti);
                Skip(ti + 1);
                Skip(_r.ReadByte() == 0 ? ti : 1);
                Text();
                int length = Count(triangles.Length - start);
                int[] faces = new int[length];
                Array.Copy(triangles, start, faces, 0, length);
                mesh.SetTriangles(faces, i);
                start += length;
                var mat = new Material(Shader.Find("Standard")) { name = name };
                _assets.Add(mat);
                var tex = id < 0 ? Texture2D.whiteTexture : LoadTexture(textures[id]);
                bool face = name == "顔" || name.Contains("頭部") || name.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!GlossMaterial.Apply(mat, tex, color, name.ToLowerInvariant().Contains("hair"), color.a < .999f ? 3000 : 2450, true, face))
                    throw new InvalidOperationException("无可用 shader");
                materials[i] = mat;
            }
            Bind(body, mesh, weights, materials);
        }
        private void Bind(SkinnedMeshRenderer body, Mesh mesh, BoneWeight[] weights, Material[] materials)
        {
            int n = Count(8192);
            var names = new Dictionary<string, int>();
            var pos = new Vector3[n];
            var parent = new int[n];
            for (int i = 0; i < n; i++)
            {
                names[Text()] = i;
                Text();
                pos[i] = Vector() * .08f;
                parent[i] = Index(_boneSize);
                Skip(4);
                int flags = _r.ReadUInt16();
                Skip((flags & 1) != 0 ? _boneSize : 12);
                if ((flags & 768) != 0) Skip(_boneSize + 4);
                if ((flags & 1024) != 0) Skip(12);
                if ((flags & 2048) != 0) Skip(24);
                if ((flags & 8192) != 0) Skip(4);
                if ((flags & 32) == 0) continue;
                Skip(_boneSize + 8);
                for (int j = Count(8192); j > 0; j--)
                {
                    Skip(_boneSize);
                    if (_r.ReadByte() != 0) Skip(24);
                }
            }
            var bones = body.bones;
            var rest = body.sharedMesh.bindposes;
            var targets = new Dictionary<string, int>();
            for (int i = 0; i < bones.Length; i++) if (bones[i] != null) targets[bones[i].name] = i;
            var used = new List<Transform>();
            var binds = new List<Matrix4x4>();
            var map = new Dictionary<int, int>();
            // 由 PMX A 姿势与 KKS 绑定姿势的关节连线计算局部旋转和长度。
            Action<string,string,string,string> link = (src,dst,end,tip) =>
            {
                if (!names.TryGetValue(src, out int a) || !targets.TryGetValue(dst, out int b)) return;
                Vector3 origin = rest[b].inverse.MultiplyPoint3x4(Vector3.zero);
                var rotation = Quaternion.identity;
                float factor = 1;
                if (end != null && names.TryGetValue(end, out int c) && targets.TryGetValue(tip, out int d))
                {
                    Vector3 from = pos[c] - pos[a];
                    Vector3 to = rest[d].inverse.MultiplyPoint3x4(Vector3.zero) - origin;
                    if (from.magnitude > .001f && to.magnitude > .001f)
                    {
                        rotation = Quaternion.FromToRotation(from, to);
                        factor = Mathf.Clamp(to.magnitude / from.magnitude, .65f, 1.35f);
                    }
                }
                map[a] = used.Count;
                used.Add(bones[b]);
                binds.Add(rest[b] * Matrix4x4.TRS(origin, rotation, Vector3.one * factor) * Matrix4x4.Translate(-pos[a]));
            };
            link("下半身","cf_s_waist02",null,null);
            link("上半身","cf_s_spine01","上半身1","cf_s_spine02");
            link("上半身1","cf_s_spine02","上半身2","cf_s_spine03");
            link("上半身2","cf_s_spine03","首","cf_s_neck");
            link("首","cf_s_neck","頭","cf_s_head");
            link("頭","cf_s_head",null,null);
            foreach (string side in new[] { "左", "右" })
            {
                string suffix = side == "左" ? "_L" : "_R";
                link(side+"腕","cf_s_arm01"+suffix,side+"ひじ","cf_s_forearm01"+suffix);
                link(side+"ひじ","cf_s_forearm01"+suffix,side+"手首","cf_s_hand"+suffix);
                link(side+"手首","cf_s_hand"+suffix,side+"ひじ","cf_s_forearm01"+suffix);
                string[] fingers = { "親指", "人指", "中指", "薬指", "小指" };
                string[] digits = { "thumb", "index", "middle", "ring", "little" };
                for (int finger = 0; finger < fingers.Length; finger++)
                {
                    string src = side + fingers[finger], dst = "cf_j_" + digits[finger];
                    for (int k = 1; k <= 3; k++)
                    {
                        int next = k == 3 ? 2 : k + 1;
                        int offset = finger == 0 ? 1 : 0;
                        link(src + (char)('０' + k - offset), dst + "0" + k + suffix,
                            src + (char)('０' + next - offset), dst + "0" + next + suffix);
                    }
                }
                link(side+"足","cf_s_thigh01"+suffix,side+"ひざ","cf_s_leg01"+suffix);
                link(side+"ひざ","cf_s_leg01"+suffix,side+"足首","cf_j_foot"+suffix);
                link(side+"足首","cf_j_foot"+suffix,null,null);
            }
            foreach (var required in new[] { "下半身", "上半身", "頭", "左足", "右足", "左腕", "右腕", "左ひざ", "右ひざ" })
                if (!names.ContainsKey(required) || !map.ContainsKey(names[required]))
                    throw new InvalidDataException("缺少 PMX 或 KKS 身体绑定点：" + required);
            var lookup = new int[n];
            for (int i = 0; i < n; i++)
            {
                int j = i;
                for (int k = 0; k < n && j >= 0 && j < n; k++, j = parent[j])
                    if (map.TryGetValue(j, out lookup[i])) break;
            }
            Func<int,int> resolve = i => i < 0 || i >= n ? 0 : lookup[i];
            for (int i = 0; i < weights.Length; i++)
            {
                var w = weights[i];
                w.boneIndex0 = resolve(w.boneIndex0); w.boneIndex1 = resolve(w.boneIndex1);
                w.boneIndex2 = resolve(w.boneIndex2); w.boneIndex3 = resolve(w.boneIndex3);
                weights[i] = w;
            }
            mesh.bindposes = binds.ToArray();
            mesh.boneWeights = weights;
            mesh.RecalculateBounds();
            _skin = gameObject.AddComponent<SkinnedMeshRenderer>();
            _skin.bones = used.ToArray();
            _skin.rootBone = body.rootBone;
            _skin.sharedMesh = mesh;
            _skin.sharedMaterials = materials;
            _skin.updateWhenOffscreen = true;
            _skin.localBounds = new Bounds(Vector3.zero, Vector3.one * 5);
        }
    }
}
