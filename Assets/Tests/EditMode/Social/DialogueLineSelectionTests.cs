// Line selection (PLAN 8/10): trust window, traits, no repeat of the last 3, token skip, npcKeys, weight 0.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class DialogueLineSelectionTests
    {
        private DialogueLineLibrary _library;
        private DialogueLineSelector _selector;

        [SetUp]
        public void LoadFixtures()
        {
            _library = SocialTestFixtures.LoadSampleLines();
            _selector = new DialogueLineSelector(_library);
        }

        [Test]
        public void SampleLibraryIndexesCellsByOptionAndOutcome()
        {
            Assert.AreEqual(24, _library.Count);
            Assert.AreEqual(3, _library.CellCount(SocialOptionId.Greet, LineOutcome.Open));
            Assert.AreEqual(2, _library.CellCount(SocialOptionId.Follow, LineOutcome.Accept));
            Assert.AreEqual(0, _library.CellCount(SocialOptionId.Trade, LineOutcome.Accept));
        }

        [Test]
        public void ShippedLinesUseNoLoreWords()
        {
            // Lore guardrail: no narrative-structure words in NPC dialogue (Stage I-V, Sector/District, Squad, Day instead).
            var lore = new System.Text.RegularExpressions.Regex(@"\b(chapter|act|story|stories|campaign)s?\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            DialogueLineLibrary shipped = DialogueLineLibrary.Parse(SocialTestFixtures.ReadDialogueFile("lines.json"));
            Assert.Greater(shipped.Count, 0);
            foreach (DialogueLine line in shipped.Lines)
                Assert.IsFalse(lore.IsMatch(line.Text), line.Id + ": " + line.Text);
        }

        [Test]
        public void TrustWindowExcludesTheHigherTrustLine()
        {
            NpcProfile toby = SocialTestFixtures.ProfileNamed("Toby");
            NpcSocialState state = SocialTestFixtures.StateFor(toby);
            var tokens = new DialogueTokenValues();

            state.Trust = 30;
            state.TimesTalked = 1;
            DialogueLine first = _selector.Pick(toby.Key, SocialOptionId.Follow, LineOutcome.Accept, state, toby, tokens);
            DialogueLine second = _selector.Pick(toby.Key, SocialOptionId.Follow, LineOutcome.Accept, state, toby, tokens);
            Assert.IsNotNull(first);
            Assert.IsNotNull(second);
            Assert.AreNotEqual(first.Id, second.Id, "last-3 ring should force a different line");

            state.Trust = 12;
            DialogueLine low = _selector.Pick(toby.Key, SocialOptionId.Follow, LineOutcome.Accept, state, toby, tokens);
            Assert.AreEqual("dlg.follow.accept.001", low.Id, "only the minTrust 10 line fits at trust 12");

            state.Trust = 5;
            Assert.IsNull(_selector.Pick(toby.Key, SocialOptionId.Follow, LineOutcome.Accept, state, toby, tokens), "no line fits below minTrust 10");
        }

        [Test]
        public void MissingPlaceTokenSkipsTheLineAndFillingItSelectsIt()
        {
            NpcProfile marisol = SocialTestFixtures.ProfileNamed("Marisol");
            NpcSocialState state = SocialTestFixtures.StateFor(marisol);
            state.Trust = 0;

            var withoutPlace = new DialogueTokenValues();
            Assert.IsNull(_selector.Pick(marisol.Key, SocialOptionId.Follow, LineOutcome.Refuse, state, marisol, withoutPlace));

            var withPlace = new DialogueTokenValues { Place = "Rowan Row, Blackspring" };
            DialogueLine line = _selector.Pick(marisol.Key, SocialOptionId.Follow, LineOutcome.Refuse, state, marisol, withPlace);
            Assert.IsNotNull(line);
            Assert.AreEqual("dlg.follow.refuse.002", line.Id);
        }

        [Test]
        public void NonMatchingTraitsAreNeverSelected()
        {
            NpcProfile dale = SocialTestFixtures.ProfileNamed("Dale");
            NpcSocialState state = SocialTestFixtures.StateFor(dale);
            var tokens = new DialogueTokenValues();

            for (int i = 0; i < 12; i++)
            {
                DialogueLine line = _selector.Pick(dale.Key, SocialOptionId.Greet, LineOutcome.Open, state, dale, tokens);
                Assert.IsNotNull(line);
                Assert.AreNotEqual("dlg.greet.open.003", line.Id, "greet.003 requires the quiet trait");
            }
        }

        [Test]
        public void LastThreeLinesAreNeverRepeatedWhenEnoughCandidatesExist()
        {
            DialogueLineLibrary library = DialogueLineLibrary.Parse(InLineCorpus(4, 1));
            var selector = new DialogueLineSelector(library);
            var profile = new NpcProfile { Key = NpcKey.Person(5), Traits = new string[0] };
            var state = new NpcSocialState { TimesTalked = 2 };
            var tokens = new DialogueTokenValues();
            var ids = new HashSet<string>();

            for (int i = 0; i < 4; i++)
            {
                DialogueLine line = selector.Pick(profile.Key, SocialOptionId.Follow, LineOutcome.Accept, state, profile, tokens);
                Assert.IsNotNull(line);
                Assert.IsTrue(ids.Add(line.Id), "line repeated inside the last-3 window: " + line.Id);
            }
        }

        [Test]
        public void WeightZeroIsNeverChosen()
        {
            DialogueLineLibrary library = DialogueLineLibrary.Parse(InLineCorpus(1, 0));
            var selector = new DialogueLineSelector(library);
            var profile = new NpcProfile { Key = NpcKey.Person(5), Traits = new string[0] };
            var state = new NpcSocialState();
            Assert.IsNull(selector.Pick(profile.Key, SocialOptionId.Follow, LineOutcome.Accept, state, profile, new DialogueTokenValues()));
        }

        [Test]
        public void UnknownTokenSkipsTheLine()
        {
            DialogueLineLibrary library = DialogueLineLibrary.Parse(
                "[{\"id\":\"t.unknown\",\"option\":\"follow\",\"outcome\":\"accept\",\"text\":\"A {colour} day.\",\"traitsAny\":[],\"voice\":\"plain\",\"tone\":[]}]");
            var selector = new DialogueLineSelector(library);
            var profile = new NpcProfile { Key = NpcKey.Person(5), Traits = new string[0] };
            var state = new NpcSocialState();
            Assert.IsNull(selector.Pick(profile.Key, SocialOptionId.Follow, LineOutcome.Accept, state, profile, new DialogueTokenValues()));
        }

        [Test]
        public void AuthoredNpcKeysOnlyMatchThatNpc()
        {
            DialogueLineLibrary library = DialogueLineLibrary.Parse(
                "[{\"id\":\"t.authored\",\"option\":\"greet\",\"outcome\":\"open\",\"text\":\"Hello.\",\"traitsAny\":[],\"voice\":\"plain\",\"tone\":[],\"npcKeys\":[\"a:marisol_vance\"]}]");
            var selector = new DialogueLineSelector(library);
            var profile = new NpcProfile { Key = NpcKey.Person(1042), Traits = new string[0] };
            var state = new NpcSocialState();
            var tokens = new DialogueTokenValues();

            Assert.IsNull(selector.Pick(profile.Key, SocialOptionId.Greet, LineOutcome.Open, state, profile, tokens));
            Assert.IsNotNull(selector.Pick(NpcKey.Authored("marisol_vance"), SocialOptionId.Greet, LineOutcome.Open, state, profile, tokens));
        }

        [Test]
        public void FactionMatchedLinesArePreferredOverUntaggedOnes()
        {
            var selector = new DialogueLineSelector(DialogueLineLibrary.Parse(FactionCorpus()));
            var profile = new NpcProfile { Key = NpcKey.Person(5), Traits = new string[0], FactionId = "bandit.raiders" };
            var state = new NpcSocialState();
            for (int i = 0; i < 4; i++)
            {
                state.TimesTalked = i;
                DialogueLine line = selector.Pick(profile.Key, SocialOptionId.Greet, LineOutcome.Open, state, profile, new DialogueTokenValues());
                Assert.AreEqual("f.bandit", line.Id, "a matching faction line must beat the untagged ones");
            }
        }

        [Test]
        public void OtherFactionsFallBackToUntaggedLines()
        {
            var selector = new DialogueLineSelector(DialogueLineLibrary.Parse(FactionCorpus()));
            var state = new NpcSocialState();
            foreach (string faction in new[] { "settlement.ironhaven", null })
            {
                var profile = new NpcProfile { Key = NpcKey.Person(6), Traits = new string[0], FactionId = faction };
                for (int i = 0; i < 4; i++)
                {
                    state.TimesTalked = i;
                    DialogueLine line = selector.Pick(profile.Key, SocialOptionId.Greet, LineOutcome.Open, state, profile, new DialogueTokenValues());
                    StringAssert.StartsWith("f.any", line.Id, "a line tagged for another faction must never be picked");
                }
            }
        }

        [Test]
        public void ShippedLinesCoverPoliceCellsAndGreetGovernmentByFaction()
        {
            DialogueLineLibrary shipped = DialogueLineLibrary.Parse(SocialTestFixtures.ReadDialogueFile("lines.json"));
            for (var option = SocialOptionId.PoliceSurrender; option <= SocialOptionId.PoliceFlee; option++)
            {
                foreach (LineOutcome outcome in new[] { LineOutcome.Accept, LineOutcome.Refuse, LineOutcome.Angry, LineOutcome.Scared, LineOutcome.CritSuccess, LineOutcome.CritFail })
                {
                    Assert.GreaterOrEqual(shipped.CellCount(option, outcome), 12, option + "." + outcome);
                }
            }

            var officer = new NpcProfile { Key = NpcKey.Person(7), Traits = new string[0], FactionId = "government" };
            DialogueLine greet = new DialogueLineSelector(shipped).Pick(officer.Key, SocialOptionId.Greet, LineOutcome.Open, new NpcSocialState(), officer, new DialogueTokenValues());
            CollectionAssert.Contains(greet.FactionsAny, "government");
        }

        private static string FactionCorpus()
        {
            return "[" + FactionLine("f.any1", "") + "," + FactionLine("f.any2", "") + ","
                + FactionLine("f.bandit", ",\"factionsAny\":[\"bandit.raiders\"]") + "]";
        }

        private static string FactionLine(string id, string factions)
        {
            return "{\"id\":\"" + id + "\",\"option\":\"greet\",\"outcome\":\"open\",\"text\":\"Hello there.\","
                + "\"traitsAny\":[],\"voice\":\"plain\",\"tone\":[]" + factions + "}";
        }

        private static string InLineCorpus(int count, int weight)
        {
            var text = new System.Text.StringBuilder("[");
            for (int i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    text.Append(',');
                }

                text.Append("{\"id\":\"t.").Append(i)
                    .Append("\",\"option\":\"follow\",\"outcome\":\"accept\",\"text\":\"Line ").Append(i)
                    .Append(".\",\"traitsAny\":[],\"voice\":\"plain\",\"tone\":[],\"weight\":").Append(weight).Append('}');
            }

            text.Append(']');
            return text.ToString();
        }
    }
}
