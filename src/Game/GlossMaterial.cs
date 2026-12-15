using UnityEngine;
using UnityEngine.Rendering;

namespace KKPEHeightLock
{
    internal static class GlossMaterial
    {
        private static Texture2D _cloth, _hair;

        // 在视空间生成宽反射和窄高光，头发沿水平方向拉长。
        private static Texture2D Reflection(bool hair)
        {
            var cached = hair ? _hair : _cloth;
            if (cached != null) return cached;
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                float x = (i % size + .5f) / 64f - 1f, y = (i / size + .5f) / 64f - 1f;
                float d = y - .34f + x * x * .25f;
                float broad = Mathf.Exp(-4f * (x*x + d*d));
                float shine = Mathf.Exp(-(hair ? 2f : 21f) * (x+.2f)*(x+.2f) - (hair ? 180f : 36f)*d*d);
                float edge = Mathf.SmoothStep(0, 1, (x*x+y*y-.62f)*3f);
                pixels[i] = new Color(1,.86f,.78f)*(.28f*broad+.72f*shine) + new Color(.48f,.68f,1)*(.35f*edge);
                pixels[i].a = 1;
            }
            tex.SetPixels(pixels);
            tex.Apply(true, true);
            if (hair) _hair = tex; else _cloth = tex;
            return tex;
        }

        private static bool Toon(Material m, Texture tex, Color tint, bool hair, int queue, bool face)
        {
            if (queue > 2500 || tex == null) return false;
            // KKUTShair 按原生头发通道重新染色，会把普通 RGB 发片染绿。
            const string name = "KKUTSclothes";
            var shader = MaterialEditorBridge.FindShader(name);
            if (shader == null || shader.name != name || !shader.isSupported) return false;
            var scale = m.GetTextureScale("_MainTex");
            var offset = m.GetTextureOffset("_MainTex");
            m.shader = shader;
            m.shaderKeywords = new string[0];
            m.SetTexture("_MainTex", tex);
            m.SetTextureScale("_MainTex", scale);
            m.SetTextureOffset("_MainTex", offset);
            System.Action<string, float> f = (k,v) => { if (m.HasProperty(k)) m.SetFloat(k,v); };
            System.Action<string, Color> c = (k,v) => { if (m.HasProperty(k)) m.SetColor(k,v); };
            float fill = Cfg.GlossFill.Value;
            c("_BaseColor", tint * new Color(1.08f,1.03f,1.04f));
            c("_Addcolor", Color.white);
            f("_GI_Intensity", .15f);
            f("_Is_LightColor_1st_Shade", 0);
            f("_Is_LightColor_2nd_Shade", 0);
            f("_BaseColor_Step", .46f);
            f("_BaseShade_Feather", .18f);
            f("_ShadeColor_Step", .27f);
            f("_1st2nd_Shades_Feather", .18f);
            f("_ColorMaskUse", 0);
            f("_Outline_Width", 0);
            f("_OutlineAdjust", 0);
            f("_Is_NormalMapToBase", 0);
            f("_Is_NormalMapToHighColor", 0);
            f("_Is_NormalMapToRimLight", 0);
            m.EnableKeyword("_MATCAP");
            f("_Is_LightColor_HighColor", 0);
            f("_Is_UseTweakMatCapOnShadow", 0);
            f("_Is_UseTweakHighColorOnShadow", 0);
            f("_Is_BlendAddToHiColor", 1);
            f("_Tweak_MatcapMaskLevel", 1);
            f("_Tweak_HighColorMaskLevel", 1);
            c("_Color", Color.white);
            c("_Color2", Color.white);
            c("_Color3", Color.white);
            c("_1st_ShadeColor", tint * new Color(.94f,.84f,.92f));
            c("_2nd_ShadeColor", tint * new Color(.75f,.65f,.84f));
            f("_Use_BaseAs1st", 1); f("_Use_1stAs2nd", 1);
            f("_Is_LightColor_Base", 0); f("_Unlit_Intensity", 1);
            f("_1st_ShadeColor_Step", .48f - fill * .17f);
            f("_2nd_ShadeColor_Step", .27f);
            f("_1st_ShadeColor_Feather", .19f); f("_2nd_ShadeColor_Feather", .17f);
            f("_Tweak_SystemShadowsLevel", fill);
            f("_RimLight", 1); f("_RimLight_Power", .32f);
            f("_Is_LightColor_RimLight", 0);
            c("_RimLightColor", new Color(.14f,.18f,.24f));
            f("_MatCap", 1); f("_Is_BlendAddToMatCap", 1); f("_Is_LightColor_MatCap", 0);
            if (m.HasProperty("_MatCap_Sampler")) m.SetTexture("_MatCap_Sampler", Reflection(hair));
            c("_MatCapColor", Color.white * (face ? .03f : Cfg.GlossStrength.Value));
            f("_AngelRing", 0); f("_Is_SpecularToHighColor", 1);
            f("_HighColor_Power", hair ? .65f : .45f);
            c("_HighColor", Color.white * (face ? .01f : Cfg.GlossStrength.Value * .7f));
            f("_Tweak_transparency", 0);
            if (m.HasProperty("_Emissive_Tex"))
            {
                m.SetTexture("_Emissive_Tex", tex);
                c("_Emissive_Color", tint * fill * .78f);
                m.EnableKeyword("_EMISSIVE_SIMPLE");
            }
            m.renderQueue = queue;
            return true;
        }

        internal static bool Apply(Material m, Texture tex, Color tint, bool hair, int queue, bool cutout, bool face = false)
        {
            if (Toon(m, tex, tint, hair, queue, face)) return true;
            var shader = Shader.Find("Standard");
            if (shader == null || !shader.isSupported) return false;
            var scale = m.GetTextureScale("_MainTex");
            var offset = m.GetTextureOffset("_MainTex");
            m.shader = shader;
            m.shaderKeywords = new string[0];
            m.mainTexture = tex;
            m.mainTextureScale = scale;
            m.mainTextureOffset = offset;
            m.color = tint;
            m.SetFloat("_Metallic", hair ? 0.12f : 0.05f);
            m.SetFloat("_Glossiness", face ? .23f : Mathf.Clamp01(Cfg.GlossStrength.Value + (hair ? .22f : .08f)));
            m.SetFloat("_SpecularHighlights", 1f);
            m.SetFloat("_GlossyReflections", 1f);
            // 用同一张底色纹理补暗部，保留花纹，避免统一抬高黑位。
            m.SetTexture("_EmissionMap", tex);
            m.SetColor("_EmissionColor", tint * Cfg.GlossFill.Value);
            m.EnableKeyword("_EMISSION");
            bool alpha = queue > 2500;
            m.SetFloat("_Mode", alpha ? 2 : cutout ? 1 : 0);
            m.SetOverrideTag("RenderType", alpha ? "Transparent" : cutout ? "TransparentCutout" : "Opaque");
            m.SetInt("_SrcBlend", (int)(alpha ? BlendMode.SrcAlpha : BlendMode.One));
            m.SetInt("_DstBlend", (int)(alpha ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            m.SetInt("_ZWrite", alpha ? 0 : 1);
            if (alpha) m.EnableKeyword("_ALPHABLEND_ON");
            else if (cutout) { m.SetFloat("_Cutoff", .4f); m.EnableKeyword("_ALPHATEST_ON"); }
            m.renderQueue = queue;
            return true;
        }
    }
}
