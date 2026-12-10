using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>
    /// 全屏黑场（实时淡入淡出）。录制时靠它压头尾，暂停/结束时必须归零，
    /// 否则黑场会留在画面上。绘制要在插件界面隐藏判断**之前**调用 ——
    /// 界面要藏，这层黑场恰恰要留在画面里。
    /// </summary>
    internal static class FadeOverlay
    {
        /// <summary>0 = 不遮，1 = 全黑。</summary>
        public static float Alpha { get; private set; }

        public static void Set(float a)
        {
            Alpha = Mathf.Clamp01(a);
        }

        /// <summary>压到 GUI.depth -1000，保证盖在其他插件的日志覆盖层之上。</summary>
        public static void Draw()
        {
            if (Alpha <= 0.001f) return;
            int oldDepth = GUI.depth;
            GUI.depth = -1000;
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, Alpha);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;
            GUI.depth = oldDepth;
        }
    }
}
