using System;
using System.IO;
using BepInEx;
using UnityEngine;

namespace ZzMemFill
{
    /// <summary>
    /// 测试专用：读 BepInEx/config/zz_memfill.txt。
    ///   纯数字  = 重新申请这么多 MB；
    ///   +数字   = 在已申请的基础上再追加这么多 MB；
    ///   release = 全部放掉。
    /// 只在测试低内存触发时临时装，测完删 dll。
    /// </summary>
    [BepInPlugin("zz.extwatch.memfill", "ExtWatch MemFill (test)", "0.1")]
    public class MemFillPlugin : BaseUnityPlugin
    {
        private static readonly System.Collections.Generic.List<byte[]> _chunks =
            new System.Collections.Generic.List<byte[]>();
        private string _flag;
        private string _last = "";
        private int _touch;

        private void Awake()
        {
            _flag = Path.Combine(Paths.ConfigPath, "zz_memfill.txt");
            Logger.LogWarning("[MemFill] ready: " + _flag);
        }

        private void Update()
        {
            // 持续触碰，别让 Windows 把这些页收进 standby（否则“可用内存”不降）
            if (_chunks.Count > 0)
            {
                var b = _chunks[_touch % _chunks.Count];
                for (int i = 0; i < b.Length; i += 4096) b[i] = (byte)(_touch + i);
                _touch++;
            }
            try
            {
                if (!File.Exists(_flag)) return;
                string txt = File.ReadAllText(_flag).Trim();
                if (txt == _last) return;
                _last = txt;
                // 一次性：读完就删，游戏重启时不会又按旧值吃一遍内存
                try { File.Delete(_flag); } catch (Exception) { }

                if (txt == "release")
                {
                    _chunks.Clear();
                    GC.Collect();
                    Logger.LogWarning("[MemFill] released");
                    return;
                }

                bool append = txt.StartsWith("+");
                string num = append ? txt.Substring(1) : txt;
                int mb;
                if (!int.TryParse(num, out mb) || mb <= 0) return;
                if (!append) { _chunks.Clear(); GC.Collect(); }
                Logger.LogWarning("[MemFill] allocating " + mb + " MB" + (append ? " (append)" : ""));
                const int chunkMb = 256;
                int left = mb;
                while (left > 0)
                {
                    int n = left < chunkMb ? left : chunkMb;
                    var b = new byte[n * 1024 * 1024];
                    for (int i = 0; i < b.Length; i += 4096) b[i] = 1;
                    _chunks.Add(b);
                    left -= n;
                }
                Logger.LogWarning("[MemFill] total " + _chunks.Count * chunkMb + " MB in " + _chunks.Count + " chunks");
            }
            catch (Exception e)
            {
                Logger.LogError("[MemFill] " + e.Message);
            }
        }
    }
}
