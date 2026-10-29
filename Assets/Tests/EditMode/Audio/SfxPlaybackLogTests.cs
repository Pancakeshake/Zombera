using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Zombera.Audio.Tests
{
    public sealed class SfxPlaybackLogTests
    {
        [Test]
        public void Record_WrapsAt256()
        {
            var log = new SfxPlaybackLog();
            for (var i = 0; i < 300; i++) log.Record(i, "cue", "clip", Vector3.zero, "tag");
            Assert.That(log.Count, Is.EqualTo(256));
            var buffer = new SfxPlaybackEntry[256];
            Assert.That(log.CopyRecent(buffer), Is.EqualTo(256));
            Assert.That(buffer[0].Time, Is.EqualTo(44f));
            Assert.That(buffer[255].Time, Is.EqualTo(299f));
        }

        [Test]
        public void CopyRecent_KeepsOldestToNewestOrder()
        {
            var log = new SfxPlaybackLog();
            for (var i = 0; i < 5; i++) log.Record(i, "cue", "clip", Vector3.zero, "tag");
            var buffer = new SfxPlaybackEntry[3];
            Assert.That(log.CopyRecent(buffer), Is.EqualTo(3));
            Assert.That(buffer[0].Time, Is.EqualTo(2f));
            Assert.That(buffer[2].Time, Is.EqualTo(4f));
        }

        [Test]
        public void WriteReport_FormatsOnlyAtWriteTime()
        {
            var log = new SfxPlaybackLog();
            log.Record(1.25f, "Melee.Swing", "WHOOSH_Air_Blade_RR1_mono", new Vector3(1f, 2f, 3f), "combat.windup");
            var writer = new StringWriter();
            log.WriteReport(writer);
            var report = writer.ToString();
            StringAssert.Contains("SfxPlaybackLog entries=1", report);
            StringAssert.Contains("t=1.250", report);
            StringAssert.Contains("cue=Melee.Swing", report);
            StringAssert.Contains("clip=WHOOSH_Air_Blade_RR1_mono", report);
            StringAssert.Contains("pos=(1.0,2.0,3.0)", report);
            StringAssert.Contains("tag=combat.windup", report);
        }

        [Test]
        public void Record_KeepsAndWritesVolumeScale()
        {
            var log = new SfxPlaybackLog();
            log.Record(1f, "Melee.HitFlesh", "IMPACT_Meat_RR1", Vector3.zero, "combat.hit", 0.5f);

            var buffer = new SfxPlaybackEntry[1];
            Assert.That(log.CopyRecent(buffer), Is.EqualTo(1));
            Assert.That(buffer[0].VolumeScale, Is.EqualTo(0.5f));

            var writer = new StringWriter();
            log.WriteReport(writer);
            StringAssert.Contains("vol=0.50", writer.ToString());
        }

        [Test]
        public void Record_WithoutScale_DefaultsToFull()
        {
            var log = new SfxPlaybackLog();
            log.Record(1f, "a", "b", Vector3.zero, "c");

            var buffer = new SfxPlaybackEntry[1];
            Assert.That(log.CopyRecent(buffer), Is.EqualTo(1));
            Assert.That(buffer[0].VolumeScale, Is.EqualTo(1f));
        }

        [Test]
        public void Clear_ResetsCount()
        {
            var log = new SfxPlaybackLog();
            log.Record(1f, "a", "b", Vector3.zero, "c");
            log.Clear();
            Assert.That(log.Count, Is.EqualTo(0));
            Assert.That(log.CopyRecent(new SfxPlaybackEntry[4]), Is.EqualTo(0));
        }
    }
}
