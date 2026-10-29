// Pure occlusion rules: which physics hits block sight, and how each distinct hit multiplies heard sound.
using NUnit.Framework;
using Zombera.AI.Perception;
using Zombera.Perception;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class PerceptionOcclusionRulesTests
    {
        private static PerceptionTuning Tuning => PerceptionTuning.CreateDefault();

        [Test]
        public void EmptyHitListSeesStraightThrough()
        {
            Assert.That(PerceptionOcclusionRules.SightTransmission(new PerceptionBlockerKind[0], 0, Tuning),
                Is.EqualTo(1f));
        }

        [Test]
        public void SolidBlocksSight()
        {
            var blockers = new[] { PerceptionBlockerKind.Solid };

            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, 1, Tuning), Is.EqualTo(0f));
        }

        [Test]
        public void ClosedDoorBlocksSight()
        {
            var blockers = new[] { PerceptionBlockerKind.DoorClosed };

            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, 1, Tuning), Is.EqualTo(0f));
        }

        [Test]
        public void UnitsAndOpenDoorsAreTransparentToSight()
        {
            var blockers = new[]
            {
                PerceptionBlockerKind.Unit,
                PerceptionBlockerKind.DoorOpen,
                PerceptionBlockerKind.Unit
            };

            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, 3, Tuning), Is.EqualTo(1f));
        }

        [Test]
        public void OneSolidAmongTransparentHitsStillBlocks()
        {
            var blockers = new[]
            {
                PerceptionBlockerKind.Unit,
                PerceptionBlockerKind.DoorOpen,
                PerceptionBlockerKind.Solid
            };

            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, 3, Tuning), Is.EqualTo(0f));
        }

        [Test]
        public void SoundMultipliesOneFactorPerDistinctWall()
        {
            var oneWall = new[] { PerceptionBlockerKind.Solid };
            var twoWalls = new[] { PerceptionBlockerKind.Solid, PerceptionBlockerKind.Solid };

            Assert.That(PerceptionOcclusionRules.SoundTransmission(oneWall, 1, Tuning),
                Is.EqualTo(Tuning.WallSoundTransmission).Within(0.0001f));
            Assert.That(PerceptionOcclusionRules.SoundTransmission(twoWalls, 2, Tuning),
                Is.EqualTo(Tuning.WallSoundTransmission * Tuning.WallSoundTransmission).Within(0.0001f));
        }

        [Test]
        public void ClosedDoorUsesItsOwnSoundFactor()
        {
            var blockers = new[] { PerceptionBlockerKind.DoorClosed };

            Assert.That(PerceptionOcclusionRules.SoundTransmission(blockers, 1, Tuning),
                Is.EqualTo(Tuning.ClosedDoorSoundTransmission).Within(0.0001f));
        }

        [Test]
        public void UnitsAndOpenDoorsDoNotAttenuateSound()
        {
            var blockers = new[]
            {
                PerceptionBlockerKind.Unit,
                PerceptionBlockerKind.DoorOpen
            };

            Assert.That(PerceptionOcclusionRules.SoundTransmission(blockers, 2, Tuning), Is.EqualTo(1f));
        }

        [Test]
        public void CountOutsideTheArrayOnlyReadsTheWrittenRange()
        {
            var blockers = new[] { PerceptionBlockerKind.Solid, PerceptionBlockerKind.Solid };

            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, 0, Tuning), Is.EqualTo(1f));
            Assert.That(PerceptionOcclusionRules.SoundTransmission(blockers, 1, Tuning),
                Is.EqualTo(Tuning.WallSoundTransmission).Within(0.0001f));
            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, 99, Tuning), Is.EqualTo(0f));
        }

        [Test]
        public void NullBlockerArrayIsOpen()
        {
            Assert.That(PerceptionOcclusionRules.SightTransmission(null, 3, Tuning), Is.EqualTo(1f));
            Assert.That(PerceptionOcclusionRules.SoundTransmission(null, 3, Tuning), Is.EqualTo(1f));
        }

        [Test]
        public void OccluderUsesItsOwnSightAndSoundFactors()
        {
            var blockers = new[] { PerceptionBlockerKind.Occluder };
            var factors = new[] { 0.8f };

            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, factors, 1, Tuning),
                Is.EqualTo(0.8f).Within(0.0001f));
            Assert.That(PerceptionOcclusionRules.SoundTransmission(blockers, factors, 1, Tuning),
                Is.EqualTo(0.8f).Within(0.0001f));
        }

        [Test]
        public void OpenOccluderPassesFully()
        {
            var blockers = new[] { PerceptionBlockerKind.Occluder, PerceptionBlockerKind.DoorOpen };
            var factors = new[] { 1f, 1f };

            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, factors, 2, Tuning), Is.EqualTo(1f));
            Assert.That(PerceptionOcclusionRules.SoundTransmission(blockers, factors, 2, Tuning), Is.EqualTo(1f));
        }

        [Test]
        public void OneSolidStillBlocksSightThroughAnOccluder()
        {
            var blockers = new[] { PerceptionBlockerKind.Occluder, PerceptionBlockerKind.Solid };
            var factors = new[] { 0.8f, 1f };

            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, factors, 2, Tuning), Is.EqualTo(0f));
        }

        [Test]
        public void OccluderWithoutAFactorIsOpaque()
        {
            var blockers = new[] { PerceptionBlockerKind.Occluder };

            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, null, 1, Tuning), Is.EqualTo(0f));
            Assert.That(PerceptionOcclusionRules.SoundTransmission(blockers, null, 1, Tuning), Is.EqualTo(0f));
        }

        [Test]
        public void OccluderSoundMultipliesWithWalls()
        {
            var blockers = new[] { PerceptionBlockerKind.Occluder, PerceptionBlockerKind.Solid };
            var factors = new[] { 0.5f, 1f };

            Assert.That(PerceptionOcclusionRules.SoundTransmission(blockers, factors, 2, Tuning),
                Is.EqualTo(0.5f * Tuning.WallSoundTransmission).Within(0.0001f));
        }
    }
}
