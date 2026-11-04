// Offline coverage for the Unity-free survivor body/look helpers: the codec's invariant round-trip and
// rejection cases, plus the body-kind truth table the save capture branches on.
using System.Globalization;
using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Tests.Jobs.Offline
{
    public sealed class SurvivorBodySaveTests
    {
        [TestCase(0.98f, -1)]
        [TestCase(0.98f, 3)]
        [TestCase(1.04f, -1)]
        [TestCase(1.04f, 3)]
        public void Codec_RoundTripsScaleAndTint(float scale, int tintIndex)
        {
            var json = SurvivorLookCodec.Serialize(new SurvivorLook(scale, tintIndex));

            Assert.IsTrue(SurvivorLookCodec.TryParse(json, out var parsed), json);
            Assert.That(parsed.Scale, Is.EqualTo(scale));
            Assert.That(parsed.TintIndex, Is.EqualTo(tintIndex));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("v2|1|0")]
        [TestCase("v1|NaN|0")]
        [TestCase("v1|3|0")]
        [TestCase("v1|1|-2")]
        public void TryParse_RejectsInvalidPayloads(string json)
        {
            Assert.IsFalse(SurvivorLookCodec.TryParse(json, out _));
        }

        [Test]
        public void TryParse_UnderDeDeCulture_ReadsTheSameValue()
        {
            var original = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");

                Assert.IsTrue(SurvivorLookCodec.TryParse("v1|1.04|3", out var look));
                Assert.That(look.Scale, Is.EqualTo(1.04f));
                Assert.That(look.TintIndex, Is.EqualTo(3));
            }
            finally
            {
                CultureInfo.CurrentCulture = original;
            }
        }

        [TestCase(true, false, SquadBodyKind.Survivor)]
        [TestCase(true, true, SquadBodyKind.Uma)]
        [TestCase(false, false, SquadBodyKind.Uma)]
        [TestCase(false, true, SquadBodyKind.Uma)]
        public void Resolve_TruthTable(bool hasSurvivorController, bool hasCharacterAvatar, int expected)
        {
            Assert.AreEqual(expected, SquadBodyKind.Resolve(hasSurvivorController, hasCharacterAvatar));
        }
    }
}
