using System;
using System.IO;
using System.Text;

namespace KKPEHeightLock
{
    /// <summary>
    /// 文件层小工具：真实大小、mp4 是否写完、安全文件名、改名。
    /// 全部不抛异常（导出流水里任何一次 IO 抖动都不能中断整批）。
    /// </summary>
    internal static class Files
    {
        /// <summary>把字节数格式化成人看的大小。小于 1 MB 用 KB —— 画面几乎静止的短卡
        /// 原始片段只有几十 KB，用 "0.0 MB" 显示会让人以为文件是空的。</summary>
        internal static string Human(long bytes)
        {
            if (bytes >= 1048576L) return (bytes / 1048576.0).ToString("0.0") + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0") + " KB";
            return bytes + " B";
        }

        /// <summary>
        /// 取文件真实大小。不能用 FileInfo.Length —— 那读的是目录项缓存，
        /// 对正在写入的文件会滞后；FileStream.Length 拿到的才是真 EOF。
        /// </summary>
        internal static long Size(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete))
                    return fs.Length;
            }
            catch (Exception) { return 0; }
        }

        /// <summary>
        /// mp4 是否已经完整写完。判据三条，缺一不可：
        ///   ① 顶层 box 里出现过 moov（索引写完）；
        ///   ② 出现过 mdat（画面数据）—— faststart 是「先 moov 再追加 mdat」，
        ///      只判 moov 会把还没写数据文件的判成完成；
        ///   ③ 顺着 box 链刚好走到文件末尾。
        /// 进程名轮询、大小不变、独占打开都不可靠，所以不用。
        /// </summary>
        internal static bool IsMp4Finalized(string path, bool? hevc = null)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = fs.Length;
                    if (len < 16) return false;
                    long pos = 0;
                    bool sawMoov = false, sawMdat = false;
                    var head = new byte[16];
                    int guard = 0;
                    while (pos + 8 <= len && guard++ < 64)
                    {
                        fs.Position = pos;
                        if (fs.Read(head, 0, 8) < 8) return false;

                        long size = ((long)head[0] << 24) | ((long)head[1] << 16)
                                  | ((long)head[2] << 8) | head[3];
                        string type = "" + (char)head[4] + (char)head[5] + (char)head[6] + (char)head[7];

                        if (size == 1)
                        {
                            // 64 位长度：紧跟 8 字节
                            fs.Position = pos + 8;
                            if (fs.Read(head, 0, 8) < 8) return false;
                            size = 0;
                            for (int i = 0; i < 8; i++) size = (size << 8) | head[i];
                        }
                        else if (size == 0)
                        {
                            size = len - pos;      // 延伸到文件末尾
                        }

                        if (type == "moov")
                        {
                            sawMoov = true;
                            if (hevc.HasValue && !MatchesCodec(fs, pos + size, hevc.Value)) return false;
                        }
                        if (type == "mdat") sawMdat = true;
                        if (size < 8) return false;
                        if (pos + size > len) return false;   // 这个 box 还没写完
                        pos += size;
                    }
                    return sawMoov && sawMdat && pos == len;
                }
            }
            catch (Exception) { }
            return false;
        }
        // 只遍历 moov 的轨道和样本描述，不读取 mdat 视频数据。
        private static bool MatchesCodec(Stream stream, long end, bool hevc, int depth = 0)
        {
            if (depth > 5 || end > stream.Length) return false;
            var header = new byte[8];
            while (stream.Position + 8 <= end)
            {
                long start = stream.Position;
                if (stream.Read(header, 0, 8) != 8) return false;
                long size = ((long)header[0] << 24) | ((long)header[1] << 16) | ((long)header[2] << 8) | header[3];
                if (size < 8 || size > end - start) return false;
                string type = Encoding.ASCII.GetString(header, 4, 4);
                switch (type)
                {
                    case "trak": case "mdia": case "minf": case "stbl": case "stsd":
                        if (size <= 8) return false;
                        if (type == "stsd") stream.Position += 8;
                        if (MatchesCodec(stream, start + size, hevc, depth + 1)) return true;
                        break;
                    case "hvc1": case "hev1": return hevc;
                    case "avc1": case "avc3": return !hevc;
                }
                stream.Position = start + size;
            }
            return false;
        }

        internal static void TryMove(string src, string dst)
        {
            try
            {
                if (File.Exists(dst)) File.Delete(dst);
                File.Move(src, dst);
            }
            catch (Exception e)
            {
                AutoExport.Log("改名失败：" + e.Message + "，直接复制");
                try { File.Copy(src, dst, true); } catch (Exception e2) { AutoExport.Log("复制也失败：" + e2.Message); }
            }
        }

        internal static string Safe(string name)
        {
            if (string.IsNullOrEmpty(name)) return "scene";
            var bad = "<>:\"/\\|?*";
            var sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
                sb.Append(bad.IndexOf(name[i]) >= 0 ? '_' : name[i]);
            string s = sb.ToString().Trim().Trim('.');
            return s.Length == 0 ? "scene" : s;
        }
    }
}
