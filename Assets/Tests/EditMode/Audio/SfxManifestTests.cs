using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Zombera.Editor.Audio;

namespace Zombera.Audio.Tests
{
    public sealed class SfxManifestTests
    {
        // Source: PlayerFollowCamera.maxZoom = 20 m (Assets/01_Game/03_Characters/Camera/PlayerFollowCamera.cs:37).
        // The authored offset (0, 12, -8) is 14.42 m away and zoom clamps the orbit distance to 5..20 m, so 20 m
        // is the farthest normal camera-to-player distance a cue must survive.
        private const float MaxCameraDistanceMeters = 20f;
        private static readonly string[] FireCues = { "Fire.Small", "Fire.Medium", "Fire.Big" };

        [Test]
        public void Manifest_CoversEveryCueInMapping()
        {
            var expected = ReadMappingCues();
            var actual = ReadManifestCues().Keys;
            Assert.That(expected.Count, Is.EqualTo(59), "mapping.md rows (33 v1+A1 + 5 A2 + 2 A3 + Vehicle.Crash + 10 A4 + RPR blast + 4 casings + 3 fire)");
            Assert.That(actual.Count, Is.EqualTo(59), "manifest cues (56 live + 3 fire)");
            CollectionAssert.AreEquivalent(expected, actual);
        }

        [Test]
        public void BuilderResolve_FullProjectPathIsUsedAsIs()
        {
            var sourceRoot = ReadManifestSourceRoot();
            const string full = "Assets/Vefects/Free Fire VFX URP/Audio/SFX_FireSmall_L.wav";
            Assert.That(SfxContentBuilder.ResolveClipPath(sourceRoot, full), Is.EqualTo(full));
        }

        [Test]
        public void BuilderResolve_RelativeRowStillResolvesUnderSourceRoot()
        {
            var sourceRoot = ReadManifestSourceRoot();
            const string relative = "HUMAN/Footsteps/_Concrete_Footsteps/FOOTSTEP_Concrete_Walk_01_RR01_mono.wav";
            Assert.That(SfxContentBuilder.ResolveClipPath(sourceRoot, relative),
                Is.EqualTo(sourceRoot + "/" + relative));
        }

        [Test]
        public void BuilderResolve_AllExistingRowsAreByteIdentical()
        {
            var sourceRoot = ReadManifestSourceRoot();
            var checkedCues = 0;
            var changed = new List<string>();
            foreach (var pair in ReadManifestCues())
            {
                if (Array.IndexOf(FireCues, pair.Key) >= 0) continue;
                checkedCues++;
                foreach (var clip in pair.Value)
                {
                    if (clip.StartsWith("Assets/", StringComparison.Ordinal))
                    {
                        changed.Add(pair.Key + ": " + clip + " (full path in a pre-slot row)");
                        continue;
                    }

                    var before = sourceRoot + "/" + clip;
                    var after = SfxContentBuilder.ResolveClipPath(sourceRoot, clip);
                    if (!string.Equals(before, after, StringComparison.Ordinal))
                        changed.Add(pair.Key + ": " + clip);
                }
            }

            Assert.That(checkedCues, Is.EqualTo(56), "pre-slot cues");
            Assert.That(changed, Is.Empty, string.Join("\n", changed));
        }

        [Test]
        public void BuilderResolve_OnlyTheThreeFireRowsUseFullProjectPaths()
        {
            var fullPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in ReadManifestCues())
            {
                foreach (var clip in pair.Value)
                {
                    if (clip.StartsWith("Assets/", StringComparison.Ordinal)) fullPaths[pair.Key] = clip;
                }
            }

            Assert.That(fullPaths.Keys, Is.EquivalentTo(FireCues));
            Assert.That(fullPaths["Fire.Small"],
                Is.EqualTo("Assets/Vefects/Free Fire VFX URP/Audio/SFX_FireSmall_L.wav"));
            Assert.That(fullPaths["Fire.Medium"],
                Is.EqualTo("Assets/Vefects/Free Fire VFX URP/Audio/SFX_FireMedium_L.wav"));
            Assert.That(fullPaths["Fire.Big"],
                Is.EqualTo("Assets/Vefects/Free Fire VFX URP/Audio/SFX_FireBig_L.wav"));
        }

        [Test]
        public void BuilderPlan_InPlaceRowHasNoCopyDestination()
        {
            var sourceRoot = ReadManifestSourceRoot();
            var folder = "Assets/02_Shared/Audio/SFX/Fire.Small";
            const string full = "Assets/Vefects/Free Fire VFX URP/Audio/SFX_FireSmall_L.wav";
            Assert.That(SfxContentBuilder.IsInPlace(full), Is.True);
            Assert.That(SfxContentBuilder.ResolveClipPath(sourceRoot, full), Is.EqualTo(full));
            Assert.That(SfxContentBuilder.PlanDestination(sourceRoot, folder, full), Is.Null,
                "an in-place row has no copy destination");
            Assert.That(SfxContentBuilder.WritesImporterSettings(full), Is.False,
                "the builder must not write the Vefects .meta");
            Assert.That(SfxContentBuilder.NeedsDestinationFolder(new[] { full }), Is.False,
                "no Assets/02_Shared/Audio/SFX/Fire.* folder for an in-place row");
        }

        [Test]
        public void BuilderPlan_RelativeRowKeepsItsCopyDestination()
        {
            var sourceRoot = ReadManifestSourceRoot();
            var folder = "Assets/02_Shared/Audio/SFX/Footstep.Concrete";
            const string relative = "HUMAN/Footsteps/_Concrete_Footsteps/FOOTSTEP_Concrete_Walk_01_RR01_mono.wav";
            var expected = folder + "/" + Path.GetFileName(relative);
            Assert.That(SfxContentBuilder.IsInPlace(relative), Is.False);
            Assert.That(SfxContentBuilder.PlanDestination(sourceRoot, folder, relative), Is.EqualTo(expected));
            Assert.That(SfxContentBuilder.WritesImporterSettings(relative), Is.True);
            Assert.That(SfxContentBuilder.NeedsDestinationFolder(new[] { relative }), Is.True);
        }

        [Test]
        public void BuilderPlan_EveryRelativeClipStillCopies()
        {
            var sourceRoot = ReadManifestSourceRoot();
            var checkedClips = 0;
            var offenders = new List<string>();
            foreach (var pair in ReadManifestCues())
            {
                if (Array.IndexOf(FireCues, pair.Key) >= 0) continue;
                var folder = "Assets/02_Shared/Audio/SFX/" + pair.Key;
                foreach (var clip in pair.Value)
                {
                    checkedClips++;
                    var plan = SfxContentBuilder.PlanDestination(sourceRoot, folder, clip);
                    var expected = folder + "/" + Path.GetFileName(clip);
                    if (!string.Equals(plan, expected, StringComparison.Ordinal) ||
                        !SfxContentBuilder.WritesImporterSettings(clip))
                        offenders.Add(pair.Key + ": " + clip + " -> " + (plan ?? "null"));
                }
            }

            Assert.That(checkedClips, Is.EqualTo(167), "relative clips");
            Assert.That(offenders, Is.Empty, string.Join("\n", offenders));
        }

        [Test]
        public void Manifest_GunCuesClearTheFarthestNormalCameraDistance()
        {
            AssertCuesClearFarthestNormalCameraDistance(new[]
            {
                "Gun.DryFire", "Gun.Reload", "Gun.ReloadDone", "Gun.ReloadShotgun", "Gun.Pump",
                "Gun.Explosion"
            });
        }

        [Test]
        public void Manifest_StealthCuesClearTheFarthestNormalCameraDistance()
        {
            AssertCuesClearFarthestNormalCameraDistance(new[]
            {
                "Pickpocket.Fumble", "Takedown.Choke", "Takedown.KnifeStab"
            });
        }

        [Test]
        public void Manifest_LootAndBuildCuesKeepTheThirtyMetreMargin()
        {
            // v3o: Loot.Pickup is newly 3D-hooked and was 25 m; the task's 3D rule lifts it to 30 m.
            // Build.Place already holds 30 m so the next slot that hooks placement inherits the value.
            AssertCuesClearDistance(new[] { "Loot.Pickup", "Build.Place" }, 30f);
        }

        private static void AssertCuesClearFarthestNormalCameraDistance(string[] cues)
        {
            AssertCuesClearDistance(cues, MaxCameraDistanceMeters);
        }

        private static void AssertCuesClearDistance(string[] cues, float minimum)
        {
            var manifest = ReadManifestText();
            var below = new List<string>();
            foreach (var cue in cues)
            {
                var match = Regex.Match(manifest,
                    "\"cue\"\\s*:\\s*\"" + Regex.Escape(cue) + "\"[\\s\\S]*?\"maxDistance\"\\s*:\\s*([0-9.]+)");
                if (!match.Success)
                {
                    below.Add(cue + ": maxDistance missing");
                    continue;
                }

                var maxDistance = float.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                if (maxDistance < minimum)
                    below.Add(cue + ": " + maxDistance.ToString(CultureInfo.InvariantCulture) + " m");
            }

            Assert.That(below, Is.Empty,
                "maxDistance below " + minimum.ToString(CultureInfo.InvariantCulture) + " m:\n" +
                string.Join("\n", below));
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
            var sourceRoot = ReadManifestSourceRoot();
            var missing = new List<string>();
            foreach (var pair in ReadManifestCues())
            {
                foreach (var clip in pair.Value)
                {
                    var resolved = SfxContentBuilder.ResolveClipPath(sourceRoot, clip);
                    var path = Path.Combine(PackRoot(), resolved.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(path)) missing.Add(pair.Key + ": " + clip);
                }
            }

            Assert.That(missing, Is.Empty, string.Join("\n", missing));
        }

        // Licensed packs are not in git, so a worktree names the project that holds them.
        private static string PackRoot()
        {
            var packProject = System.Environment.GetEnvironmentVariable("ZOMBERA_SFX_PACK_ROOT");
            return string.IsNullOrEmpty(packProject) ? RepoRoot() : packProject;
        }

        private static string ReadManifestSourceRoot()
        {
            var match = Regex.Match(ReadManifestText(), "\"sourceRoot\"\\s*:\\s*\"([^\"]+)\"");
            Assert.That(match.Success, Is.True, "sourceRoot");
            return match.Groups[1].Value;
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
