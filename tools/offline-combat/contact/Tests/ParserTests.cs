using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace Zombera.ContactFrames.Tests
{
    [TestFixture]
    public sealed class ParserTests
    {
        // Deliberately not 30 fps: the parser and analyzer consume the time column as data, so any monotonic
        // grid is valid. Length is taken from the last sample time.
        private static readonly string[] HandmadeRows =
        {
            "clip,style,frame,time,bone,x,y,z",
            "Tiny,Jab,0,0.000000,Hips,0,0,0",
            "Tiny,Jab,0,0.000000,HipsForward,0,0,1",
            "Tiny,Jab,0,0.000000,RightHand,0,0,0",
            "Tiny,Jab,0,0.000000,LeftHand,0,0,0",
            "Tiny,Jab,1,0.100000,Hips,0,0,0",
            "Tiny,Jab,1,0.100000,RightHand,0,0,0.25",
            "Tiny,Jab,1,0.100000,LeftHand,0,0,0",
            "Tiny,Jab,2,0.200000,Hips,0,0,0",
            "Tiny,Jab,2,0.200000,RightHand,0,0,0.5",
            "Tiny,Jab,2,0.200000,LeftHand,0,0,0"
        };

        [Test]
        public void Parser_ReadsTinyHandmadeCsv()
        {
            List<SampleRow> rows = SamplesCsv.ReadLines(HandmadeRows);
            List<ClipTrack> tracks = ClipTrackBuilder.Build(rows);

            Assert.That(rows.Count, Is.EqualTo(10));
            Assert.That(tracks.Count, Is.EqualTo(1));

            ClipTrack track = tracks[0];
            Assert.That(track.Clip, Is.EqualTo("Tiny"));
            Assert.That(track.Style, Is.EqualTo("Jab"));
            Assert.That(track.FrameCount, Is.EqualTo(3));
            Assert.That(track.Length, Is.EqualTo(0.2).Within(1e-9));
            Assert.That(track.HipsForward.Z, Is.EqualTo(1.0).Within(1e-9));
            Assert.That(track.RequireBone("RightHand")[2].Z, Is.EqualTo(0.5).Within(1e-9));
        }

        [Test]
        public void Parser_ReadsTinyCsvThroughAnalyzer()
        {
            List<ClipTrack> tracks = ClipTrackBuilder.Build(SamplesCsv.ReadLines(HandmadeRows));

            ContactResult result = ContactAnalyzer.Analyze(tracks[0]);

            // The last sample is at 0.2 = 1.0 * length, always outside the 0.85 window, so frame 1 is the
            // in-window maximum. This is the same 0.85 exit rule the real clips use.
            Assert.That(result.Effector, Is.EqualTo("RightHand"));
            Assert.That(result.ContactFrame, Is.EqualTo(1));
            Assert.That(result.ContactTime, Is.EqualTo(0.1).Within(1e-9));
        }

        [Test]
        public void Parser_RejectsShortRow()
        {
            var lines = new List<string>(HandmadeRows);
            lines.Add("Tiny,Jab,3,0.300000,RightHand,0,0");

            Assert.Throws<FormatException>(() => SamplesCsv.ReadLines(lines));
        }

        [Test]
        public void Parser_RejectsGapInBoneFrames()
        {
            var lines = new List<string>(HandmadeRows);
            lines.Add("Tiny,Jab,3,0.300000,Hips,0,0,0");
            lines.Add("Tiny,Jab,3,0.300000,RightHand,0,0,0.75");
            lines.Add("Tiny,Jab,3,0.300000,LeftHand,0,0,0");
            lines.Add("Tiny,Jab,0,0.000000,Head,0,0,0");
            lines.Add("Tiny,Jab,2,0.200000,Head,0,0,0");

            Assert.Throws<FormatException>(() => ClipTrackBuilder.Build(SamplesCsv.ReadLines(lines)));
        }

        [Test]
        public void Parser_SerialisesAndReparsesRoundTrip()
        {
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory,
                "contact-parser-" + Guid.NewGuid().ToString("N") + ".csv");
            try
            {
                SamplesCsv.WriteFile(path, SamplesCsv.ReadLines(HandmadeRows));
                List<ClipTrack> tracks = ClipTrackBuilder.Build(SamplesCsv.ReadFile(path));

                Assert.That(tracks.Count, Is.EqualTo(1));
                Assert.That(tracks[0].FrameCount, Is.EqualTo(3));
                Assert.That(tracks[0].RequireBone("RightHand")[1].Z, Is.EqualTo(0.25).Within(1e-6));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
