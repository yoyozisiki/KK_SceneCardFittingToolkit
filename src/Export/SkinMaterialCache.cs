using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace KKPEHeightLock
{
    internal sealed class SkinSnapshot
    {
        internal readonly List<MatSnap> Materials = new List<MatSnap>();
        internal byte[] BodyOver;
        internal bool HasData => Materials.Count > 0 || BodyOver != null;
    }
    /// <summary>
    /// 全局皮肤：把模板卡作者在 MaterialEditor 里做过的编辑缓存下来，再整份套到场景里所有 female 的身体/脸材质。
    ///
    /// 数据来源和 MaterialEditor 的 Copy Edits 一致（控制器里的 CopyData），因此只写作者改过的
    /// shader / 浮点 / 颜色 / 贴图（含贴图平铺），不碰作者没动过的 _AlphaMaskMode、_Cutoff、混合模式，
    /// 身体不会被错误镂空。缓存文件：BepInEx/config/SkinCache/skin_&lt;hash&gt;.bin
    /// </summary>
    public static class SkinMaterialCache
    {
        private const string Magic = "KKSKIN01";
        private const int Version = 16;    // 缓存格式/取材质规则变了就 +1，旧文件自动重建

        private static SkinSnapshot _cache;
        private static string _cacheKey;

        public static string CachePathFor(string cardPath)
        {
            try
            {
                var fi = new FileInfo(cardPath);
                long len = fi.Exists ? fi.Length : 0;
                long ticks = fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0;
                string key = cardPath.ToLowerInvariant() + "|" + len + "|" + ticks;
                uint h = 2166136261u;                       // FNV-1a，够用且不引 MD5
                for (int i = 0; i < key.Length; i++) { h ^= key[i]; h *= 16777619u; }
                string dir = Path.Combine(BepInEx.Paths.ConfigPath, "SkinCache");
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "skin_" + h.ToString("x8") + ".bin");
            }
            catch (Exception) { return null; }
        }

        public static bool HasCache(string cardPath)
        {
            var p = CachePathFor(cardPath);
            if (string.IsNullOrEmpty(p) || !File.Exists(p)) return false;
            try
            {
                using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read))
                using (var r = new BinaryReader(fs))
                    return r.ReadString() == Magic && r.ReadInt32() == Version;
            }
            catch (Exception) { return false; }
        }

        /// <summary>确保缓存存在：第一次临时加载模板卡把材质存盘，之后直接返回。</summary>
        public static IEnumerator EnsureCache(string cardPath)
        {
            if (string.IsNullOrEmpty(cardPath) || !File.Exists(cardPath)) yield break;
            if (HasCache(cardPath)) yield break;

            var studio = Singleton<Studio.Studio>.Instance;
            if (studio == null || studio.dicObjectCtrl == null) yield break;

            // 记下现有角色：既要排除临时角色，也要还原显隐
            var existing = new List<Studio.OCIChar>();
            var visAll = new List<bool>();
            foreach (var kv in studio.dicObjectCtrl)
            {
                var oc = kv.Value as Studio.OCIChar;
                if (oc == null || oc.charInfo == null) continue;
                existing.Add(oc);
                bool v = true;
                try { v = oc.charInfo.visibleAll; } catch (Exception) { }
                visAll.Add(v);
            }

            try { studio.AddFemale(cardPath); }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools: 缓存皮肤时 AddFemale 失败：" + e.Message);
                yield break;
            }

            // 立刻藏起来，别让玩家看到临时角色
            for (int f = 0; f < 3; f++) yield return null;
            try
            {
                foreach (var kv in studio.dicObjectCtrl)
                {
                    var oc = kv.Value as Studio.OCIChar;
                    if (oc == null || existing.Contains(oc) || oc.charInfo == null) continue;
                    try { oc.charInfo.visibleAll = false; } catch (Exception) { }
                    try { if (oc.treeNodeObject != null) oc.treeNodeObject.SetVisible(false); } catch (Exception) { }
                }
            }
            catch (Exception) { }

            // 等模型建好
            Studio.OCICharFemale temp = null;
            for (int f = 0; f < 600; f++)
            {
                yield return null;
                try
                {
                    foreach (var kv in studio.dicObjectCtrl)
                    {
                        var oc = kv.Value as Studio.OCICharFemale;
                        if (oc == null || oc.charInfo == null || existing.Contains(oc)) continue;
                        var rs = oc.charInfo.GetComponentsInChildren<Renderer>(true);
                        if (rs != null && rs.Length > 0) { temp = oc; break; }
                    }
                }
                catch (Exception) { }
                if (temp != null) break;
            }

            if (temp != null)
            {
                for (int f = 0; f < 5; f++) yield return null;
                var snaps = ExtractFrom(temp);
                if (snaps.HasData) Save(cardPath, snaps);
                else KKPEHeightLockPlugin.Log.LogWarning("SceneTools: 模板卡里没找到 cf_m_body / cf_m_face 的材质编辑记录");
            }
            else
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools: 缓存皮肤时模板角色没能加载出来");
            }

            // 删临时角色 + 还原显隐
            try
            {
                if (temp != null)
                {
                    var node = temp.treeNodeObject;
                    if (node != null) Studio.Studio.DeleteNode(node);
                    else temp.OnDelete();
                }
            }
            catch (Exception) { try { if (temp != null) temp.OnDelete(); } catch (Exception) { } }

            for (int i = 0; i < existing.Count && i < visAll.Count; i++)
            {
                try { existing[i].charInfo.visibleAll = visAll[i]; } catch (Exception) { }
            }
        }

        internal static SkinSnapshot ExtractFrom(Studio.OCIChar src)
        {
            var skin = new SkinSnapshot { BodyOver = BodyOverlay.Read(src.charInfo) };
            var list = skin.Materials;
            try
            {
                var go = src.charInfo != null ? src.charInfo.gameObject : null;
                var rs = src.charInfo.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rs.Length; i++)
                {
                    var r = rs[i];
                    if (r == null) continue;
                    var ms = r.sharedMaterials;
                    if (ms == null) continue;
                    for (int m = 0; m < ms.Length; m++)
                    {
                        var mat = ms[m];
                        if (mat == null) continue;
                        string key = CleanName(mat.name);
                        if (SkinBase(key) == null || list.Exists(x => string.Equals(x.name, key, StringComparison.OrdinalIgnoreCase))) continue;

                        var snap = MaterialEditorBridge.Capture(go, mat, key);
                        if (snap != null) list.Add(snap);
                    }
                }
            }
            catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("SceneTools: 提取皮肤材质失败：" + e.Message); }
            return skin;
        }

        private static MatSnap Find(List<MatSnap> list, string key)
        {
            string kind = SkinBase(key);
            if (kind == null) return null;
            string layer = CopySuffix(key);
            MatSnap sameLayer = null, primary = null, first = null;
            foreach (var snap in list)
            {
                if (string.Equals(snap.name, key, StringComparison.OrdinalIgnoreCase)) return snap;
                if (SkinBase(snap.name) != kind) continue;
                string suffix = CopySuffix(snap.name);
                if (sameLayer == null && string.Equals(suffix, layer, StringComparison.OrdinalIgnoreCase)) sameLayer = snap;
                if (primary == null && suffix == null) primary = snap;
                if (first == null) first = snap;
            }
            // 模板与目标的数字后缀可能不同。优先同编号副本，再回退到主材质。
            return sameLayer ?? primary ?? first;
        }

        private static string CopySuffix(string name)
        {
            int index = name.LastIndexOf(".MECopy", StringComparison.OrdinalIgnoreCase);
            return index < 0 ? null : name.Substring(index);
        }

        private static void Save(string cardPath, SkinSnapshot skin)
        {
            var snaps = skin.Materials;
            var path = CachePathFor(cardPath);
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                using (var w = new BinaryWriter(fs))
                {
                    w.Write(Magic);
                    w.Write(Version);
                    w.Write(skin.BodyOver?.Length ?? 0);
                    if (skin.BodyOver != null) w.Write(skin.BodyOver);
                    w.Write(snaps.Count);
                    for (int i = 0; i < snaps.Count; i++)
                    {
                        var s = snaps[i];
                        w.Write(s.name ?? "");
                        w.Write(s.shader ?? "");
                        w.Write(s.renderQueue.HasValue);
                        if (s.renderQueue.HasValue) w.Write(s.renderQueue.Value);

                        w.Write(s.floats.Count);
                        for (int k = 0; k < s.floats.Count; k++)
                        {
                            w.Write(s.floats[k].Key ?? "");
                            w.Write(s.floats[k].Value);
                        }
                        w.Write(s.colors.Count);
                        for (int k = 0; k < s.colors.Count; k++)
                        {
                            w.Write(s.colors[k].Key ?? "");
                            var c = s.colors[k].Value;
                            w.Write(c.r); w.Write(c.g); w.Write(c.b); w.Write(c.a);
                        }
                        w.Write(s.keywords.Count);
                        foreach (var p in s.keywords) { w.Write(p.Key); w.Write(p.Value); }
                        w.Write(s.vectors.Count);
                        foreach (var p in s.vectors)
                        {
                            var v = p.Value;
                            w.Write(p.Key); w.Write(v.x); w.Write(v.y); w.Write(v.z); w.Write(v.w);
                        }
                        w.Write(s.cubemaps.Count);
                        foreach (var p in s.cubemaps) { w.Write(p.Key); w.Write(p.Value.Length); w.Write(p.Value); }
                        w.Write(s.textures.Count);
                        for (int k = 0; k < s.textures.Count; k++)
                        {
                            var t = s.textures[k];
                            w.Write(t.name ?? "");
                            w.Write(t.offset.x); w.Write(t.offset.y);
                            w.Write(t.scale.x); w.Write(t.scale.y);
                            w.Write(t.hasOffset); w.Write(t.hasScale);
                            if (t.png != null) { w.Write(t.png.Length); w.Write(t.png); }
                            else w.Write(0);
                        }
                    }
                }

                int tex = 0, withPng = 0;
                for (int i = 0; i < snaps.Count; i++)
                    for (int k = 0; k < snaps[i].textures.Count; k++)
                    {
                        tex++;
                        var png = snaps[i].textures[k].png;
                        if (png != null && png.Length > 0) withPng++;
                    }
                KKPEHeightLockPlugin.Log.LogMessage(
                    "SceneTools: 皮肤材质已缓存 → " + Path.GetFileName(path)
                    + "（" + snaps.Count + " 个材质，" + tex + " 张贴图，其中 " + withPng + " 张有数据）");
            }
            catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("SceneTools: 写皮肤缓存失败：" + e.Message); }
        }

        private static SkinSnapshot Load(string cardPath)
        {
            var path = CachePathFor(cardPath);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                using (var r = new BinaryReader(fs))
                {
                    if (r.ReadString() != Magic || r.ReadInt32() != Version) return null;
                    int size = r.ReadInt32();
                    if (size < 0 || size > fs.Length - fs.Position) return null;
                    var skin = new SkinSnapshot { BodyOver = size > 0 ? r.ReadBytes(size) : null };
                    int n = r.ReadInt32();
                    var list = skin.Materials;
                    for (int i = 0; i < n; i++)
                    {
                        var s = new MatSnap();
                        s.name = r.ReadString();
                        s.shader = r.ReadString();
                        if (r.ReadBoolean()) s.renderQueue = r.ReadInt32();

                        int fc = r.ReadInt32();
                        for (int k = 0; k < fc; k++)
                            s.floats.Add(new KeyValuePair<string, float>(r.ReadString(), r.ReadSingle()));

                        int cc = r.ReadInt32();
                        for (int k = 0; k < cc; k++)
                        {
                            string key = r.ReadString();
                            s.colors.Add(new KeyValuePair<string, Color>(key,
                                new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle())));
                        }

                        int kc = r.ReadInt32();
                        for (int k = 0; k < kc; k++)
                            s.keywords.Add(new KeyValuePair<string, bool>(r.ReadString(), r.ReadBoolean()));
                        int vc = r.ReadInt32();
                        for (int k = 0; k < vc; k++)
                            s.vectors.Add(new KeyValuePair<string, Vector4>(r.ReadString(),
                                new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle())));
                        int mc = r.ReadInt32();
                        for (int k = 0; k < mc; k++)
                            s.cubemaps.Add(new KeyValuePair<string, byte[]>(r.ReadString(), r.ReadBytes(r.ReadInt32())));
                        int tc = r.ReadInt32();
                        for (int k = 0; k < tc; k++)
                        {
                            var t = new TexSnap();
                            t.name = r.ReadString();
                            t.offset = new Vector2(r.ReadSingle(), r.ReadSingle());
                            t.scale = new Vector2(r.ReadSingle(), r.ReadSingle());
                            t.hasOffset = r.ReadBoolean();
                            t.hasScale = r.ReadBoolean();
                            int len = r.ReadInt32();
                            if (len > 0) t.png = r.ReadBytes(len);
                            s.textures.Add(t);
                        }
                        list.Add(s);
                    }
                    return skin;
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools: 读皮肤缓存失败：" + e.Message);
                return null;
            }
        }

        /// <summary>
        /// 首次应用和隔帧补写都只修改现有材质。保留 reapply 参数兼容已有调用。
        /// </summary>
        public static void ApplyToAll(string cardPath, bool reapply = false)
        {
            if (string.IsNullOrEmpty(cardPath)) return;
            string cacheKey = CachePathFor(cardPath);
            if (_cache == null || _cacheKey != cacheKey)
            {
                _cache = Load(cardPath);
                _cacheKey = cacheKey;
            }
            if (_cache == null || !_cache.HasData)
            {
                KKPEHeightLockPlugin.Log.LogWarning("SceneTools: 皮肤缓存为空，跳过应用");
                return;
            }

            ApplyMaterials(_cache, null);
        }

        internal static void Apply(CardContext context)
        {
            if (context.Options.ReuseOriginalSkin) ApplyMaterials(null, context.OriginalSkins);
            else ApplyToAll(context.Options.GlobalSkinCard);
        }

        private static void EnsureLayers(GameObject go, Renderer[] renderers, List<MatSnap> edits)
        {
            if (!edits.Exists(s => CopySuffix(s.name) != null)) return;
            var originals = new Dictionary<Renderer, Material[]>();
            foreach (var r in renderers)
            {
                if (r == null) continue;
                var ms = r.sharedMaterials;
                if (Array.Exists(ms, m => m && SkinBase(m.name) != null)) originals[r] = ms;
            }
            try
            {
                foreach (var pair in originals)
                foreach (var primary in pair.Value)
                {
                    if (!primary || CopySuffix(primary.name) != null) continue;
                    string kind = SkinBase(primary.name);
                    if (kind == null) continue;
                    foreach (var edit in edits)
                    {
                        string suffix = CopySuffix(edit.name);
                        if (suffix == null || SkinBase(edit.name) != kind) continue;
                        string target = CleanName(primary.name) + suffix;
                        if (Array.Exists(pair.Key.sharedMaterials, m => m && string.Equals(CleanName(m.name), target, StringComparison.OrdinalIgnoreCase))) continue;
                        if (!MaterialEditorBridge.AddLayer(go, primary))
                        {
                            AutoExport.Log("[皮肤副本] 无法创建 " + target);
                            break;
                        }
                    }
                }
            }
            finally
            {
                // ME 5.0 建层时会克隆脸和身体。保留新增槽，将原槽重新接回游戏更新遮罩的材质。
                foreach (var pair in originals)
                {
                    var ms = pair.Key.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < pair.Value.Length && i < ms.Length; i++)
                    {
                        var old = pair.Value[i];
                        if (!old || !ms[i] || old == ms[i] || CleanName(ms[i].name) != CleanName(old.name)) continue;
                        ms[i] = old;
                        changed = true;
                    }
                    if (changed) pair.Key.sharedMaterials = ms;
                }
            }
        }

        private static void ApplyMaterials(SkinSnapshot template, Dictionary<Studio.OCIChar, SkinSnapshot> originals)
        {
            var studio = Singleton<Studio.Studio>.Instance;
            if (studio == null || studio.dicObjectCtrl == null) return;

            int mats = 0, failed = 0;
            MaterialEditorBridge.ResetReport();
            foreach (var kv in studio.dicObjectCtrl)
            {
                var oc = kv.Value as Studio.OCIChar;
                if (oc == null || oc.sex != 1 || oc.charInfo == null) continue;
                var skin = template;
                if (originals != null && !originals.TryGetValue(oc, out skin)) continue;
                try
                {
                    // 与 ME 的角色材质路径一致。读取 Renderer.materials 会克隆身体材质，
                    // 导致游戏通过 customMatBody 更新的服装遮罩无法传递到渲染器。
                    BodyOverlay.Apply(oc.charInfo, skin.BodyOver);
                    var edits = skin.Materials;
                    if (edits.Count == 0) continue;
                    var go = oc.charInfo.gameObject;
                    var rs = oc.charInfo.GetComponentsInChildren<Renderer>(true);
                    EnsureLayers(go, rs, edits);
                    for (int i = 0; i < rs.Length; i++)
                    {
                        var r = rs[i];
                        if (r == null) continue;
                        var ms = r.sharedMaterials;
                        if (ms == null) continue;
                        for (int m = 0; m < ms.Length; m++)
                        {
                            var mat = ms[m];
                            if (mat == null) continue;
                            string key = CleanName(mat.name);
                            var snap = Find(edits, key);
                            if (snap == null) continue;
                            ApplyOne(go, mat, snap);
                            if (mat.name.IndexOf(".MECopy", StringComparison.OrdinalIgnoreCase) >= 0)
                                AutoExport.Log($"[皮肤副本] {r.name}/{mat.name} 实际 {mat.shader?.name}，目标 {snap.shader}");
                            mats++;
                        }
                    }
                    // 写完不要再调 Reload / SetBodyBaseMaterial：会重建材质把改动盖掉。
                }
                catch (Exception e)
                {
                    failed++;
                    KKPEHeightLockPlugin.Log.LogWarning("SceneTools: 应用皮肤失败：" + e.Message);
                }
            }

            KKPEHeightLockPlugin.Log.LogMessage(
                "SceneTools: 全局皮肤应用 " + mats + " 个材质"
                + (failed > 0 ? "（失败 " + failed + "）" : "")
                + (MaterialEditorBridge.ShaderLog.Length > 0 ? "；shader：" + MaterialEditorBridge.ShaderLog : "")
                + (MaterialEditorBridge.CopiedTextures.Count > 0
                    ? "；贴图：" + string.Join(", ", MaterialEditorBridge.CopiedTextures.ToArray()) : ""));
        }

        private static void ApplyOne(GameObject go, Material mat, MatSnap s)
        {
            if (MaterialEditorBridge.Apply(go, mat, s)) return;

            // 控制器没能换 shader（少数材质 ME 不收），退一步直接赋 Shader 对象
            var sh = MaterialEditorBridge.FindShader(s.shader);
            if (sh == null) return;
            MaterialEditorBridge.NoteShader((mat.shader != null ? mat.shader.name : "?") + " → " + (sh.name ?? "?"));
            mat.shader = sh;
        }

        /// <summary>
        /// 只认 cf_m_ 后面那个英文词正好是 body / face 的材质：
        /// cf_m_body、cf_m_body_00、cf_m_body00 → body；cf_m_bodyteights（连裤袜）→ 不是。
        /// </summary>
        internal static string SkinBase(string matName)
        {
            string n = CleanName(matName).ToLowerInvariant();
            // Material Editor 给叠加材质追加 .MECopy1、.MECopy2 等编号。
            int copy = n.LastIndexOf(".mecopy", StringComparison.Ordinal);
            if (copy > 0 && copy + 7 < n.Length)
            {
                for (int i = copy + 7; i < n.Length; i++)
                    if (n[i] < '0' || n[i] > '9') return null;
                n = n.Substring(0, copy);
            }
            string word = MatKind(n);
            if (word == "body") return "cf_m_body";
            if (word == "face") return "cf_m_face";
            return null;
        }

        /// <summary>取 "cf_m_" 之后连续的一串英文字母，且后面只能是数字 / 下划线（或直接结尾）。</summary>
        private static string MatKind(string n)
        {
            const string prefix = "cf_m_";
            if (!n.StartsWith(prefix)) return null;

            int i = prefix.Length, start = i;
            while (i < n.Length && n[i] >= 'a' && n[i] <= 'z') i++;
            if (i == start) return null;

            // 字母段之后只允许 cf_m_body_00 / cf_m_body00 这种，跟了别的字母（bodyteights、teights）就不算皮肤
            for (int k = i; k < n.Length; k++)
            {
                char c = n[k];
                if (c != '_' && (c < '0' || c > '9')) return null;
            }
            return n.Substring(start, i - start);
        }

        private static string CleanName(string s)
        {
            return string.IsNullOrEmpty(s)
                ? ""
                : s.Replace("(Instance)", "").Replace(" Instance", "").Trim();
        }
    }
}
