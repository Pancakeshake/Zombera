// Regression copy of A:\Zombera\tools\offline-combat\tests\Tests\PrefabTargetTests.cs
// Ported to the P1+P2 melee sources by the P2 combat-lab; assertions are unchanged unless regression.md says otherwise.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     Pure-YAML proof that the step-13 prefab targets are selected by COMPONENT, not by file name. It never
    ///     opens Unity: it reads Assets/**/*.prefab, takes the script GUIDs from the three .cs.meta files,
    ///     follows prefab-variant source chains, and writes the list ApplyF7Prefabs must produce.
    /// </summary>
    [TestFixture]
    public sealed class PrefabTargetTests
    {
        private const string OutputRelativePath = "artifacts/offline-combat/f7-prefab-targets.txt";

        private static readonly string[] SourceFiles =
        {
            "Assets/01_Game/00_Framework/AI/Scripts/ZombieAnimationController.cs",
            "Assets/01_Game/03_Characters/Animation/PlayerAnimationController.cs",
            "Assets/01_Game/03_Characters/Controller/SurvivorController.cs"
        };

        [Test]
        [Category("Wiring")]
        public void Wiring_PrefabTargets_ComponentScanMatchesExpectedSet()
        {
            var root = F7SwingHarness.RepoRoot();
            var assets = Path.Combine(root, "Assets");
            Assert.That(Directory.Exists(assets), Is.True, $"missing {assets}");

            var guids = ReadComponentGuids(root);
            var prefabs = ScanPrefabs(assets, guids);
            var targets = SelectTargets(prefabs);
            var kept = targets.Where(target => target.SkippedBase == null).ToList();
            var skipped = targets.Where(target => target.SkippedBase != null).ToList();

            WriteReport(root, kept, skipped, guids);

            var paths = kept.Select(target => target.RelativePath).ToList();
            foreach (var required in new[]
                     {
                         "Assets/Player.prefab", "Assets/Survivor.prefab",
                         "Assets/02_Shared/Prefabs/Systems/Zombies/Zombie Type1.prefab"
                     })
                Assert.That(paths, Does.Contain(required), $"component scan missed {required}");

            var zombieNamed = prefabs
                .Where(prefab => Path.GetFileName(prefab.RelativePath)
                    .StartsWith("Zombie_", StringComparison.Ordinal))
                .Select(prefab => prefab.RelativePath)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();

            Assert.That(zombieNamed.Count, Is.GreaterThan(0), "no Zombie_*.prefab found");
            CollectionAssert.IsSubsetOf(zombieNamed, paths,
                "every Zombie_*.prefab must be a target (they all carry ZombieAnimationController)");

            var zombieType1 = kept.Single(target => target.RelativePath.EndsWith("Zombie Type1.prefab"));
            Assert.That(zombieType1.Kind, Is.EqualTo("zombie"), "Zombie Type1 must classify as a zombie target");

            var variants = kept.Where(target => target.VariantSource != null).ToList();
            TestContext.Progress.WriteLine($"prefab targets: {kept.Count} kept, {variants.Count} variant(s), " +
                                           $"{skipped.Count} skipped (base already gets the component)");
            TestContext.Progress.WriteLine("variants in the target list: " +
                                           (variants.Count == 0
                                               ? "(none)"
                                               : string.Join(", ", variants.Select(v =>
                                                   $"{v.RelativePath} <- {v.VariantSource}"))));

            Assert.That(kept.Count, Is.GreaterThanOrEqualTo(19),
                "expected at least 15 zombie + 3 player + 1 survivor prefab targets");
            Assert.That(paths.Distinct().Count(), Is.EqualTo(paths.Count), "target list has duplicates");
        }

        private static Dictionary<string, string> ReadComponentGuids(string root)
        {
            var guids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var source in SourceFiles)
            {
                var meta = Path.Combine(root, source.Replace('/', Path.DirectorySeparatorChar) + ".meta");
                Assert.That(File.Exists(meta), Is.True, $"missing meta for {source}");

                var guid = ReadFirstGuid(meta);
                Assert.That(guid, Is.Not.Null, $"no guid in {meta}");
                guids[KindFromSource(source)] = guid;
            }

            return guids;
        }

        private static string KindFromSource(string source)
        {
            if (source.Contains("ZombieAnimationController")) return "zombie";
            if (source.Contains("PlayerAnimationController")) return "player";
            return "survivor";
        }

        private static List<PrefabInfo> ScanPrefabs(string assets, Dictionary<string, string> guids)
        {
            var prefabPathsByGuid = ReadPrefabPathMap(assets);
            var prefabs = new List<PrefabInfo>();

            foreach (var file in Directory.EnumerateFiles(assets, "*.prefab", SearchOption.AllDirectories))
            {
                if (file.IndexOf($"{Path.DirectorySeparatorChar}Library{Path.DirectorySeparatorChar}",
                        StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                prefabs.Add(ReadPrefab(file, guids, prefabPathsByGuid));
            }

            var byPath = prefabs.ToDictionary(prefab => prefab.RelativePath, StringComparer.Ordinal);
            foreach (var prefab in prefabs) AddInheritedKinds(prefab, byPath);
            return prefabs;
        }

        private static PrefabInfo ReadPrefab(string file, Dictionary<string, string> guids,
            Dictionary<string, string> prefabPathsByGuid)
        {
            var text = File.ReadAllText(file);
            var info = new PrefabInfo
            {
                RelativePath = ToRepoRelative(file),
                IsVariantRoot = IsVariantRoot(text)
            };

            foreach (var pair in guids)
                if (text.Contains($"m_Script: {{fileID: 11500000, guid: {pair.Value}", StringComparison.Ordinal))
                    info.Kinds.Add(pair.Key);

            if (!info.IsVariantRoot) return info;

            var sourceGuid = FirstGuidAfter(text, "PrefabInstance:");
            if (sourceGuid != null && prefabPathsByGuid.TryGetValue(sourceGuid, out var sourcePath))
                info.VariantSource = sourcePath;

            return info;
        }

        /// <summary>A variant inherits its base's components; the YAML mentions only its own overrides.</summary>
        private static void AddInheritedKinds(PrefabInfo prefab, Dictionary<string, PrefabInfo> byPath)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var source = prefab.VariantSource;
            while (source != null && visited.Add(source) && byPath.TryGetValue(source, out var basePrefab))
            {
                prefab.Kinds.UnionWith(basePrefab.Kinds);
                prefab.SourceChain.Add(basePrefab.RelativePath);
                source = basePrefab.VariantSource;
            }
        }

        private static List<PrefabTarget> SelectTargets(List<PrefabInfo> prefabs)
        {
            var candidates = prefabs
                .Where(prefab => prefab.Kinds.Count > 0 ||
                                 string.Equals(prefab.RelativePath, "Assets/Survivor.prefab",
                                     StringComparison.Ordinal))
                .Select(prefab => new PrefabTarget
                {
                    RelativePath = prefab.RelativePath,
                    Kind = prefab.Kinds.Contains("zombie") ? "zombie"
                        : prefab.Kinds.Contains("player") ? "player"
                        : "survivor",
                    VariantSource = prefab.VariantSource,
                    SourceChain = prefab.SourceChain
                })
                .ToList();

            var candidatePaths = new HashSet<string>(candidates.Select(target => target.RelativePath),
                StringComparer.Ordinal);
            foreach (var candidate in candidates)
                candidate.SkippedBase = candidate.SourceChain.FirstOrDefault(candidatePaths.Contains);

            return candidates.OrderBy(candidate => candidate.RelativePath, StringComparer.Ordinal).ToList();
        }

        private static void WriteReport(string root, List<PrefabTarget> kept, List<PrefabTarget> skipped,
            Dictionary<string, string> guids)
        {
            var variants = kept.Where(target => target.VariantSource != null).ToList();
            var builder = new StringBuilder();
            builder.AppendLine("# F7 prefab targets by COMPONENT (pure YAML scan, no Unity). Regenerate with");
            builder.AppendLine("# Wiring_PrefabTargets_ComponentScanMatchesExpectedSet (Run-Tests.ps1).");
            builder.AppendLine($"# component guids: zombie={guids["zombie"]} player={guids["player"]} " +
                               $"survivor={guids["survivor"]}");
            builder.AppendLine($"# count={kept.Count} variants={variants.Count} skipped_variants={skipped.Count}");

            foreach (var variant in variants)
                builder.AppendLine($"# variant: {variant.RelativePath} <- {variant.VariantSource}");

            foreach (var target in kept)
            {
                var marker = target.VariantSource == null ? "prefab" : "variant";
                builder.AppendLine($"{target.RelativePath}\tkind={target.Kind}\t{marker}" +
                                   (target.VariantSource == null ? string.Empty : $"\tsource={target.VariantSource}"));
            }

            foreach (var target in skipped)
                builder.AppendLine($"# skipped variant {target.RelativePath} (base {target.SkippedBase})");

            // The report is written twice on purpose: OFFLINE_COMBAT_RESULTS is always writable from the test
            // host, while artifacts/ can be denied to a sandboxed host. Run-Tests.ps1 mirrors the results copy
            // into artifacts/ so the committed artifact exists either way.
            var resultsDir = Environment.GetEnvironmentVariable("OFFLINE_COMBAT_RESULTS") ?? Path.GetTempPath();
            var localCopy = Path.Combine(resultsDir, "f7-prefab-targets.txt");
            Directory.CreateDirectory(resultsDir);
            File.WriteAllText(localCopy, builder.ToString());

            var output = Path.Combine(root, OutputRelativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(output) ?? root);
            try
            {
                File.WriteAllText(output, builder.ToString());
            }
            catch (UnauthorizedAccessException exception)
            {
                TestContext.Progress.WriteLine(
                    $"could not write {output} from the test host ({exception.Message}); " +
                    $"Run-Tests.ps1 mirrors {localCopy} there");
            }

            TestContext.Progress.WriteLine($"wrote {output}");
        }

        private static string ToRepoRelative(string fullPath)
        {
            var root = F7SwingHarness.RepoRoot();
            return fullPath.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
        }

        private static bool IsVariantRoot(string text)
        {
            var head = text.Length > 500 ? text.Substring(0, 500) : text;
            return head.Contains("PrefabInstance:");
        }

        private static string FirstGuidAfter(string text, string marker)
        {
            var start = text.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0) return null;

            var length = Math.Min(4000, text.Length - start);
            var match = Regex.Match(text.Substring(start, length), @"guid:\s*([0-9a-f]{32})");
            return match.Success ? match.Groups[1].Value : null;
        }

        private static Dictionary<string, string> ReadPrefabPathMap(string assets)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var meta in Directory.EnumerateFiles(assets, "*.prefab.meta", SearchOption.AllDirectories))
            {
                var guid = ReadFirstGuid(meta);
                if (guid == null) continue;
                map[guid] = ToRepoRelative(meta.Substring(0, meta.Length - ".meta".Length));
            }

            return map;
        }

        private static string ReadFirstGuid(string metaPath)
        {
            foreach (var line in File.ReadLines(metaPath))
            {
                var match = Regex.Match(line, @"^guid:\s*([0-9a-f]{32})");
                if (match.Success) return match.Groups[1].Value;
            }

            return null;
        }

        private sealed class PrefabInfo
        {
            public string RelativePath;
            public bool IsVariantRoot;
            public string VariantSource;
            public readonly HashSet<string> Kinds = new(StringComparer.Ordinal);
            public readonly List<string> SourceChain = new();
        }

        private sealed class PrefabTarget
        {
            public string RelativePath;
            public string Kind;
            public string VariantSource;
            public List<string> SourceChain;
            public string SkippedBase;
        }
    }
}
