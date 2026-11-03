// Scope: the VFX impact ids map to the two existing bullet cues, and an unknown id logs once without growing.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace Zombera.Audio.Tests
{
    public sealed class SfxImpactCueMapTests
    {
        [Test]
        public void VfxSettings_EveryCueIdMapsAsSpecified()
        {
            var ids = AssetCueIds();
            Assert.That(ids, Is.Not.Empty, "VfxSettings has no non-empty impact cue ids");
            foreach (var id in ids)
            {
                if (id == SfxImpactCueMap.FleshId)
                {
                    Assert.That(SfxImpactCueMap.Map(id), Is.EqualTo(SfxCueKind.BulletImpactFlesh), id);
                    continue;
                }

                if (id.StartsWith(SfxImpactCueMap.BulletPrefix, StringComparison.Ordinal))
                {
                    Assert.That(SfxImpactCueMap.Map(id), Is.EqualTo(SfxCueKind.BulletImpactWorld), id);
                    continue;
                }

                if (SfxImpactCueMap.IsKnownSilent(id))
                {
                    Assert.That(SfxImpactCueMap.Map(id), Is.EqualTo(SfxCueKind.None), id);
                    continue;
                }

                Assert.Fail("non-empty VfxSettings cue id is not mapped: " + id);
            }
        }

        [Test]
        public void Map_FutureBulletImpactsFallBackToWorldAndUnknownIdsAreSilent()
        {
            Assert.That(SfxImpactCueMap.Map("Bullet.ImpactLava"), Is.EqualTo(SfxCueKind.BulletImpactWorld),
                "a new surface id must not need a code change to stay audible");
            Assert.That(SfxImpactCueMap.Map("Bullet.ImpactFleshExtra"), Is.EqualTo(SfxCueKind.BulletImpactWorld));
            Assert.That(SfxImpactCueMap.Map("Melee.Block"), Is.EqualTo(SfxCueKind.None));
            Assert.That(SfxImpactCueMap.Map("Melee.Parry"), Is.EqualTo(SfxCueKind.None));
            Assert.That(SfxImpactCueMap.Map("Something.Else"), Is.EqualTo(SfxCueKind.None));
            Assert.That(SfxImpactCueMap.Map(null), Is.EqualTo(SfxCueKind.None));
            Assert.That(SfxImpactCueMap.Map(string.Empty), Is.EqualTo(SfxCueKind.None));
            Assert.That(SfxImpactCueMap.IsKnownSilent("Melee.Block"), Is.True);
            Assert.That(SfxImpactCueMap.IsKnownSilent("Melee.Parry"), Is.True);
            Assert.That(SfxImpactCueMap.IsKnownSilent("Bullet.ImpactMetal"), Is.False);
            Assert.That(SfxImpactCueMap.IsKnownSilent("Something.Else"), Is.False);
        }

        [Test]
        public void UnknownIds_LogOnceAndTheSetIsBounded()
        {
            var logs = new List<string>();
            var sink = NewSink(logs);

            sink.PlayImpactSound("Unknown.One", Vector3.zero);
            sink.PlayImpactSound("Unknown.One", Vector3.zero);
            Assert.That(logs.Count, Is.EqualTo(1), "one log per unknown id");

            sink.PlayImpactSound("Melee.Block", Vector3.zero);
            sink.PlayImpactSound("Melee.Parry", Vector3.zero);
            Assert.That(logs.Count, Is.EqualTo(1), "block and parry are silent owners, not unknown ids");

            for (var i = 0; i < SfxImpactSoundSink.UnknownLogCapacity + 4; i++)
                sink.PlayImpactSound("Unknown." + i, Vector3.zero);
            Assert.That(logs.Count, Is.EqualTo(SfxImpactSoundSink.UnknownLogCapacity),
                "the unknown set must stay a fixed small size");
        }

        private static SfxImpactSoundSink NewSink(List<string> logs)
        {
            return new SfxImpactSoundSink(new SfxImpactVoice(new NullPlayback()), logs.Add);
        }

        private static HashSet<string> AssetCueIds()
        {
            var path = Path.Combine(Root(), "Assets", "01_Game", "00_Framework", "Vfx", "Generated",
                "Resources", "VfxSettings.asset");
            Assert.That(File.Exists(path), Is.True, "missing " + path);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var matches = Regex.Matches(File.ReadAllText(path), @"(?m)^[ \t]*SfxCue:[ \t]*(.*?)[ \t]*$");
            foreach (Match match in matches)
            {
                var id = match.Groups[1].Value.Trim();
                if (id.Length > 0) ids.Add(id);
            }

            return ids;
        }

        private static string Root([CallerFilePath] string source = "")
        {
            return SfxStagePaths.Root(source);
        }

        private sealed class NullPlayback : ISfxImpactPlayback
        {
            public void PlayImpactCue(SfxCueKind kind, Vector3 position)
            {
            }
        }
    }
}
