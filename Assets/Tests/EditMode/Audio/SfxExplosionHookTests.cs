using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    /// <summary>
    ///     CONTROL: the RPR blast reaches audio through exactly one bridge hook. The weapons partial must
    ///     subscribe and unsubscribe <c>WeaponExplosionEvent</c>, play <c>Gun.Explosion</c> at
    ///     <c>gameEvent.Point</c>, tag it with <c>TagWeaponExplosion</c>, and never read Radius or
    ///     VictimCount. Removing the subscription line fails this test (the negative control in runs/v3m).
    /// </summary>
    public sealed class SfxExplosionHookTests
    {
        private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
        {
            "SfxCueLibrary.cs",
            "SfxGameplayBridge.Weapons.cs"
        };

        [Test]
        public void Explosion_HasOneBridgeHook()
        {
            var audio = AudioRoot();
            var offenders = new List<string>();
            var hookFiles = 0;
            foreach (var file in Directory.GetFiles(audio, "*.cs", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(file);
                var text = File.ReadAllText(file);
                if (text.IndexOf("TagWeaponExplosion", StringComparison.Ordinal) >= 0) hookFiles++;
                if (Allowed.Contains(name)) continue;
                if (ReferencesExplosion(text)) offenders.Add(name);
            }

            Assert.That(offenders, Is.Empty,
                "Gun.Explosion must be reachable through WeaponExplosionEvent only; also found in " +
                string.Join(", ", offenders));
            Assert.That(hookFiles, Is.EqualTo(1), "exactly one file may own the Gun.Explosion play tag");

            var bridgePath = Path.Combine(audio, "Bridges", "SfxGameplayBridge.Weapons.cs");
            Assert.That(File.Exists(bridgePath), Is.True, "weapons bridge not found at " + bridgePath);
            var bridge = File.ReadAllText(bridgePath);
            Assert.That(bridge, Does.Contain("bus.Subscribe<WeaponExplosionEvent>(OnWeaponExplosion);"),
                "the bridge must subscribe WeaponExplosionEvent beside the other four");
            Assert.That(bridge, Does.Contain("bus.Unsubscribe<WeaponExplosionEvent>(OnWeaponExplosion);"),
                "the bridge must unsubscribe WeaponExplosionEvent beside the other four");
            Assert.That(bridge, Does.Contain("private const string TagWeaponExplosion = \"weapon.Gun.Explosion\";"),
                "TagWeaponExplosion must be the weapon.Gun.Explosion tag constant");
            Assert.That(bridge, Does.Contain("Play(SfxCueKind.GunExplosion, gameEvent.Point, TagWeaponExplosion);"),
                "the blast must play at gameEvent.Point, not the shooter or the muzzle");
            Assert.That(bridge, Does.Contain("case SfxCueKind.GunExplosion: return TagWeaponExplosion;"),
                "WeaponTag must map GunExplosion to its constant");
            Assert.That(MethodBody(bridge, "private void OnWeaponExplosion"), Does.Not.Contain("Radius")
                    .And.Not.Contain("VictimCount"),
                "the bridge must not read Radius or VictimCount");
        }

        private static bool ReferencesExplosion(string text)
        {
            return text.IndexOf("WeaponExplosionEvent", StringComparison.Ordinal) >= 0 ||
                   text.IndexOf("SfxCueKind.GunExplosion", StringComparison.Ordinal) >= 0 ||
                   text.IndexOf(".Gun.Explosion", StringComparison.Ordinal) >= 0;
        }

        private static string MethodBody(string text, string signature)
        {
            var start = text.IndexOf(signature, StringComparison.Ordinal);
            if (start < 0) return string.Empty;
            var open = text.IndexOf('{', start);
            if (open < 0) return string.Empty;
            var depth = 0;
            for (var i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && --depth == 0) return text.Substring(open, i - open + 1);
            }

            return string.Empty;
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
