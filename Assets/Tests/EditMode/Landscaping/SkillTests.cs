// PLAN 4.1 values at eased 0 / 0.661314 / 1 and deterministic precision noise.
using System;
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class SkillTests
    {
        private const float Eased50 = 0.661314f;

        [Test]
        public void SkillEffects_MatchThePlanTable()
        {
            Assert.AreEqual(0.22f, LandscapingSkill.FlattenSigma(0f), 1e-5f);
            Assert.AreEqual(0.0877f, LandscapingSkill.FlattenSigma(Eased50), 1e-4f);
            Assert.AreEqual(0.02f, LandscapingSkill.FlattenSigma(1f), 1e-6f);

            Assert.AreEqual(200f, LandscapingSkill.MaxVolume(0f), 1e-3f);
            Assert.AreEqual(729f, LandscapingSkill.MaxVolume(Eased50), 0.1f);
            Assert.AreEqual(1000f, LandscapingSkill.MaxVolume(1f), 1e-3f);

            Assert.AreEqual(2f, LandscapingSkill.MaxDepth(0f), 1e-5f);
            Assert.AreEqual(4.65f, LandscapingSkill.MaxDepth(Eased50), 0.01f);
            Assert.AreEqual(6f, LandscapingSkill.MaxDepth(1f), 1e-5f);
            Assert.AreEqual(LandscapingSkill.MaxDepth(Eased50), LandscapingSkill.MaxHeight(Eased50), 1e-6f);

            Assert.AreEqual(16f, LandscapingSkill.MaxBrushSide(0f), 1e-5f);
            Assert.AreEqual(47.7f, LandscapingSkill.MaxBrushSide(Eased50), 0.05f);
            Assert.AreEqual(64f, LandscapingSkill.MaxBrushSide(1f), 1e-5f);

            Assert.AreEqual(1f, LandscapingSkill.SpeedMultiplier(0f), 1e-6f);
            Assert.AreEqual(2f, LandscapingSkill.SpeedMultiplier(1f), 1e-6f);
        }

        [Test]
        public void PrecisionOffset_IsDeterministicAndBoundedBySigma()
        {
            float[] easedValues = { 0f, 0.35f, Eased50, 1f };
            for (int e = 0; e < easedValues.Length; e++)
            {
                float eased = easedValues[e];
                float sigma = LandscapingSkill.FlattenSigma(eased);
                for (long job = 1; job <= 5; job++)
                {
                    for (long cell = 100; cell < 110; cell++)
                    {
                        float first = LandscapingSkill.PrecisionOffset(job, cell, eased);
                        float second = LandscapingSkill.PrecisionOffset(job, cell, eased);
                        Assert.AreEqual(first, second, 0f);
                        Assert.LessOrEqual(Math.Abs(first), sigma + 1e-6f);
                    }
                }
            }
        }

        [Test]
        public void SkillIds_AreTheGrandPlanAllocation()
        {
            Assert.AreEqual(22, LandscapingSkill.UnitStatKeyId);
            Assert.AreEqual(16, LandscapingSkill.UnitSkillTypeId);
        }
    }
}
