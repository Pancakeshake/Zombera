// L2 order validation: refusals and the lattice snap for narrow rect brushes.
using NUnit.Framework;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;

namespace Zombera.Tests.Landscaping
{
    public sealed class OrderValidatorTests
    {
        [Test]
        public void RefusesOceanRingUndersizedOversizedOverVolumeAndAllProtected()
        {
            var world = new FakeTerrainWorld();
            world.Add(1, 1, 0f);
            Assert.AreEqual(LandscapeRefusal.OceanRing,
                            Validate(world, 0, 0, 8f, 8f, 1f, 0f, null).Refusal);
            Assert.AreEqual(LandscapeRefusal.BrushTooSmall,
                            Validate(world, 1, 1, 1.5f, 10f, 1f, 0f, null).Refusal);
            Assert.AreEqual(LandscapeRefusal.BrushTooLarge,
                            Validate(world, 1, 1, 20f, 20f, 1f, 0f, null).Refusal);
            Assert.AreEqual(LandscapeRefusal.VolumeTooLarge,
                            Validate(world, 1, 1, 16f, 16f, 1f, 0f,
                                     new FakeProtectionSource { Blend = 0f }).Refusal);
            var protection = new FakeProtectionSource { Blend = 1f };
            Assert.AreEqual(LandscapeRefusal.AllProtected,
                            Validate(world, 1, 1, 8f, 8f, 1f, 0f, protection).Refusal);
        }

        [Test]
        public void NarrowTrench_SnapsAndCommitsAtLeastNinetyPercentAtTenOffsets()
        {
            float pitch = LandscapeConstants.SamplePitch;
            for (int i = 0; i < 10; i++)
            {
                var world = new FakeTerrainWorld();
                world.Add(1, 1, 0f);
                var harness = new LandscapeTestHarness(world);
                harness.Tools.Set(1, new ToolInfo(true, 1, false, 0, 1));
                harness.Tools.Set(2, new ToolInfo(true, 1, false, 0, 1));
                float offset = i * pitch / 10f;
                var order = new LandscapeOrder(1, 1, LandscapeOp.Lower,
                                               BrushShape.Rect(1500f + offset, 1500f, 2f, 40f, 0f, 0.5f),
                                               OpParams.Lower(1.5f));
                LandscapeValidation validation = LandscapeOrderValidator.Validate(
                    order, world, new FakeProtectionSource { Blend = 0f }, 1f);
                Assert.IsTrue(validation.Accepted, "offset " + i);
                float lineX = WorldSampleGrid.MetresFromSample(
                    WorldSampleGrid.NearestSampleFromMetres(1500f + offset));
                Assert.AreEqual(lineX, validation.Brush.CentreX, 0.0001f, "snap " + i);

                var snapped = new LandscapeOrder(1, 1, order.Op, validation.Brush, order.Params);
                RunTrench(harness, snapped);
                Assert.IsTrue(harness.Board.RunToCompletion(out string reason), reason);
                Assert.GreaterOrEqual(world.CutVolume(), 108f, "offset " + i);
            }
        }

        private static void RunTrench(LandscapeTestHarness harness, LandscapeOrder order)
        {
            harness.StartJob(order, 1f, new long[] { 1, 2 });
        }

        private static LandscapeValidation Validate(FakeTerrainWorld world, int tileX, int tileZ,
                                                    float width, float height, float amount, float eased,
                                                    IProtectionSource protection)
        {
            var order = new LandscapeOrder(tileX, tileZ, LandscapeOp.Lower,
                                           BrushShape.Rect(1500f, 1500f, width, height, 0f, 0.5f),
                                           OpParams.Lower(amount));
            return LandscapeOrderValidator.Validate(order, world, protection, eased);
        }
    }

    public sealed class TimingSanityTests
    {
        [Test]
        public void TenByTenTwoMetrePit_IsSixThousandGameMinutesAtSkillZeroShovel()
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 0f);
            var order = new LandscapeOrder(0, 0, LandscapeOp.Lower,
                                           BrushShape.Rect(500f, 500f, 10f, 10f, 0f, 0.5f),
                                           OpParams.Lower(2f));
            LandscapeJob job = LandscapeJob.Create(1, order, LandscapeLimits.FromEased(0f), world);
            Assert.AreEqual(6000f, job.WorkAmountGameMinutes, 0.01f);
            Assert.AreEqual(6000f, WorkRates.WorkAmountGameMinutes(200f, 0f, LandscapeOp.Lower, 0f), 0.01f);
        }
    }
}
