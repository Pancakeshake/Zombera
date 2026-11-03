// EditMode mirror of tools/offline-world/jobs-lab/tests/Offline/SurvivorBodySaveTests.cs, plus the old-save
// JsonUtility default case that needs UnityEngine.
using System.Globalization;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Tests.Editor.WorldSessionLoad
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
            Assert.AreEqual(scale, parsed.Scale);
            Assert.AreEqual(tintIndex, parsed.TintIndex);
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
                Assert.AreEqual(1.04f, look.Scale);
                Assert.AreEqual(3, look.TintIndex);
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

        [Test]
        public void JsonUtility_OldSaveRow_KeepsSurvivorDefaults()
        {
            var data = JsonUtility.FromJson<SquadMemberSaveData>("{\"unitId\":\"a\"}");

            Assert.AreEqual(0, data.bodyKind);
            Assert.AreEqual(-1, data.survivorMorale);
            Assert.IsNotNull(data.survivorTraits);
            Assert.AreEqual(0, data.survivorTraits.Count);
            Assert.AreEqual(string.Empty, data.survivorLookJson);
        }
    }
}
