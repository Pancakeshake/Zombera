// P0d F1: line voices are plain|formal|street|folksy|any. Formal is also a profile register; Any is a
// line-only neutral voice (no 1.5x match bonus, never filtered out).
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class SocialVoiceTests
    {
        [Test]
        public void FormalAndAnyRoundTripThroughTheWireText()
        {
            AssertRoundTrip("plain", NpcVoiceRegister.Plain);
            AssertRoundTrip("street", NpcVoiceRegister.Street);
            AssertRoundTrip("folksy", NpcVoiceRegister.Folksy);
            AssertRoundTrip("formal", NpcVoiceRegister.Formal);
            AssertRoundTrip("any", NpcVoiceRegister.Any);

            NpcVoiceRegister register;
            Assert.IsFalse(SocialEnumText.TryParseVoiceRegister("shouty", out register), "unknown voice must not parse");
            Assert.IsFalse(SocialEnumText.TryParseVoiceRegister(null, out register), "null voice must not parse");
        }

        [Test]
        public void GeneratedProfilesUseTheFormalRegisterAboutFifteenPercentOfTheTime()
        {
            NamePoolSet names = NamePoolsForTests.Create();
            int formal = 0;
            const int count = 10000;
            for (int seed = 0; seed < count; seed++)
            {
                NpcProfile profile = NpcProfileGenerator.Generate(NpcProfileGeneratorTests.Inputs(seed), names);
                Assert.AreNotEqual(NpcVoiceRegister.Any, profile.Voice.Register, "seed " + seed + ": profiles are never Any");
                if (profile.Voice.Register == NpcVoiceRegister.Formal)
                {
                    formal++;
                }
            }

            double share = (double)formal / count;
            Assert.GreaterOrEqual(share, 0.10, "formal register share " + share + " (target ~0.15)");
            Assert.LessOrEqual(share, 0.20, "formal register share " + share + " (target ~0.15)");
        }

        private static void AssertRoundTrip(string text, NpcVoiceRegister expected)
        {
            NpcVoiceRegister register;
            Assert.IsTrue(SocialEnumText.TryParseVoiceRegister(text, out register), "'" + text + "' should parse");
            Assert.AreEqual(expected, register, text);
            Assert.AreEqual(text, SocialEnumText.VoiceRegister(expected), text);
        }
    }
}
