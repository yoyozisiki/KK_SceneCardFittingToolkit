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

        static void CheckUncensorGuid()
        {
            var ids = new Dictionary<string, int> { { "BP.profundis", 1 }, { "BP_SoS", 2 } };
            Check(UncensorGuid.BodyForTarget(ids, "bp.sac_innie") == null, "missing substitute");
            ids.Add("BP.innie", 3);
            foreach (string id in new[] { "bp.sac_innie", "bp.sac_innie_nt", "BP.SAC_CLIT2" })
                Check(UncensorGuid.BodyForTarget(ids, id) == "BP.innie", "legacy body " + id);
            Check(UncensorGuid.BodyForTarget(ids, "bp.profundis_nt") == "BP.profundis", "legacy profundis");
            Check(UncensorGuid.BodyForTarget(ids, null, "BP.profundis") == "BP.profundis", "inherit scene body");
            Check(UncensorGuid.BodyForTarget(ids, "Other", "BP.profundis") == null, "keep unrelated body");
            ids.Add("bp.sac_innie", 4);
            Check(UncensorGuid.BodyForTarget(ids, "bp.sac_innie") == null, "keep installed body");
            Check(UncensorGuid.Correction(ids, "BodyGUID", "bp.profundis", false) == "BP.profundis", "body case");
            ids.Add("BP.SAC_Dong", 5);
            Check(UncensorGuid.Correction(ids, "PenisGUID", "BP.SAC.Dong", true) == "BP.SAC_Dong", "BP SAC target");
            Check(UncensorGuid.Correction(ids, "PenisGUID", "BP.SAC.Dong", false) == null, "no SAC target");
            Check(UncensorGuid.Correction(ids, "PenisGUID", "bp_sos", false) == "BP_SoS", "male case");
            Check(UncensorGuid.Correction(ids, "PenisGUID", null, true) == "BP_SoS", "BP default");
            Check(UncensorGuid.Correction(ids, "PenisGUID", null, false) == null, "no BP target");
            Check(UncensorGuid.Correction(ids, "BallsGUID", null, true) == null, "no balls default");
            Check(UncensorGuid.Correction(ids, "PenisGUID", "Other", true) == null, "explicit missing model");
            ids.Add("BP.PROFUNDIS", 3);
            Check(UncensorGuid.Correction(ids, "BodyGUID", "bp.profundis", false) == null, "ambiguous case");
            ids.Clear();
            Check(UncensorGuid.Correction(ids, "PenisGUID", "", true) == null, "BP SoS unavailable");
        }

        static void CheckSceneNavigation()
        {
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "scene-test-" + Guid.NewGuid())).FullName;
            try
            {
                string a = Directory.CreateDirectory(Path.Combine(root, "A")).FullName;
                string b = Directory.CreateDirectory(Path.Combine(root, "B")).FullName;
                string sub = Directory.CreateDirectory(Path.Combine(a, "sub")).FullName;
                string first = Path.Combine(a, "1.png"), second = Path.Combine(a, "2.PNG"), last = Path.Combine(a, "10.png");
                string only = Path.Combine(b, "2.png");
                foreach (string path in new[] { first, second, last, only, Path.Combine(sub, "3.png"), second + ".bak" })
                    File.WriteAllText(path, "test");

                Check(SceneNavigation.Adjacent(null, root, true) == null, "empty root must not recurse");
                Check(SceneNavigation.Adjacent(null, a, true) == first, "first P");
                Check(SceneNavigation.Adjacent(null, a, false) == last, "first O");
                Check(SceneNavigation.Adjacent(first, b, false) == last, "O wrap in A");
                Check(SceneNavigation.Adjacent(last, b, true) == first, "P wrap in A");
                Check(SceneNavigation.Adjacent(Path.Combine(sub, "..", "2.png"), b, true) == last, "natural order in A");
                Check(SceneNavigation.Adjacent(last, b, false) == second, "ignore nested scene and backup");
                Check(SceneNavigation.Adjacent(only, a, true) == null, "single card in B");
                Check(SceneNavigation.Adjacent(Path.Combine(root, "missing", "2.png"), a, false) == null, "missing folder");
                File.Delete(second);
                Check(SceneNavigation.Adjacent(second, b, true) == last, "P after external deletion");
                Check(SceneNavigation.Adjacent(second, b, false) == first, "O after external deletion");
                Check(!File.Exists(second), "deleted card recreated");
                Check(SceneNavigation.Adjacent(Path.Combine(a, "0.png"), b, false) == last, "O after deleting first");
                Check(SceneNavigation.Adjacent(Path.Combine(a, "11.png"), b, true) == first, "P after deleting last");
                File.Delete(last);
                Check(SceneNavigation.Adjacent(second, b, true) == first, "one remaining card");
                File.Delete(first);
                Check(SceneNavigation.Adjacent(second, b, true) == null, "only subfolder and backup remain");
                Console.WriteLine("Scene navigation checks passed");
            }
            finally { Directory.Delete(root, true); }
        }

        static void Main(string[] args)
        {
            Check(ArmFlip.Female(1, 1) && !ArmFlip.Female(0, 0) && !ArmFlip.Female(0, 1)
                && !ArmFlip.Female(1, 0) && !ArmFlip.Female(1, -1), "female only, reject mismatch");
            Check(ArmFlip.Mismatch(113.8f, 1.4f, 14.9f, 8.3f), "109 female 148 left wrist");
            Check(ArmFlip.Mismatch(91.5f, 4.2f, 23.0f, 0f), "109 female 1 right wrist without shape sliders");
            Check(ArmFlip.Mismatch(97, 10, 18, 3), "isolated forearm deviation");
            Check(!ArmFlip.Mismatch(4, 4, 2, 0) && !ArmFlip.Mismatch(95, 90, 20, 1)
                && !ArmFlip.Mismatch(90, 8, 83, 4) && !ArmFlip.Mismatch(90, 5, 10, 45),
                "skip stable, coordinated or changed poses");
            CheckUncensorGuid();
            CheckSceneNavigation();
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
