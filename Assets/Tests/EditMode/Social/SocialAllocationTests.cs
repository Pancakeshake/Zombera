// Zero-allocation guarantees (PLAN 8/10): 10,000 picks and 10,000 resolves against the real sample corpus.
using System;
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class SocialAllocationTests
    {
        private DialogueLineSelector _selector;
        private SocialOptionDefinition _option;
        private NpcProfile _profile;
        private NpcSocialState _state;
        private SocialCheckContext _context;
        private DialogueTokenValues _tokens;

        [SetUp]
        public void LoadFixtures()
        {
            DialogueLineLibrary library = SocialTestFixtures.LoadSampleLines();
            _selector = new DialogueLineSelector(library);
            _profile = SocialTestFixtures.ProfileNamed("Toby");
            _state = SocialTestFixtures.StateFor(_profile);
            _state.Trust = 44;
            _state.TimesTalked = 3;
            _option = SocialTestFixtures.LoadOptions().Get(SocialOptionId.Follow);
            _context = SocialCheckContext.Create(_profile, _state, 3).WithTalkerSkills(30, 25, 20, 1);
            _tokens = new DialogueTokenValues
            {
                Name = "Player",
                Npc = _profile.FirstName,
                Place = _profile.HomePlace,
                Item = "a knife",
                HasAmount = true,
                Amount = 9
            };
        }

        [Test]
        public void TenThousandLinePicksAllocateNothing()
        {
            for (int i = 0; i < 1000; i++)
            {
                _selector.Pick(_profile.Key, SocialOptionId.Follow, LineOutcome.Accept, _state, _profile, _tokens);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            int nonNull = 0;
            for (int i = 0; i < 10000; i++)
            {
                DialogueLine line = _selector.Pick(_profile.Key, SocialOptionId.Follow, LineOutcome.Accept, _state, _profile, _tokens);
                if (line != null)
                {
                    nonNull++;
                }
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(10000, nonNull, "every pick should find a line");
            Assert.AreEqual(0L, allocated, "line picks allocated " + allocated + " bytes");
        }

        [Test]
        public void TenThousandResolvesAllocateNothing()
        {
            var random = new FixedSocialRandom(0.42f);
            for (int i = 0; i < 1000; i++)
            {
                SocialCheckModel.Resolve(_context, _option, random);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            SocialOutcome outcome = SocialOutcome.Success;
            for (int i = 0; i < 10000; i++)
            {
                outcome = SocialCheckModel.Resolve(_context, _option, random).Outcome;
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(SocialOutcome.Success, outcome);
            Assert.AreEqual(0L, allocated, "check resolves allocated " + allocated + " bytes");
        }
    }
}
