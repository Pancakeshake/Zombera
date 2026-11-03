using NUnit.Framework;
using Zombera.Editor.Animation;

namespace Zombera.HandPoseTests
{
    public sealed class HandPoseCurlCheckTests
    {
        private const float BaseAngle = 46.329f;
        private const float BaseMuscle = -0.200f;

        [Test]
        public void PistolLeft_WithoutGraspYield_Fails()
        {
            // Measured without the weapons-guns guard: exactly the cached Relaxed sample.
            Assert.IsFalse(HandPoseCurlCheck.IsAboveRelaxed(46.329f, BaseAngle, -0.200f, BaseMuscle));
        }

        [Test]
        public void SledgeLeftGrip_Passes()
        {
            // Layer Grip on the left hand with no grasp (probe step 6).
            Assert.IsTrue(HandPoseCurlCheck.IsAboveRelaxed(68.377f, BaseAngle, -0.703f, BaseMuscle));
        }

        [Test]
        public void ShotgunGraspWeightOne_Passes()
        {
            // Real grasp at weight 1 (probe step 3).
            Assert.IsTrue(HandPoseCurlCheck.IsAboveRelaxed(123.753f, BaseAngle, -1.498f, BaseMuscle));
        }

        [Test]
        public void DeltasJustBelowThreshold_Fail()
        {
            Assert.IsFalse(HandPoseCurlCheck.IsAboveRelaxed(
                BaseAngle + 4.9f, BaseAngle, BaseMuscle - 0.049f, BaseMuscle));
        }

        [Test]
        public void DeltasAtThreshold_Pass()
        {
            Assert.IsTrue(HandPoseCurlCheck.IsAboveRelaxed(
                BaseAngle + 5f, BaseAngle, BaseMuscle - 0.05f, BaseMuscle));
        }

        [Test]
        public void HighCurlButMuscleUnchanged_Fails()
        {
            // Both deltas are required; a big angle jump alone must not pass.
            Assert.IsFalse(HandPoseCurlCheck.IsAboveRelaxed(
                BaseAngle + 50f, BaseAngle, BaseMuscle, BaseMuscle));
        }
    }
}
