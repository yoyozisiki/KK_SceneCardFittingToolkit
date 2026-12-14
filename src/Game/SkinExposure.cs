using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace KKPEHeightLock
{
    internal static class SkinExposure
    {
        // 在独立深度缓冲中用角色编号标记皮肤，其他不透明网格只负责遮挡。
        internal static void Check(string scene)
        {
            var cam = Camera.main;
            var shader = Shader.Find("Unlit/Color");
            if (cam == null || shader == null) { AutoExport.Log("[肤色] 缺少主相机或 Unlit/Color"); return; }
            var ids = new Dictionary<Renderer, int>();
            var keys = new List<int> { -1 };
            foreach (var kv in Singleton<Studio.Studio>.Instance.dicObjectCtrl)
            {
                var oc = kv.Value as Studio.OCIChar;
                if (oc == null || oc.sex != 1 || oc.charInfo == null || !oc.charInfo.visibleAll || keys.Count >= 255) continue;
                foreach (var r in oc.charInfo.GetComponentsInChildren<Renderer>())
                    ids[r] = keys.Count;
                keys.Add(kv.Key);
            }
            if (keys.Count == 1) { AutoExport.Log("[肤色] 无可见角色"); return; }
            const int w = 320;
            int h = Mathf.Max(1, Mathf.RoundToInt(w / cam.aspect));
            var old = RenderTexture.active;
            var mask = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var cmd = new CommandBuffer();
            var materials = new List<Material>();
            Texture2D screen = null, labels = null;
            try
            {
                for (int k = 0; k < keys.Count; k++)
                {
                    var material = new Material(shader);
                    material.SetVector("_Color", new Vector4(k / 255f, 0, 0, 1));
                    materials.Add(material);
                }
                cmd.SetRenderTarget(mask);
                cmd.ClearRenderTarget(true, true, Color.black);
                cmd.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
                var planes = GeometryUtility.CalculateFrustumPlanes(cam);
                foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (!r.enabled || !(r is MeshRenderer || r is SkinnedMeshRenderer)
                        || (cam.cullingMask & (1 << r.gameObject.layer)) == 0
                        || !GeometryUtility.TestPlanesAABB(planes, r.bounds)) continue;
                    ids.TryGetValue(r, out int id);
                    var mats = r.sharedMaterials;
                    for (int j = 0; j < mats.Length; j++)
                    {
                        var m = mats[j];
                        if (m == null) continue;
                        bool skin = id > 0 && SkinMaterialCache.SkinBase(m.name) != null;
                        if (skin || m.renderQueue <= 2500) cmd.DrawRenderer(r, materials[skin ? id : 0], j, 0);
                    }
                }
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = mask;
                labels = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
                labels.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                RenderTexture.active = null;
                Rect rect = cam.pixelRect;
                int sw = (int)rect.width, sh = (int)rect.height;
                screen = new Texture2D(sw, sh, TextureFormat.RGB24, false);
                screen.ReadPixels(rect, 0, 0, false);
                var map = labels.GetPixels32();
                var samples = new List<float>[keys.Count];
                for (int i = 1; i < keys.Count; i++) samples[i] = new List<float>();
                for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int p = y * w + x, id = map[p].r;
                    if (id == 0 || id >= keys.Count || map[p-1].r != id || map[p+1].r != id
                        || map[p-w].r != id || map[p+w].r != id) continue;
                    Color c = screen.GetPixel((int)((x + .5f) * sw / w), (int)((y + .5f) * sh / h));
                    samples[id].Add(.2126f * c.r + .7152f * c.g + .0722f * c.b);
                }
                for (int i = 1; i < keys.Count; i++)
                {
                    var a = samples[i];
                    a.Sort();
                    string result = "可见皮肤采样不足";
                    if (a.Count >= 32)
                    {
                        float median = a[a.Count / 2];
                        string flag = median < .18f ? "偏暗" : median > .90f ? "偏亮" : "正常";
                        result = $"{flag} 中位亮度={median:0.000}";
                    }
                    AutoExport.Log($"[肤色] {Path.GetFileName(scene)} key={keys[i]} {result} n={a.Count}");
                }
            }
            finally
            {
                RenderTexture.active = old;
                cmd.Release();
                RenderTexture.ReleaseTemporary(mask);
                foreach (var m in materials) UnityEngine.Object.Destroy(m);
                if (screen != null) UnityEngine.Object.Destroy(screen);
                if (labels != null) UnityEngine.Object.Destroy(labels);
            }
        }
    }
}
