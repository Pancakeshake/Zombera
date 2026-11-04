// Reproduces rows of artifacts/landscaping/job-time-table.md within 0.01 game-h.
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class JobTimeTests
    {
        [Test]
        public void Pit_OneShovelSkillZero_IsOneHundredGameHours()
        {
            Assert.AreEqual(100f, Estimate(200f, 0f, LandscapeOp.Lower, 0f, Crew(1, 0f, 1)), 0.01f);
        }

        [Test]
        public void Pit_FourShovelsSkillFifty_IsFifteenPointZeroFiveGameHours()
        {
            Assert.AreEqual(15.05f, Estimate(200f, 0f, LandscapeOp.Lower, 0f, Crew(4, 0.661314f, 1)), 0.01f);
        }

        [Test]
        public void Pit_FourSteelShovelsSkillHundred_IsNinePointSixTwoGameHours()
        {
            Assert.AreEqual(9.62f, Estimate(200f, 0f, LandscapeOp.Lower, 0f, Crew(4, 1f, 2)), 0.01f);
        }

        [Test]
        public void Trench_OneShovel_IsThirtyGameHours()
        {
            Assert.AreEqual(30f, Estimate(60f, 0f, LandscapeOp.Lower, 0f, Crew(1, 0f, 1)), 0.01f);
        }

        [Test]
        public void Pad_NineCutNineFill_IsSevenPointFiveGameHours()
        {
            Assert.AreEqual(7.5f, Estimate(9f, 9f, LandscapeOp.Flatten, 0f, Crew(1, 0f, 1)), 0.01f);
        }

        [Test]
        public void StormPit_OneShovelRainOne_IsOneHundredTwentyFiveGameHours()
        {
            Assert.AreEqual(125f, Estimate(200f, 0f, LandscapeOp.Lower, 0f, Crew(1, 0f, 1), 1f), 0.01f);
            Assert.AreEqual(104.1667f, WorkRates.RealMinutesForGameHours(125f), 0.01f);
        }

        [Test]
        public void StoneDig_UsesTheNinetyMinuteRate()
        {
            float work = WorkRates.WorkAmountGameMinutes(16f, 0f, LandscapeOp.Lower, 1f);
            Assert.AreEqual(1440f, work, 0.01f);
        }

        private static float Estimate(float cut, float fill, LandscapeOp op, float stone,
                                      CrewMember[] crew, float rain = 0f)
        {
            float work = WorkRates.WorkAmountGameMinutes(cut, fill, op, stone);
            return WorkRates.WallGameHours(work, crew, rain);
        }

        private static CrewMember[] Crew(int count, float eased, int tier)
        {
            var crew = new CrewMember[count];
            float tool = WorkRates.ToolMultiplier(tier);
            for (int i = 0; i < count; i++)
            {
                crew[i] = new CrewMember(eased, tool);
            }

            return crew;
        }
    }
}
