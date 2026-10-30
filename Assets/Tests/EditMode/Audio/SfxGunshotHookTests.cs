using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    /// <summary>
    ///     CONTROL: the rifle shot has exactly one path into audio. Only the cue library (it owns the enum), the
    ///     pure selector table (Rifle -&gt; Gunshot) and the weapons partial (the one play hook and its tag) may
    ///     name it; every other file under <c>Audio/</c> must not.
    /// </summary>
    public sealed class SfxGunshotHookTests
    {
        private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
        {
            "SfxCueLibrary.cs",
            "SfxWeaponCueSelector.cs",
            "SfxGameplayBridge.Weapons.cs"
        };

        [Test]
        public void Gunshot_HasExactlyOnePlayHook()
        {
            var scanned = new List<string>();
            var offenders = new List<string>();
            var playHooks = 0;
            foreach (var file in Directory.GetFiles(AudioRoot(), "*.cs", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(file);
                scanned.Add(name);
                var text = File.ReadAllText(file);
                if (text.IndexOf("TagWeaponGunshot", StringComparison.Ordinal) >= 0) playHooks++;
                if (Allowed.Contains(name)) continue;
                if (ReferencesGunshot(text)) offenders.Add(name);
            }

            Assert.That(scanned, Does.Contain("SfxCueLibrary.cs"), "scanned the wrong Audio folder");
            Assert.That(scanned, Does.Contain("SfxWeaponCueSelector.cs"), "scanned the wrong Audio folder");
            Assert.That(scanned, Does.Contain("SfxGameplayBridge.Weapons.cs"), "scanned the wrong Audio folder");
            Assert.That(offenders, Is.Empty,
                "Gunshot must be reachable through WeaponFiredEvent only; also found in " + string.Join(", ", offenders));
            Assert.That(playHooks, Is.EqualTo(1), "exactly one file may own the Gunshot play tag");
        }

        private static bool ReferencesGunshot(string text)
        {
            return text.IndexOf("SfxCueKind.Gunshot", StringComparison.Ordinal) >= 0 ||
                   text.IndexOf(".Gunshot", StringComparison.Ordinal) >= 0;
        }

        private static string AudioRoot()
        {
            var mapping = System.Environment.GetEnvironmentVariable("ZOMBERA_SFX_MAPPING");
            var root = !string.IsNullOrEmpty(mapping) && File.Exists(mapping)
                ? Path.GetDirectoryName(mapping)
                : RepoRoot();
            Assert.That(root, Is.Not.Null.And.Not.Empty, "stage root not found");
            var audio = Path.Combine(root, "Assets", "01_Game", "00_Framework", "Audio");
            Assert.That(Directory.Exists(audio), Is.True, "Audio folder not found at " + audio);
            return audio;
        }

        private static string RepoRoot()
        {
            var configured = System.Environment.GetEnvironmentVariable("ZOMBERA_ROOT");
            if (!string.IsNullOrEmpty(configured) && File.Exists(Path.Combine(configured, "AGENTS.md")))
                return configured;
            foreach (var start in new[] { Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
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
