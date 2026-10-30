using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Zombera.Editor.Audio;

namespace Zombera.Audio.Tests
{
    public sealed class SfxManifestTests
    {
        [Test]
        public void Manifest_CoversEveryCueInMapping()
        {
            var expected = ReadMappingCues();
            var actual = ReadManifestCues().Keys;
            Assert.That(expected.Count, Is.EqualTo(41), "mapping.md rows (33 v1+A1 + 5 A2 + 2 A3 + Vehicle.Crash)");
            Assert.That(actual.Count, Is.EqualTo(41), "manifest cues (40 live + Vehicle.Crash)");
            CollectionAssert.AreEquivalent(expected, actual);
        }

        [Test]
        public void Manifest_EveryCueHasSerializedLibraryField()
        {
            var missing = new List<string>();
            foreach (var cue in ReadManifestCues().Keys)
            {
                var field = SfxContentBuilder.CueFieldName(cue);
                var found = typeof(SfxCueLibrary).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
                if (found == null) missing.Add(cue + ": " + field);
            }

            Assert.That(missing, Is.Empty, string.Join("\n", missing));
        }

        [TestCase("Melee.Swing", "_meleeSwing")]
        [TestCase("UI.Click", "_uiClick")]
        [TestCase("Car.EngineLoop", "_carEngineLoop")]
        [TestCase("Gunshot", "_gunshot")]
        [TestCase("Takedown.KnifeStab", "_takedownKnifeStab")]
        [TestCase("Amb.RainLight", "_ambRainLight")]
        [TestCase("Thunder.Strike", "_thunderStrike")]
        [TestCase("Melee.Parry", "_meleeParry")]
        [TestCase("Melee.BlockBreak", "_meleeBlockBreak")]
        [TestCase("Vehicle.Crash", "_vehicleCrash")]
        public void CueFieldName_MatchesSerializedLibraryField(string cue, string expected)
        {
            Assert.That(SfxContentBuilder.CueFieldName(cue), Is.EqualTo(expected));
            Assert.That(typeof(SfxCueLibrary).GetField(expected, BindingFlags.Instance | BindingFlags.NonPublic),
                Is.Not.Null, expected + " missing on SfxCueLibrary");
        }

        [Test]
        public void Manifest_HasNoDuplicateClipWithinCue()
        {
            var duplicates = new List<string>();
            foreach (var pair in ReadManifestCues())
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var clip in pair.Value)
                {
                    if (!seen.Add(clip)) duplicates.Add(pair.Key + ": " + clip);
                }
            }

            Assert.That(duplicates, Is.Empty, string.Join("\n", duplicates));
        }

        [Test]
        public void Manifest_EveryClipExistsUnderThePack()
        {
            var manifest = ReadManifestText();
            var sourceRoot = Regex.Match(manifest, "\"sourceRoot\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
            Assert.That(sourceRoot, Is.Not.Empty, "sourceRoot");
            var missing = new List<string>();
            foreach (var pair in ReadManifestCues())
            {
                foreach (var clip in pair.Value)
                {
                    var path = Path.Combine(RepoRoot(), sourceRoot.Replace('/', Path.DirectorySeparatorChar),
                        clip.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(path)) missing.Add(pair.Key + ": " + clip);
                }
            }

            Assert.That(missing, Is.Empty, string.Join("\n", missing));
        }

        private static List<string> ReadMappingCues()
        {
            var cues = new List<string>();
            var configured = System.Environment.GetEnvironmentVariable("ZOMBERA_SFX_MAPPING");
            var path = !string.IsNullOrEmpty(configured)
                ? configured
                : Path.Combine(RepoRoot(), "artifacts", "sfx", "mapping.md");
            Assert.That(File.Exists(path), Is.True, "mapping.md not found at " + path);
            foreach (var line in File.ReadAllLines(path))
            {
                if (!line.StartsWith("|", StringComparison.Ordinal)) continue;
                var cells = line.Split('|');
                if (cells.Length < 3) continue;
                if (!int.TryParse(cells[1].Trim(), out _)) continue;
                var cue = cells[2].Trim();
                var slash = cue.IndexOf(" / ", StringComparison.Ordinal);
                cues.Add(slash >= 0 ? cue.Substring(0, slash).Trim() : cue);
            }

            return cues;
        }

        private static Dictionary<string, List<string>> ReadManifestCues()
        {
            var manifest = ReadManifestText();
            var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (Match cueMatch in Regex.Matches(manifest, "\"cue\"\\s*:\\s*\"([^\"]+)\""))
            {
                var clipsKey = manifest.IndexOf("\"clips\"", cueMatch.Index, StringComparison.Ordinal);
                var open = clipsKey >= 0 ? manifest.IndexOf('[', clipsKey) : -1;
                var close = open >= 0 ? manifest.IndexOf(']', open) : -1;
                var clips = new List<string>();
                if (open >= 0 && close > open)
                {
                    var block = manifest.Substring(open + 1, close - open - 1);
                    foreach (Match clipMatch in Regex.Matches(block, "\"([^\"]+)\""))
                        clips.Add(clipMatch.Groups[1].Value);
                }

                result[cueMatch.Groups[1].Value] = clips;
            }

            return result;
        }

        private static string ReadManifestText()
        {
            var configured = System.Environment.GetEnvironmentVariable("ZOMBERA_SFX_MANIFEST");
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
                return File.ReadAllText(configured);
            var applied = Path.Combine(RepoRoot(), "Assets", "Editor", "Audio", "sfx-manifest.json");
            var staged = Path.Combine(RepoRoot(), "artifacts", "sfx", "stage", "Assets", "Editor", "Audio",
                "sfx-manifest.json");
            var path = File.Exists(applied) ? applied : staged;
            Assert.That(File.Exists(path), Is.True, "sfx-manifest.json not found");
            return File.ReadAllText(path);
        }

        private static string RepoRoot()
        {
            var configured = System.Environment.GetEnvironmentVariable("ZOMBERA_ROOT");
            if (!string.IsNullOrEmpty(configured) && File.Exists(Path.Combine(configured, "AGENTS.md")))
                return configured;
            var testDirectory = Path.GetDirectoryName(typeof(SfxManifestTests).Assembly.Location);
            foreach (var start in new[] { Directory.GetCurrentDirectory(), testDirectory })
            {
                if (string.IsNullOrEmpty(start)) continue;
                var directory = new DirectoryInfo(start);
                while (directory != null)
                {
                    if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) return directory.FullName;
                    directory = directory.Parent;
                }
            }

            throw new DirectoryNotFoundException("Could not locate the Zombera repo root (AGENTS.md).");
        }
    }
}
