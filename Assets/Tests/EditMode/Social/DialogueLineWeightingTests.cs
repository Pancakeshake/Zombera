// Weighted line selection (PLAN 8): score = weight x trait x voice must BIAS the pick, not only gate it.
using System.Text;
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class DialogueLineWeightingTests
    {
        private const int Picks = 10000;

        [Test]
        public void TraitMatchedLinesTakeTwoThirdsOfTheWeightedPicks()
        {
            DialogueLineLibrary library = BuildLibrary(10, "plain", "[]", 1, 10, "plain", "[\"loyal\"]", 1);
            var profile = new NpcProfile
            {
                Key = NpcKey.Person(7),
                Traits = new[] { "loyal" },
                Voice = new NpcVoice { Register = NpcVoiceRegister.Plain }
            };

            // A fresh selector per pick empties the last-3 ring, so this measures the score bias alone.
            double share = ShareOfSecondGroup(library, profile);
            Assert.GreaterOrEqual(share, 0.62, "trait-matched share " + share);
            Assert.LessOrEqual(share, 0.72, "trait-matched share " + share);
        }

        [Test]
        public void VoiceMatchedLinesGainShareFromTheOneAndAHalfFactor()
        {
            DialogueLineLibrary library = BuildLibrary(10, "plain", "[]", 1, 10, "street", "[]", 1);
            var profile = new NpcProfile
            {
                Key = NpcKey.Person(7),
                Traits = new string[0],
                Voice = new NpcVoice { Register = NpcVoiceRegister.Street }
            };

            // 3/2 weighting puts the voice-matched half at 10*3 / (10*2 + 10*3) = 0.6, not the unbiased 0.5.
            double share = ShareOfSecondGroup(library, profile);
            Assert.GreaterOrEqual(share, 0.55, "voice-matched share " + share);
            Assert.LessOrEqual(share, 0.65, "voice-matched share " + share);
        }

        [Test]
        public void AnyVoiceLinesGetNoBonusAndAreNeverExcluded()
        {
            // Group a is the profile's own register (plain), group b is voice "any". Any must behave as a
            // NON-match (2) next to the match (3): 20 / (30 + 20) = 0.4. An excluded Any would score 0;
            // an Any given the 1.5x bonus would score 0.5.
            DialogueLineLibrary library = BuildLibrary(10, "plain", "[]", 1, 10, "any", "[]", 1);
            var profile = new NpcProfile
            {
                Key = NpcKey.Person(7),
                Traits = new string[0],
                Voice = new NpcVoice { Register = NpcVoiceRegister.Plain }
            };

            double share = ShareOfSecondGroup(library, profile);
            Assert.GreaterOrEqual(share, 0.35, "any-voice share " + share + " (excluded would be 0)");
            Assert.LessOrEqual(share, 0.45, "any-voice share " + share + " (a bonus would be 0.5)");
        }

        [Test]
        public void HeavierLinesArePickedMoreOften()
        {
            DialogueLineLibrary library = BuildLibrary(5, "plain", "[]", 1, 5, "plain", "[]", 3);
            var profile = new NpcProfile
            {
                Key = NpcKey.Person(7),
                Traits = new string[0],
                Voice = new NpcVoice { Register = NpcVoiceRegister.Plain }
            };

            // weight 3 against weight 1 predicts 15 / (5 + 15) = 0.75.
            double share = ShareOfSecondGroup(library, profile);
            Assert.GreaterOrEqual(share, 0.71, "weighted share " + share);
            Assert.LessOrEqual(share, 0.79, "weighted share " + share);
        }

        [Test]
        public void TenThousandWeightedPicksAllocateNothing()
        {
            DialogueLineLibrary library = BuildLibrary(10, "plain", "[]", 1, 10, "plain", "[\"loyal\"]", 1);
            var selector = new DialogueLineSelector(library);
            var profile = new NpcProfile
            {
                Key = NpcKey.Person(7),
                Traits = new[] { "loyal" },
                Voice = new NpcVoice { Register = NpcVoiceRegister.Plain }
            };
            var state = new NpcSocialState();
            var tokens = new DialogueTokenValues();

            for (int i = 0; i < 1000; i++)
            {
                state.TimesTalked = i;
                selector.Pick(profile.Key, SocialOptionId.Follow, LineOutcome.Accept, state, profile, tokens);
            }

            long before = System.GC.GetAllocatedBytesForCurrentThread();
            int picked = 0;
            for (int i = 0; i < Picks; i++)
            {
                state.TimesTalked = i;
                if (selector.Pick(profile.Key, SocialOptionId.Follow, LineOutcome.Accept, state, profile, tokens) != null)
                {
                    picked++;
                }
            }

            long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(Picks, picked, "every weighted pick should find a line");
            Assert.AreEqual(0L, allocated, "weighted line picks allocated " + allocated + " bytes");
        }

        /// <summary>Picks `Picks` times over distinct keys and talk counts; returns the second group's share.</summary>
        private static double ShareOfSecondGroup(DialogueLineLibrary library, NpcProfile profile)
        {
            var state = new NpcSocialState();
            var tokens = new DialogueTokenValues();
            int second = 0;
            for (int i = 0; i < Picks; i++)
            {
                // A fresh selector per pick empties the last-3 ring, so this measures the score bias alone.
                var selector = new DialogueLineSelector(library);
                profile.Key = NpcKey.Person(1000 + i);
                state.TimesTalked = i;
                DialogueLine line = selector.Pick(profile.Key, SocialOptionId.Follow, LineOutcome.Accept, state, profile, tokens);
                Assert.IsNotNull(line, "no line chosen on pick " + i);
                if (IsSecondGroup(line))
                {
                    second++;
                }
            }

            return (double)second / Picks;
        }

        /// <summary>Non-marker properties are identical across groups, so the corpus id is the group tag ("w.a0" / "w.b0").</summary>
        private static bool IsSecondGroup(DialogueLine line)
        {
            return line.Id.Length > 2 && line.Id[2] == 'b';
        }

        /// <summary>Two same-cell groups whose members differ only in traits, voice and weight.</summary>
        private static DialogueLineLibrary BuildLibrary(
            int firstCount,
            string firstVoice,
            string firstTraits,
            int firstWeight,
            int secondCount,
            string secondVoice,
            string secondTraits,
            int secondWeight)
        {
            var text = new StringBuilder("[");
            bool first = true;
            AppendGroup(text, ref first, "a", firstCount, firstVoice, firstTraits, firstWeight);
            AppendGroup(text, ref first, "b", secondCount, secondVoice, secondTraits, secondWeight);
            text.Append(']');
            return DialogueLineLibrary.Parse(text.ToString());
        }

        private static void AppendGroup(
            StringBuilder text,
            ref bool first,
            string group,
            int count,
            string voice,
            string traits,
            int weight)
        {
            for (int i = 0; i < count; i++)
            {
                if (!first)
                {
                    text.Append(',');
                }

                first = false;
                text.Append("{\"id\":\"w.").Append(group).Append(i)
                    .Append("\",\"option\":\"follow\",\"outcome\":\"accept\",\"text\":\"Line ")
                    .Append(group).Append(i)
                    .Append(".\",\"traitsAny\":").Append(traits)
                    .Append(",\"voice\":\"").Append(voice)
                    .Append("\",\"tone\":[],\"weight\":").Append(weight).Append('}');
            }
        }
    }
}
