using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Zombera.HandPoseTests
{
    public sealed class HandPoseAssetTests
    {
        private static readonly string SrcRoot = FindProjectRoot();
        private static readonly string HandsDir =
            Path.Combine(SrcRoot, @"Assets\02_Shared\Animations\Poses\Hands");
        private const string LiveRoot = @"A:\Zombera";
        private const string ReferenceClip =
            LiveRoot + @"\Assets\02_Shared\Animations\Animation Packs\ExtractedClips\Combat\Animation_Combat_Stance.anim";
        private const string FistClip =
            LiveRoot + @"\Assets\02_Shared\Animations\Players\Combat\Armature_Punch_Cross.anim";
        private const string GripClip =
            LiveRoot + @"\Assets\02_Shared\Animations\UAL_Converted\Sword_Light_A.anim";
        private const string KevinPackRoot = LiveRoot + @"\Assets\Kevin Iglesias";

        private static readonly string[] Poses =
        {
            "Relaxed", "Fist", "Grip", "TriggerGrip", "SupportGrip", "Reins", "Open", "Point"
        };

        private static readonly Dictionary<string, Dictionary<string, Tuple<double, double, double, double>>>
            Authored = new()
            {
                ["Relaxed"] = new Dictionary<string, Tuple<double, double, double, double>>
                {
                    ["Thumb"] = Tuple.Create(-1.2, -0.3, -0.3, 0.0),
                    ["Index"] = Tuple.Create(-0.15, -0.25, -0.2, 0.0),
                    ["Middle"] = Tuple.Create(-0.25, -0.3, -0.25, 0.0),
                    ["Ring"] = Tuple.Create(-0.35, -0.35, -0.3, 0.0),
                    ["Little"] = Tuple.Create(-0.45, -0.4, -0.35, 0.0)
                },
                ["SupportGrip"] = new Dictionary<string, Tuple<double, double, double, double>>
                {
                    ["Thumb"] = Tuple.Create(-1.4, -0.4, -0.3, 0.0),
                    ["Index"] = Tuple.Create(-0.55, -0.6, -0.5, 0.0),
                    ["Middle"] = Tuple.Create(-0.55, -0.6, -0.5, 0.0),
                    ["Ring"] = Tuple.Create(-0.55, -0.6, -0.5, 0.0),
                    ["Little"] = Tuple.Create(-0.55, -0.6, -0.5, 0.0)
                },
                ["Reins"] = new Dictionary<string, Tuple<double, double, double, double>>
                {
                    ["Thumb"] = Tuple.Create(-1.6, -0.8, -0.6, 0.0),
                    ["Index"] = Tuple.Create(-0.7, -0.8, -0.7, 0.0),
                    ["Middle"] = Tuple.Create(-0.7, -0.8, -0.7, 0.0),
                    ["Ring"] = Tuple.Create(-0.7, -0.8, -0.7, 0.0),
                    ["Little"] = Tuple.Create(-0.8, -0.8, -0.7, 0.0)
                },
                ["Open"] = new Dictionary<string, Tuple<double, double, double, double>>
                {
                    ["Thumb"] = Tuple.Create(-0.9, 0.0, 0.0, 0.0),
                    ["Index"] = Tuple.Create(0.3, 0.2, 0.1, 0.2),
                    ["Middle"] = Tuple.Create(0.3, 0.2, 0.1, 0.2),
                    ["Ring"] = Tuple.Create(0.3, 0.2, 0.1, 0.2),
                    ["Little"] = Tuple.Create(0.3, 0.2, 0.1, 0.2)
                }
            };

        private static readonly string[] FingerOrder = ReadFingerOrder();

        [Test]
        public void ReferenceClip_ExposesExactlyFortyFingerCurves()
        {
            Assert.AreEqual(40, FingerOrder.Length);
            Assert.AreEqual(FingerOrder.Length, FingerOrder.Distinct().Count());
        }

        [TestCaseSource(nameof(Poses))]
        public void Clip_HasExactlyTheReferenceFingerCurvesInOrder(string pose)
        {
            var curves = ParseCurves(ClipPath(pose));
            CollectionAssert.AreEqual(FingerOrder, curves.Select(curve => curve.Attribute).ToArray());
        }

        [TestCaseSource(nameof(Poses))]
        public void Clip_HasTwoIdenticalKeysAtZeroAndPointOne(string pose)
        {
            foreach (var curve in ParseCurves(ClipPath(pose)))
            {
                Assert.AreEqual(2, curve.Keys.Count, curve.Attribute);
                Assert.AreEqual(0d, curve.Keys[0].Time, 1e-9, curve.Attribute);
                Assert.AreEqual(0.1d, curve.Keys[1].Time, 1e-9, curve.Attribute);
                Assert.AreEqual(curve.Keys[0].Value, curve.Keys[1].Value, 1e-5, curve.Attribute);
            }
        }

        [TestCaseSource(nameof(Poses))]
        public void Clip_ValuesMatchSourceOrAuthoredTable(string pose)
        {
            var expected = ExpectedPose(pose);
            var curves = ParseCurves(ClipPath(pose));
            foreach (var curve in curves)
            {
                Assert.IsTrue(expected.ContainsKey(curve.Attribute), curve.Attribute);
                Assert.AreEqual(expected[curve.Attribute], curve.Keys[0].Value, 1e-5, curve.Attribute);
            }
        }

        [TestCaseSource(nameof(Poses))]
        public void Clip_IsALoopingStaticPoseWithNoGenericBindings(string pose)
        {
            var text = File.ReadAllText(ClipPath(pose));
            Assert.AreEqual("1", Scalar(text, "m_LoopTime"), pose);
            Assert.AreEqual("0.1", Scalar(text, "m_StopTime"), pose);
            StringAssert.Contains("genericBindings: []", text, pose);
        }

        [Test]
        public void Masks_EnableOnlyTheExpectedHumanoidFingerPart()
        {
            AssertMask("LeftFingers", 7);
            AssertMask("RightFingers", 8);
        }

        [Test]
        public void EveryFolderAndScriptHasMeta()
        {
            var folders = new[]
            {
                SrcRoot + @"\Assets\02_Shared\Animations\Poses",
                SrcRoot + @"\Assets\02_Shared\Animations\Poses\Hands",
                SrcRoot + @"\Assets\01_Game\03_Characters\Animation\HandPose"
            };
            foreach (var folder in folders)
            {
                Assert.IsTrue(Directory.Exists(folder), folder);
                Assert.IsTrue(File.Exists(folder + ".meta"), folder + ".meta");
            }

            foreach (var script in Directory.GetFiles(folders[2], "*.cs", SearchOption.TopDirectoryOnly))
            {
                Assert.IsTrue(File.Exists(script + ".meta"), script + ".meta");
            }
        }

        [Test]
        public void EveryMetaGuidIsLowercaseUniqueAndAbsentFromHead()
        {
            var metas = Directory.GetFiles(SrcRoot, "*.meta", SearchOption.AllDirectories);
            Assert.GreaterOrEqual(metas.Length, 17);
            var seen = new HashSet<string>();
            foreach (var meta in metas)
            {
                var text = File.ReadAllText(meta);
                var match = Regex.Match(text, @"(?m)^guid: ([0-9a-f]{32})$");
                Assert.IsTrue(match.Success, "bad GUID in " + meta);
                var guid = match.Groups[1].Value;
                Assert.IsTrue(seen.Add(guid), "duplicate GUID " + guid + " in " + meta);
                Assert.IsFalse(GuidExistsAtHead(guid), "GUID already in HEAD: " + guid + " (" + meta + ")");
                AssertMainObjectId(meta, text);
            }
        }

        [Test]
        public void MetaGate_NoProjectGuidAppearsInAnyKevinPackMetaOrAtHead()
        {
            if (!Directory.Exists(KevinPackRoot))
            {
                Assert.Ignore("SKIP META-GATE: Kevin Iglesias pack absent at " + KevinPackRoot +
                              "; cannot filesystem-search the untracked pack. " +
                              "EveryMetaGuidIsLowercaseUniqueAndAbsentFromHead still checks HEAD.");
            }

            var guids = ProjectGuids();
            Assert.Greater(guids.Count, 0, "no project GUIDs found in guids.json or src metas");
            var packMetas = Directory.GetFiles(KevinPackRoot, "*.meta", SearchOption.AllDirectories);
            Assert.Greater(packMetas.Length, 0, "no .meta files under " + KevinPackRoot);
            foreach (var meta in packMetas)
            {
                var text = File.ReadAllText(meta);
                foreach (var guid in guids)
                {
                    Assert.IsFalse(text.Contains(guid, StringComparison.Ordinal),
                        "META-GATE: project GUID " + guid + " appears in " + meta);
                }
            }

            foreach (var guid in guids)
            {
                Assert.IsFalse(GuidExistsAtHead(guid), "META-GATE: project GUID " + guid + " exists at HEAD");
            }
        }

        private static HashSet<string> ProjectGuids()
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            var manifest = Path.Combine(SrcRoot, @"tools\handpose\guids.json");
            Assert.IsTrue(File.Exists(manifest), manifest);
            foreach (Match match in Regex.Matches(File.ReadAllText(manifest), @"[0-9a-f]{32}"))
            {
                result.Add(match.Value);
            }

            foreach (var meta in Directory.GetFiles(SrcRoot, "*.meta", SearchOption.AllDirectories))
            {
                var match = Regex.Match(File.ReadAllText(meta), @"(?m)^guid: ([0-9a-f]{32})$");
                if (match.Success)
                {
                    result.Add(match.Groups[1].Value);
                }
            }

            return result;
        }

        private static void AssertMask(string name, int bodyPart)
        {
            var path = Path.Combine(HandsDir, "HandMask_" + name + ".mask");
            var text = File.ReadAllText(path);
            Assert.AreEqual("HandMask_" + name, Scalar(text, "m_Name"));
            StringAssert.Contains("m_Elements: []", text);
            var hex = Regex.Match(text, @"(?m)^  m_Mask: ([0-9a-f]+)$").Groups[1].Value;
            Assert.AreEqual(104, hex.Length);
            for (var i = 0; i < 13; i++)
            {
                var bytes = Convert.FromHexString(hex.Substring(i * 8, 8));
                var value = bytes[0] | bytes[1] << 8 | bytes[2] << 16 | bytes[3] << 24;
                Assert.AreEqual(i == bodyPart ? 1 : 0, value, "body part " + i);
            }
        }

        private static void AssertMainObjectId(string meta, string text)
        {
            if (meta.EndsWith(".anim.meta", StringComparison.Ordinal))
            {
                StringAssert.Contains("mainObjectFileID: 7400000", text);
            }
            else if (meta.EndsWith(".mask.meta", StringComparison.Ordinal))
            {
                StringAssert.Contains("mainObjectFileID: 31900000", text);
            }
            else if (meta.EndsWith(".cs.meta", StringComparison.Ordinal))
            {
                StringAssert.Contains("MonoImporter:", text);
            }
            else
            {
                StringAssert.Contains("folderAsset: yes", text);
            }
        }

        private static Dictionary<string, double> ExpectedPose(string pose)
        {
            var fist = MirroredSourcePose(FistClip);
            var grip = MirroredSourcePose(GripClip);
            if (pose == "Fist")
            {
                return fist;
            }

            if (pose == "Grip")
            {
                return grip;
            }

            if (pose == "TriggerGrip")
            {
                return WithIndexOverride(grip, -0.35, -0.55, -0.4);
            }

            if (pose == "Point")
            {
                return WithIndexOverride(fist, 0.5, 0.4, 0.3);
            }

            var rows = Authored[pose];
            var values = new Dictionary<string, double>();
            foreach (var hand in new[] { "Left", "Right" })
            {
                foreach (var finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                {
                    var row = rows[finger];
                    AddFinger(values, hand, finger, row.Item1, row.Item2, row.Item3, row.Item4);
                }
            }

            return values;
        }

        private static Dictionary<string, double> MirroredSourcePose(string sourcePath)
        {
            var right = new Dictionary<string, double>();
            foreach (var curve in ParseCurves(sourcePath))
            {
                if (curve.Attribute.StartsWith("RightHand.", StringComparison.Ordinal))
                {
                    right[curve.Attribute] = curve.Keys[0].Value;
                }
            }

            var result = new Dictionary<string, double>();
            foreach (var name in FingerOrder)
            {
                if (!name.StartsWith("LeftHand.", StringComparison.Ordinal))
                {
                    continue;
                }

                var rightName = "RightHand." + name.Substring("LeftHand.".Length);
                result[name] = right[rightName];
                result[rightName] = right[rightName];
            }

            return result;
        }

        private static Dictionary<string, double> WithIndexOverride(
            Dictionary<string, double> source, double s1, double s2, double s3)
        {
            var result = new Dictionary<string, double>(source);
            foreach (var hand in new[] { "Left", "Right" })
            {
                result[hand + "Hand.Index.1 Stretched"] = s1;
                result[hand + "Hand.Index.2 Stretched"] = s2;
                result[hand + "Hand.Index.3 Stretched"] = s3;
            }

            return result;
        }

        private static void AddFinger(
            Dictionary<string, double> values, string hand, string finger,
            double s1, double s2, double s3, double spread)
        {
            var prefix = hand + "Hand." + finger + ".";
            values[prefix + "1 Stretched"] = s1;
            values[prefix + "2 Stretched"] = s2;
            values[prefix + "3 Stretched"] = s3;
            values[prefix + "Spread"] = spread;
        }

        private static string ClipPath(string pose)
        {
            return Path.Combine(HandsDir, "HandPose_" + pose + ".anim");
        }

        private static string Scalar(string text, string key)
        {
            var match = Regex.Match(text, @"(?m)^\s*" + Regex.Escape(key) + @": (.+?)\r?$");
            Assert.IsTrue(match.Success, "missing " + key);
            return match.Groups[1].Value.Trim();
        }

        private static string[] ReadFingerOrder()
        {
            return ParseCurves(ReferenceClip)
                .Select(curve => curve.Attribute)
                .Where(name => name.EndsWith(" Stretched", StringComparison.Ordinal)
                               || name.EndsWith(".Spread", StringComparison.Ordinal))
                .ToArray();
        }

        private static List<ParsedCurve> ParseCurves(string path)
        {
            var text = File.ReadAllText(path);
            var start = text.IndexOf("  m_FloatCurves:", StringComparison.Ordinal);
            var end = text.IndexOf("  m_PPtrCurves:", start, StringComparison.Ordinal);
            Assert.GreaterOrEqual(start, 0, path);
            Assert.Greater(end, start, path);
            var blocks = Regex.Split(text.Substring(start, end - start), @"(?m)^  - serializedVersion: 2\r?\n");
            var curves = new List<ParsedCurve>();
            foreach (var block in blocks.Skip(1))
            {
                var attribute = Regex.Match(block, @"(?m)^    attribute: (.+?)\r?$");
                if (!attribute.Success)
                {
                    continue;
                }

                var curve = new ParsedCurve { Attribute = attribute.Groups[1].Value.Trim() };
                foreach (Match key in Regex.Matches(
                             block, @"(?m)^        time: ([^\r\n]+)\r?\n        value: ([^\r\n]+)\r?$"))
                {
                    curve.Keys.Add(new Key(
                        double.Parse(key.Groups[1].Value, CultureInfo.InvariantCulture),
                        double.Parse(key.Groups[2].Value, CultureInfo.InvariantCulture)));
                }

                curves.Add(curve);
            }

            return curves;
        }

        private static string FindProjectRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "Assets")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("Could not find the project root above " + AppContext.BaseDirectory);
        }

        private static bool GuidExistsAtHead(string guid)
        {
            var startInfo = new ProcessStartInfo("git")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("-C");
            startInfo.ArgumentList.Add(LiveRoot);
            startInfo.ArgumentList.Add("grep");
            startInfo.ArgumentList.Add("-l");
            startInfo.ArgumentList.Add(guid);
            startInfo.ArgumentList.Add("HEAD");
            startInfo.ArgumentList.Add("--");
            startInfo.ArgumentList.Add("*.meta");
            using var process = Process.Start(startInfo);
            Assert.IsNotNull(process);
            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.IsTrue(process.ExitCode == 1 || process.ExitCode == 0,
                "git grep failed for " + guid + ": " + error);
            return process.ExitCode == 0 && output.Length > 0;
        }

        private sealed class ParsedCurve
        {
            public string Attribute;
            public readonly List<Key> Keys = new();
        }

        private readonly struct Key
        {
            public readonly double Time;
            public readonly double Value;

            public Key(double time, double value)
            {
                Time = time;
                Value = value;
            }
        }
    }
}
