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
    /// <summary>v3t: the three fire-loop rows are full Vefects project paths, not pack-relative clips.</summary>
    public sealed class SfxFireManifestTests
    {
        private static readonly string[] FireCues = { "Fire.Small", "Fire.Medium", "Fire.Big" };

        [Test]
        public void FireManifest_HasThreeCuesAndThreeClips()
        {
            var blocks = ReadCueBlocks();
            Assert.That(blocks.Count, Is.EqualTo(59), "manifest cues");
            var clips = 0;
            foreach (var block in blocks) clips += ClipCount(block.Value);
            Assert.That(clips, Is.EqualTo(170), "manifest clips");
            foreach (var cue in FireCues)
            {
                Assert.That(blocks.ContainsKey(cue), Is.True, cue);
                Assert.That(ClipCount(blocks[cue]), Is.EqualTo(1), cue + " clip");
            }
        }

        [Test]
        public void FireManifest_HasTheRequiredPlaybackValues()
        {
            var blocks = ReadCueBlocks();
            foreach (var cue in FireCues)
            {
                var block = blocks[cue];
                Assert.That(StringField(block, "bus"), Is.EqualTo("SFX"), cue + " bus");
                Assert.That(BoolField(block, "loop"), Is.True, cue + " loop");
                Assert.That(BoolField(block, "spatial"), Is.True, cue + " spatial");
                Assert.That(NumberField(block, "maxInstances"), Is.EqualTo(4), cue + " maxInstances");
                Assert.That(NumberField(block, "minInterval"), Is.EqualTo(0), cue + " minInterval");
                Assert.That(NumberField(block, "volume"), Is.EqualTo(0.6), cue + " volume");
                Assert.That(NumberField(block, "volumeJitter"), Is.EqualTo(0), cue + " volumeJitter");
                Assert.That(BoolField(block, "hasVolumeJitter"), Is.True, cue + " hasVolumeJitter");
                Assert.That(NumberField(block, "pitchMin"), Is.EqualTo(1), cue + " pitchMin");
                Assert.That(NumberField(block, "pitchMax"), Is.EqualTo(1), cue + " pitchMax");
                Assert.That(NumberField(block, "maxDistance"), Is.EqualTo(30), cue + " maxDistance");
                Assert.That(NumberField(block, "priority"), Is.EqualTo(96), cue + " priority");
            }

            // minDistance is authored by the builder, not the manifest, so pin the constant the cue asset gets.
            Assert.That(SfxContentBuilder.DefaultMinDistance, Is.EqualTo(2f), "builder minDistance");
        }

        [Test]
        public void FireManifest_ClipsAreTheThreeVefectsProjectPaths()
        {
            var blocks = ReadCueBlocks();
            foreach (var cue in FireCues)
            {
                var clips = Clips(blocks[cue]);
                Assert.That(clips.Count, Is.EqualTo(1), cue);
                var expected = "Assets/Vefects/Free Fire VFX URP/Audio/SFX_Fire" + Size(cue) + "_L.wav";
                Assert.That(clips[0], Is.EqualTo(expected), cue + " clip");
                Assert.That(File.Exists(FindProjectFile(Root(), expected)), Is.True, expected);
            }
        }

        [Test]
        public void FireManifest_ExistingRowsKeepTheirPackRelativeClips()
        {
            var fullPaths = new List<string>();
            foreach (var pair in ReadCueBlocks())
            {
                if (Array.IndexOf(FireCues, pair.Key) >= 0) continue;
                foreach (var clip in Clips(pair.Value))
                {
                    if (clip.StartsWith("Assets/", StringComparison.Ordinal))
                        fullPaths.Add(pair.Key + ": " + clip);
                }
            }

            Assert.That(fullPaths, Is.Empty, string.Join("\n", fullPaths));
        }

        [Test]
        public void FireManifest_BuilderPlansEveryFireClipInPlace()
        {
            var sourceRoot = SourceRoot();
            var offenders = new List<string>();
            foreach (var cue in FireCues)
            {
                var folder = "Assets/02_Shared/Audio/SFX/" + cue;
                foreach (var clip in Clips(ReadCueBlocks()[cue]))
                {
                    var expected = "Assets/Vefects/Free Fire VFX URP/Audio/SFX_Fire" + Size(cue) + "_L.wav";
                    var destination = SfxContentBuilder.PlanDestination(sourceRoot, folder, clip);
                    if (!string.Equals(clip, expected, StringComparison.Ordinal))
                        offenders.Add(cue + ": clip " + clip);
                    else if (!SfxContentBuilder.IsInPlace(clip))
                        offenders.Add(cue + ": not in place");
                    else if (destination != null)
                        offenders.Add(cue + ": copy destination " + destination);
                    else if (SfxContentBuilder.WritesImporterSettings(clip))
                        offenders.Add(cue + ": importer settings");
                    else if (SfxContentBuilder.NeedsDestinationFolder(new[] { clip }))
                        offenders.Add(cue + ": cue folder");
                }
            }

            Assert.That(offenders, Is.Empty, string.Join("\n", offenders));
        }

        private static string SourceRoot()
        {
            var match = Regex.Match(File.ReadAllText(ManifestPath()), "\"sourceRoot\"\\s*:\\s*\"([^\"]+)\"");
            Assert.That(match.Success, Is.True, "sourceRoot");
            return match.Groups[1].Value;
        }

        private static string Size(string cue)
        {
            return cue.Substring(cue.IndexOf('.') + 1);
        }

        private static string Root([CallerFilePath] string source = "")
        {
            return SfxStagePaths.Root(source);
        }

        private static string ManifestPath([CallerFilePath] string source = "")
        {
            return SfxStagePaths.ManifestPath(source);
        }

        /// <summary>The stage tree carries the audio sources but not the Vefects pack; walk up to the project.</summary>
        private static string FindProjectFile(string root, string projectPath)
        {
            var relative = projectPath.Replace('/', Path.DirectorySeparatorChar);
            var current = new DirectoryInfo(root);
            while (current != null)
            {
                var candidate = Path.Combine(current.FullName, relative);
                if (File.Exists(candidate)) return candidate;
                current = current.Parent;
            }

            // Licensed packs are not in git, so a worktree names the project that holds them.
            var packProject = System.Environment.GetEnvironmentVariable("ZOMBERA_SFX_PACK_ROOT");
            if (!string.IsNullOrEmpty(packProject) && File.Exists(Path.Combine(packProject, relative)))
                return Path.Combine(packProject, relative);

            Assert.Fail("project file not found under " + root + " or any ancestor: " + projectPath);
            return string.Empty;
        }

        private static Dictionary<string, string> ReadCueBlocks()
        {
            var manifest = File.ReadAllText(ManifestPath());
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
    }
}
