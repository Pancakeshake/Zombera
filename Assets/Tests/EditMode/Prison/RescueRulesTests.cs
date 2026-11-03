// Scope: daily rescue chance by rank, distance, days held and escapee return.
using NUnit.Framework;

namespace Zombera.Prison.Tests
{
    /// <summary>Rescue chance increases with rank and caps at the tuning ceiling.</summary>
    public sealed class RescueRulesTests
    {
        [Test]
        public void RankMultiplier_IsStrictlyIncreasing()
        {
            var t = new PrisonTuning();
            var rankAndFile = RescueRules.DailyChance(PrisonRank.RankAndFile, 0f, 500f, false, t);
            var lieutenant = RescueRules.DailyChance(PrisonRank.Lieutenant, 0f, 500f, false, t);
            var vice = RescueRules.DailyChance(PrisonRank.Vice, 0f, 500f, false, t);
            var leader = RescueRules.DailyChance(PrisonRank.Leader, 0f, 500f, false, t);

            Assert.That(rankAndFile, Is.LessThan(lieutenant));
            Assert.That(lieutenant, Is.LessThan(vice));
            Assert.That(vice, Is.LessThan(leader));
            Assert.That(rankAndFile, Is.EqualTo(0.03f).Within(1e-6f));
            Assert.That(lieutenant, Is.EqualTo(0.09f).Within(1e-6f));
            Assert.That(vice, Is.EqualTo(0.15f).Within(1e-6f));
            Assert.That(leader, Is.EqualTo(0.3f).Within(1e-6f));
        }

        [Test]
        public void Distance_HalvesAtTwiceTheFullDistance()
        {
            var t = new PrisonTuning();
            var near = RescueRules.DailyChance(PrisonRank.RankAndFile, 0f, 2000f, false, t);
            var far = RescueRules.DailyChance(PrisonRank.RankAndFile, 0f, 4000f, false, t);
            Assert.That(far, Is.EqualTo(near * 0.5f).Within(1e-6f));
        }

        [Test]
        public void DaysFactor_CapsAtTwo()
        {
            var t = new PrisonTuning();
            var atCap = RescueRules.DailyChance(PrisonRank.RankAndFile, 10f, 1000f, false, t);
            var wayPast = RescueRules.DailyChance(PrisonRank.RankAndFile, 5000f, 1000f, false, t);
            Assert.That(atCap, Is.EqualTo(0.06f).Within(1e-6f));
            Assert.That(wayPast, Is.EqualTo(0.06f).Within(1e-6f));
        }

        [Test]
        public void EscapeeReturn_DoublesTheChance()
        {
            var t = new PrisonTuning();
            var normal = RescueRules.DailyChance(PrisonRank.RankAndFile, 0f, 1000f, false, t);
            var returned = RescueRules.DailyChance(PrisonRank.RankAndFile, 0f, 1000f, true, t);
            Assert.That(returned, Is.EqualTo(normal * 2f).Within(1e-6f));
        }

        [Test]
        public void Chance_ClampsAtMaxPerDay()
        {
            var t = new PrisonTuning();
            var chance = RescueRules.DailyChance(PrisonRank.Leader, 100f, 0f, true, t);
            Assert.That(chance, Is.EqualTo(t.RescueMaxPerDay));
        }

        [Test]
        public void RollDaily_UsesTheSuppliedDraw()
        {
            var t = new PrisonTuning();
            Assert.That(RescueRules.RollDaily(PrisonRank.RankAndFile, 0f, 1000f, false, t, new ScriptedRandom(0f)), Is.True);
            Assert.That(RescueRules.RollDaily(PrisonRank.RankAndFile, 0f, 1000f, false, t, new ScriptedRandom(0.99f)), Is.False);
        }

        [Test]
        public void HeldLeader_IsRescuedWithinSevenDaysInNinetyPercentOfTrials()
        {
            const int trials = 2000;
            var t = new PrisonTuning();
            var rescued = 0;

            for (var trial = 0; trial < trials; trial++)
            {
                var rng = new TestRandom((uint)(trial + 1));
                for (var day = 0; day < 7; day++)
                {
                    if (RescueRules.RollDaily(PrisonRank.Leader, day, 1000f, false, t, rng))
                    {
                        rescued++;
                        break;
                    }
                }
            }

            var rate = (double)rescued / trials;
            TestContext.WriteLine("Leader-7-day rescue rate: " + rate.ToString("P4"));
            Assert.That(rate, Is.GreaterThanOrEqualTo(0.9), "Leader-7-day rescue rate: " + rate.ToString("P2"));
        }
    }
}
