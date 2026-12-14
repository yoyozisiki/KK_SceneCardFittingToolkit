using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KKPEHeightLock
{
    static class AutoExport { internal static void Log(string message) => Console.WriteLine(message); }
    static class Cfg { internal static readonly System.Lazy<bool> ExportResume = new Lazy<bool>(() => true); }

    static class Program
    {
        static void Check(bool valid, string message)
        {
            if (!valid) throw new Exception(message);
        }

        static void Main(string[] args)
        {
            var cards = Enumerable.Range(1, 20).Select(i => i.ToString()).ToList();
            foreach (int count in new[] { 1, 19, 20, 77, 100, 501 })
            {
                var usage = cards.ToDictionary(x => x, x => 0);
                var picker = new CardDistribution();
                for (int i = 0; i < count; i++)
                {
                    picker.NextScene();
                    string first = picker.Pick(cards, 0, true);
                    for (int j = 1; j <= 5; j++) picker.Pick(cards, j, true);
                    Check(picker.Pick(cards, 0, true) == first, "retry changed lead");
                    usage[first]++;
                    picker.Count(first);
                }
                Check(usage.Values.Max() - usage.Values.Min() <= 1, "unbalanced");
                Check(usage.Values.Count(x => x > count / 20) == count % 20, "remainder");
                Console.WriteLine($"{count} scenes: {usage.Values.Min()}..{usage.Values.Max()}");
            }
            var roles = new CardDistribution();
            foreach (string main in new[] { null, "main" })
            {
                roles.NextScene();
                string hidden = roles.PickRole(cards, main, 0, false, true, out _);
                string lead = roles.PickRole(cards, main, 0, true, true, out _);
                roles.PickRole(cards, main, 1, true, true, out _);
                Check(lead == hidden && lead == roles.PickRole(cards, main, 2, false, true, out _), "hidden role");
                Check(main == null || main == lead, "explicit lead");
            }
            var slowed = new RecordingTiming(10, .8f, 60, 5, 0);
            Check(slowed.Frames == 750 && Math.Abs(slowed.Step * 750 - 10) < .001f, "speed");
            Check(new RecordingTiming(10, .8f, 60, 5, 2).Frames == 870, "padding");
            Check(new RecordingTiming(3, .8f, 60, 5, 0).Loop, "short timeline");
            var still = new RecordingTiming(0, .8f, 60, 5, 0);
            Check(still.Frames == 300 && !still.Loop, "static scene");
            Console.WriteLine("Role and timing checks passed");
            if (args.Length == 0) return;
            string root = args[0];
            string avc = Path.Combine(root, "avc.mp4"), hevc = Path.Combine(root, "hevc.mp4");
            Check(Files.IsMp4Finalized(avc, false) && !Files.IsMp4Finalized(avc, true), "AVC");
            Check(Files.IsMp4Finalized(hevc, true) && !Files.IsMp4Finalized(hevc, false), "HEVC");
            Check(Files.IsMp4Finalized(Path.Combine(root, "merged.mp4"), true), "merged");
            string run = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "export-test-" + Guid.NewGuid())).FullName;
            try
            {
                string a = Directory.CreateDirectory(Path.Combine(run, "segments_1")).FullName;
                string b = Directory.CreateDirectory(Path.Combine(run, "segments_2")).FullName;
                var manifest = new ResumeManifest(run, a, new CardDistribution(), true);
                string segment = Path.Combine(a, "s001_first.mp4");
                File.Copy(hevc, segment);
                manifest.Append("first.png", segment, "1");
                manifest.Append("other.png", avc, "2");
                var distribution = new CardDistribution();
                var resume = new ResumeManifest(run, b, distribution, true);
                Check(resume.Take("first.png", 1) == segment && resume.Take("other.png", 2) == null, "resume");
                for (int i = 0; i < 19; i++)
                {
                    distribution.NextScene();
                    string card = distribution.Pick(cards, 0, true);
                    Check(card != "1", "resume count");
                    distribution.Count(card);
                }
                Console.WriteLine("Codec and resume checks passed");
            }
            finally { Directory.Delete(run, true); }
        }
    }
}
