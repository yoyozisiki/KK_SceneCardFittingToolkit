using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace KKPEHeightLock
{
    // Read the image only on an explicit paste. Do not replace the user's clipboard.
    internal static class ClipboardPreview
    {
        [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string format);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr handle);

        internal static Texture2D Paste()
        {
            if (!OpenClipboard(IntPtr.Zero)) throw new InvalidOperationException("剪贴板忙，请重试");
            byte[] bytes;
            bool png;
            try
            {
                IntPtr handle = GetClipboardData(RegisterClipboardFormat("PNG"));
                png = handle != IntPtr.Zero;
                if (!png) handle = GetClipboardData(8); // CF_DIB
                if (handle == IntPtr.Zero) throw new InvalidOperationException("剪贴板中没有图片");
                ulong size = GlobalSize(handle).ToUInt64();
                if (size < 24 || size > 134217728) throw new InvalidOperationException("请复制较小的截图");
                bytes = new byte[(int)size];
                var ptr = GlobalLock(handle);
                if (ptr == IntPtr.Zero) throw new InvalidOperationException("无法读取剪贴板图片");
                try { Marshal.Copy(ptr, bytes, 0, bytes.Length); }
                finally { GlobalUnlock(handle); }
            }
            finally { CloseClipboard(); }
            if (!png) return DecodeDib(bytes);
            long width = System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(bytes, 16));
            long height = System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(bytes, 20));
            if (width <= 0 || height <= 0 || width > 8192 || height > 8192 || width * height > 24000000)
                throw new InvalidOperationException("请粘贴较小的 PNG 图片");
            var image = new Texture2D(2, 2);
            if (image.LoadImage(bytes))
            {
                if (Math.Max(width, height) <= 512) return image;
                int w = Math.Max(1, (int)(width * 512 / Math.Max(width, height)));
                int h = Math.Max(1, (int)(height * 512 / Math.Max(width, height)));
                var old = RenderTexture.active;
                var rt = RenderTexture.GetTemporary(w, h);
                try
                {
                    Graphics.Blit(image, rt);
                    RenderTexture.active = rt;
                    var small = new Texture2D(w, h, TextureFormat.RGBA32, false);
                    small.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    small.Apply();
                    return small;
                }
                finally
                {
                    RenderTexture.active = old;
                    RenderTexture.ReleaseTemporary(rt);
                    UnityEngine.Object.Destroy(image);
                }
            }
            UnityEngine.Object.Destroy(image);
            throw new InvalidOperationException("无法解码 PNG");
        }

        private static Texture2D DecodeDib(byte[] b)
        {
            int start = BitConverter.ToInt32(b, 0);
            int w = BitConverter.ToInt32(b, 4), signed = BitConverter.ToInt32(b, 8);
            int h = Math.Abs(signed), bits = BitConverter.ToUInt16(b, 14);
            int compression = BitConverter.ToInt32(b, 16);
            if (start < 40 || w <= 0 || h <= 0 || w > 8192 || h > 8192 || w*h > 24000000 ||
                (bits != 24 && bits != 32) || (compression != 0 && compression != 3))
                throw new InvalidOperationException("不支持该图片格式，请用系统截图后粘贴");
            if (start == 40 && compression == 3) start += 12;
            int stride = ((w * bits + 31) / 32) * 4;
            if (start > b.Length - stride*h) throw new InvalidOperationException("截图数据不完整");
            int tw = Math.Min(w, Math.Max(1, 512*w/Math.Max(w,h)));
            int th = Math.Min(h, Math.Max(1, 512*h/Math.Max(w,h)));
            var pixels = new Color32[tw*th];
            for (int y = 0; y < th; y++)
            {
                int row = y*h/th;
                int pos = start + (signed > 0 ? row : h-1-row)*stride;
                for (int x = 0; x < tw; x++)
                {
                    int i = pos + (x*w/tw)*(bits/8);
                    pixels[y*tw+x] = new Color32(b[i+2], b[i+1], b[i], 255);
                }
            }
            var tex = new Texture2D(tw, th, TextureFormat.RGB24, false);
            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }
    }
}
