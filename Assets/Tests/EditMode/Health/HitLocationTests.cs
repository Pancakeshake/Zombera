// Hit-location tables, point rule, explosive shares and swing spread.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class HitLocationTests
    {
        [Test]
        public void FromPoint_HeadTorsoAndArmsFollowHeightAndLateral()
        {
            uint rng = 7u;
            Assert.IsTrue(HitLocationRules.FromPoint(0.86f, 0f, ref rng) == BodyPart.Head);
            Assert.IsTrue(HitLocationRules.FromPoint(0.99f, 0.9f, ref rng) == BodyPart.Head);
            Assert.IsTrue(HitLocationRules.FromPoint(0.85f, 0f, ref rng) == BodyPart.Torso);
            Assert.IsTrue(HitLocationRules.FromPoint(0.60f, 0.56f, ref rng) == BodyPart.RightArm);
            Assert.IsTrue(HitLocationRules.FromPoint(0.60f, -0.56f, ref rng) == BodyPart.LeftArm);
            Assert.IsTrue(HitLocationRules.FromPoint(0.60f, 0.55f, ref rng) == BodyPart.Torso);
        }

        [Test]
        public void FromPoint_LegsUseSideThenSeededFallback()
        {
            uint rng = 7u;
            Assert.IsTrue(HitLocationRules.FromPoint(0.30f, 0.16f, ref rng) == BodyPart.RightLeg);
            Assert.IsTrue(HitLocationRules.FromPoint(0.30f, -0.16f, ref rng) == BodyPart.LeftLeg);
            BodyPart centred = HitLocationRules.FromPoint(0.30f, 0.15f, ref rng);
            Assert.IsTrue(centred == BodyPart.LeftLeg || centred == BodyPart.RightLeg);

            uint leftSeed = TestHelp.SeedWithFirstRollBelow(0.5f);
            Assert.IsTrue(HitLocationRules.FromPoint(0.20f, 0f, ref leftSeed) == BodyPart.LeftLeg);
            uint rightSeed = TestHelp.SeedWithFirstRollAbove(0.5f);
            Assert.IsTrue(HitLocationRules.FromPoint(0.20f, 0f, ref rightSeed) == BodyPart.RightLeg);
        }

        [Test]
        public void ExplosiveShare_IsFortyTorsoAndTwelveElsewhere()
        {
            Assert.AreEqual(0.40f, HitLocationRules.ExplosiveShare(BodyPart.Torso), TestHelp.Tol);
            Assert.AreEqual(0.12f, HitLocationRules.ExplosiveShare(BodyPart.Head), TestHelp.Tol);
            Assert.AreEqual(0.12f, HitLocationRules.ExplosiveShare(BodyPart.LeftArm), TestHelp.Tol);
            Assert.AreEqual(0.12f, HitLocationRules.ExplosiveShare(BodyPart.RightLeg), TestHelp.Tol);
            Assert.AreEqual(0.12f, HitLocationRules.ExplosiveShare(BodyPart.None), TestHelp.Tol);
        }

        [Test]
        public void FromSwing_EachStyleMatchesItsSpreadWithinThreePoints()
        {
            CheckSpread(HitStyle.Overhead, 25f, 45f, 30f, 0f);
            CheckSpread(HitStyle.Horizontal, 10f, 45f, 35f, 10f);
            CheckSpread(HitStyle.Thrust, 10f, 60f, 15f, 15f);
            CheckSpread(HitStyle.LowSweep, 0f, 20f, 10f, 70f);
            CheckSpread(HitStyle.ZombieSwipe, 10f, 40f, 35f, 15f);
            CheckSpread(HitStyle.ZombieBite, 10f, 40f, 50f, 0f);
            CheckSpread(HitStyle.AnimalBite, 0f, 20f, 30f, 50f);
            CheckSpread(HitStyle.Downed, 25f, 55f, 10f, 10f);
        }

        [Test]
        public void FromSwing_SkillAimsHeadAndTorso()
        {
            int head = 0;
            int torso = 0;
            int arm = 0;
            for (int i = 0; i < 10000; i++)
            {
                uint seed = (uint)(i * 2246822519u + 3266489917u + 991u);
                BodyPart part = HitLocationRules.FromSwing(HitStyle.Overhead, 1f, ref seed);
                int group = TestHelp.GroupOf(part);
                if (group == 0) head++;
                else if (group == 1) torso++;
                else if (group == 2) arm++;
            }
            Assert.AreEqual(27.78f, head / 100f, 3f);
            Assert.AreEqual(50f, torso / 100f, 3f);
            Assert.AreEqual(22.22f, arm / 100f, 3f);
        }

        [Test]
        public void FromSwing_SkillDoesNotAimFixedStyles()
        {
            AssertStyleIgnoresSkill(HitStyle.Downed);
            AssertStyleIgnoresSkill(HitStyle.ZombieSwipe);
            AssertStyleIgnoresSkill(HitStyle.ZombieBite);
            AssertStyleIgnoresSkill(HitStyle.AnimalBite);
        }

        private static void AssertStyleIgnoresSkill(HitStyle style)
        {
            for (uint i = 1u; i < 100u; i++)
            {
                uint unskilled = i;
                uint skilled = i;
                BodyPart a = HitLocationRules.FromSwing(style, 0f, ref unskilled);
                BodyPart b = HitLocationRules.FromSwing(style, 1f, ref skilled);
                Assert.IsTrue(a == b);
            }
        }

        private static void CheckSpread(HitStyle style, float expectHead, float expectTorso,
            float expectArms, float expectLegs)
        {
            int head = 0;
            int torso = 0;
            int arms = 0;
            int legs = 0;
            for (int i = 0; i < 10000; i++)
            {
                uint seed = (uint)(i * 2246822519u + 3266489917u + (uint)style * 7919u);
                BodyPart part = HitLocationRules.FromSwing(style, 0f, ref seed);
                int group = TestHelp.GroupOf(part);
                if (group == 0) head++;
                else if (group == 1) torso++;
                else if (group == 2) arms++;
                else legs++;
            }
            Assert.AreEqual(expectHead, head / 100f, 3f);
            Assert.AreEqual(expectTorso, torso / 100f, 3f);
            Assert.AreEqual(expectArms, arms / 100f, 3f);
            Assert.AreEqual(expectLegs, legs / 100f, 3f);
        }
    }
}
