using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Zombera.Editor.Audio;

namespace Zombera.Audio.Tests
{
    public sealed class SfxCasingManifestTests
    {
        private static readonly string[] CasingCues =
        {
            "Casing.Pistol", "Casing.Rifle", "Casing.Shotgun", "Casing.Heavy"
        };

        private static readonly string[] FireCues =
        {
            "Fire.Small", "Fire.Medium", "Fire.Big"
        };

        [Test]
        public void CasingManifest_HasFourCuesAndElevenClips()
        {
            var blocks = ReadCueBlocks();
            Assert.That(blocks.Count, Is.EqualTo(59), "manifest cues");
            var clips = 0;
            foreach (var block in blocks) clips += ClipCount(block.Value);
            Assert.That(clips, Is.EqualTo(170), "manifest clips");
            foreach (var cue in CasingCues) Assert.That(blocks.ContainsKey(cue), Is.True, cue);
            Assert.That(ClipCount(blocks["Casing.Pistol"]), Is.EqualTo(3));
            Assert.That(ClipCount(blocks["Casing.Rifle"]), Is.EqualTo(3));
            Assert.That(ClipCount(blocks["Casing.Shotgun"]), Is.EqualTo(3));
            Assert.That(ClipCount(blocks["Casing.Heavy"]), Is.EqualTo(2));
        }

        [Test]
        public void CasingManifest_HasTheRequiredPlaybackValues()
        {
            var blocks = ReadCueBlocks();
            foreach (var cue in CasingCues)
            {
                var block = blocks[cue];
                Assert.That(StringField(block, "bus"), Is.EqualTo("SFX"), cue + " bus");
                Assert.That(BoolField(block, "spatial"), Is.True, cue + " spatial");
                Assert.That(NumberField(block, "maxInstances"), Is.EqualTo(2), cue + " maxInstances");
                Assert.That(NumberField(block, "minInterval"), Is.EqualTo(0.12), cue + " minInterval");
                Assert.That(NumberField(block, "volume"), Is.EqualTo(0.5), cue + " volume");
                Assert.That(NumberField(block, "maxDistance"), Is.EqualTo(25), cue + " maxDistance");
                Assert.That(NumberField(block, "priority"), Is.EqualTo(64), cue + " priority");
                var pitchMin = NumberField(block, "pitchMin");
                var pitchMax = NumberField(block, "pitchMax");
                if (cue == "Casing.Heavy")
                {
                    Assert.That(pitchMin, Is.EqualTo(0.75), "Heavy pitchMin");
                    Assert.That(pitchMax, Is.EqualTo(0.82), "Heavy pitchMax");
                }
                else
                {
                    Assert.That(pitchMin, Is.EqualTo(0.95), cue + " pitchMin");
                    Assert.That(pitchMax, Is.EqualTo(1.05), cue + " pitchMax");
                }
            }
        }

        [Test]
        public void CasingManifest_AllExistingCuesStay128()
        {
            var blocks = ReadCueBlocks();
            var offenders = new List<string>();
            foreach (var pair in blocks)
            {
                // Casing.* and the v3t Fire.* loops carry their own explicit priorities.
                if (Array.IndexOf(CasingCues, pair.Key) >= 0) continue;
                if (Array.IndexOf(FireCues, pair.Key) >= 0) continue;
                var match = Regex.Match(pair.Value, "\"priority\"\\s*:\\s*(-?[0-9]+)");
                var priority = match.Success
                    ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)
                    : 0;
                if (SfxContentBuilder.EffectivePriority(priority) != 128) offenders.Add(pair.Key);
            }

            Assert.That(offenders, Is.Empty, "existing cues changed priority: " + string.Join(", ", offenders));
            Assert.That(SfxContentBuilder.EffectivePriority(0), Is.EqualTo(128), "absent priority");
            Assert.That(SfxContentBuilder.EffectivePriority(-1), Is.EqualTo(128), "non-positive priority");
            Assert.That(SfxContentBuilder.EffectivePriority(64), Is.EqualTo(64), "explicit priority");
        }

        [Test]
        public void CasingManifest_EveryCasingClipExistsInThePack()
        {
            var manifest = ReadManifestText();
            var sourceRoot = Regex.Match(manifest, "\"sourceRoot\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
            var root = Root();
            var packRoot = FindPackRoot(root, sourceRoot);
            var blocks = ReadCueBlocks();
            var missing = new List<string>();
            foreach (var cue in CasingCues)
            {
                foreach (var clip in Clips(blocks[cue]))
                {
                    var path = Path.Combine(packRoot, clip.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(path)) missing.Add(cue + ": " + clip);
                }
            }

            Assert.That(missing, Is.Empty, string.Join("\n", missing));
        }

        [Test]
        public void CasingMapping_Has59RowsEndingWithTheFourCasingsThenFire()
        {
            var rows = new List<string>();
            var configured = System.Environment.GetEnvironmentVariable("ZOMBERA_SFX_MAPPING");
            var mapping = !string.IsNullOrEmpty(configured)
                ? configured
                : Path.Combine(Root(), "artifacts", "sfx", "mapping.md");
            Assert.That(File.Exists(mapping), Is.True, "mapping.md not found at " + mapping);
            foreach (var line in File.ReadAllLines(mapping))
            {
                if (!line.StartsWith("|", StringComparison.Ordinal)) continue;
                var cells = line.Split('|');
                if (cells.Length < 3 || !int.TryParse(cells[1].Trim(), out _)) continue;
                rows.Add(cells[2].Trim());
            }

            Assert.That(rows.Count, Is.EqualTo(59));
            Assert.That(rows.GetRange(52, 4), Is.EqualTo(CasingCues));
            Assert.That(rows.GetRange(56, 3), Is.EqualTo(FireCues));
        }

        /// <summary>
        ///     The stage tree carries the audio sources but not the 1.7 GB third-party pack; use the
        ///     nearest ancestor that does. This is independent of every ZOMBERA_* harness variable.
        /// </summary>
        private static string FindPackRoot(string root, string sourceRoot)
        {
            var relative = sourceRoot.Replace('/', Path.DirectorySeparatorChar);
            var current = new DirectoryInfo(root);
            while (current != null)
            {
                var candidate = Path.Combine(current.FullName, relative);
                if (Directory.Exists(candidate)) return candidate;
                current = current.Parent;
            }

            // Licensed packs are not in git, so a worktree names the project that holds them.
            var packProject = System.Environment.GetEnvironmentVariable("ZOMBERA_SFX_PACK_ROOT");
            if (!string.IsNullOrEmpty(packProject) && Directory.Exists(Path.Combine(packProject, relative)))
                return Path.Combine(packProject, relative);

            Assert.Fail("source pack not found under " + root + " or any ancestor: " + sourceRoot);
            return string.Empty;
        }

        private static Dictionary<string, string> ReadCueBlocks()
        {
            var manifest = ReadManifestText();
            var matches = Regex.Matches(manifest, "\"cue\"\\s*:\\s*\"([^\"]+)\"");
            var blocks = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < matches.Count; i++)
            {
                var start = matches[i].Index;
                var end = i + 1 < matches.Count ? matches[i + 1].Index : manifest.Length;
                blocks[matches[i].Groups[1].Value] = manifest.Substring(start, end - start);
            }

            return blocks;
        }

        private static string ReadManifestText()
        {
            return File.ReadAllText(Path.Combine(Root(), "Assets", "Editor", "Audio", "sfx-manifest.json"));
        }

        private static int ClipCount(string block)
        {
            return Clips(block).Count;
        }

        private static List<string> Clips(string block)
        {
            var clips = new List<string>();
            var key = block.IndexOf("\"clips\"", StringComparison.Ordinal);
            var open = key >= 0 ? block.IndexOf('[', key) : -1;
            var close = open >= 0 ? block.IndexOf(']', open) : -1;
            if (open < 0 || close <= open) return clips;
            foreach (Match match in Regex.Matches(block.Substring(open + 1, close - open - 1), "\"([^\"]+)\""))
                clips.Add(match.Groups[1].Value);
            return clips;
        }

        private static string StringField(string block, string name)
        {
            var match = Regex.Match(block, "\"" + name + "\"\\s*:\\s*\"([^\"]*)\"");
            return match.Success ? match.Groups[1].Value : string.Empty;
        }

        private static double NumberField(string block, string name)
        {
            var match = Regex.Match(block, "\"" + name + "\"\\s*:\\s*(-?[0-9.]+)");
            Assert.That(match.Success, Is.True, name + " missing");
            return double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        private static bool BoolField(string block, string name)
        {
            return Regex.IsMatch(block, "\"" + name + "\"\\s*:\\s*true");
        }

        private static string Root([CallerFilePath] string source = "")
        {
            return SfxStagePaths.Root(source);
        }
    }
}
