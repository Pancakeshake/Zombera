using NUnit.Framework;
using Zombera.Characters.Animation.HandPose;

namespace Zombera.HandPoseTests
{
    public sealed class HandPoseRulesTests
    {
        [Test]
        public void Dead_ZeroesBothHandsEvenWithHeldWeaponAndOverride()
        {
            var result = Resolve(Input(
                HeldKind.Pistol, drawn: true, dead: true,
                overrideLeft: HandPoseId.Fist, overrideRight: HandPoseId.Fist));
            AssertPose(result, HandPoseId.None, HandPoseId.None, 0f, 0f);
        }

        [Test]
        public void DrawnBow_ZeroesBothHandsEvenWithOverride()
        {
            var result = Resolve(Input(
                HeldKind.Bow, drawn: true,
                overrideLeft: HandPoseId.Grip, overrideRight: HandPoseId.Grip));
            AssertPose(result, HandPoseId.None, HandPoseId.None, 0f, 0f);
        }

        [Test]
        public void Override_BeatsHeldAndClipYield()
        {
            var result = Resolve(Input(
                HeldKind.Pistol, drawn: true, leftClipAnimates: true, rightClipAnimates: true,
                overrideLeft: HandPoseId.Fist, overrideRight: HandPoseId.Open));
            AssertPose(result, HandPoseId.Fist, HandPoseId.Open, 1f, 1f);
        }

        [Test]
        public void Override_WeightIsClamped()
        {
            var high = Resolve(Input(overrideLeft: HandPoseId.Point, overrideWeight: 4f));
            var low = Resolve(Input(overrideLeft: HandPoseId.Point, overrideWeight: -2f));
            AssertPose(high, HandPoseId.Point, HandPoseId.Relaxed, 1f, 1f);
            AssertPose(low, HandPoseId.Point, HandPoseId.Relaxed, 0f, 1f);
        }

        [Test]
        public void Override_OneHandLeavesTheOtherOnItsHeldRule()
        {
            var result = Resolve(Input(
                HeldKind.Rifle, drawn: true, overrideLeft: HandPoseId.Fist));
            AssertPose(result, HandPoseId.Fist, HandPoseId.TriggerGrip, 1f, 1f);
        }

        [Test]
        public void PistolDrawn_RightTriggerLeftRelaxed()
        {
            var result = Resolve(Input(HeldKind.Pistol, drawn: true));
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.TriggerGrip, 1f, 1f);
        }

        [Test]
        public void PistolReloading_LeftHandBecomesGrip()
        {
            var result = Resolve(Input(HeldKind.Pistol, drawn: true, reloading: true));
            AssertPose(result, HandPoseId.Grip, HandPoseId.TriggerGrip, 1f, 1f);
        }

        [Test]
        public void RifleDrawn_RightTriggerLeftSupport()
        {
            var result = Resolve(Input(HeldKind.Rifle, drawn: true));
            AssertPose(result, HandPoseId.SupportGrip, HandPoseId.TriggerGrip, 1f, 1f);
        }

        [Test]
        public void RifleReloading_LeftHandBecomesGrip()
        {
            var result = Resolve(Input(HeldKind.Rifle, drawn: true, reloading: true));
            AssertPose(result, HandPoseId.Grip, HandPoseId.TriggerGrip, 1f, 1f);
        }

        [Test]
        public void MeleeOneHanded_RightGripLeftRelaxed()
        {
            var result = Resolve(Input(HeldKind.Melee1H, drawn: true));
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.Grip, 1f, 1f);
        }

        [Test]
        public void MeleeTwoHanded_BothGrip()
        {
            var result = Resolve(Input(HeldKind.Melee2H, drawn: true));
            AssertPose(result, HandPoseId.Grip, HandPoseId.Grip, 1f, 1f);
        }

        [Test]
        public void Tool_RightGripLeftRelaxed()
        {
            var result = Resolve(Input(HeldKind.Tool, drawn: true));
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.Grip, 1f, 1f);
        }

        [Test]
        public void HolsteredWeapon_HoldsNothingAndBothHandsRelax()
        {
            var result = Resolve(Input(HeldKind.Pistol));
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.Relaxed, 1f, 1f);
        }

        [Test]
        public void HolsteredBow_IsFreeAndRelaxes()
        {
            var result = Resolve(Input(HeldKind.Bow));
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.Relaxed, 1f, 1f);
        }

        [Test]
        public void RidingWithoutDrawnWeapon_BothHandsHoldReins()
        {
            var result = Resolve(Input(riding: true));
            AssertPose(result, HandPoseId.Reins, HandPoseId.Reins, 1f, 1f);
        }

        [Test]
        public void RidingWithDrawnOneHandedWeapon_FreeHandLeavesReins()
        {
            var result = Resolve(Input(HeldKind.Melee1H, drawn: true, riding: true));
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.Grip, 1f, 1f);
        }

        [Test]
        public void RidingWithDrawnPistol_UsesTheGripRulesNotReins()
        {
            var result = Resolve(Input(HeldKind.Pistol, drawn: true, riding: true));
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.TriggerGrip, 1f, 1f);
        }

        [Test]
        public void FistStance_FreeHandsBecomeFists()
        {
            var result = Resolve(Input(fistStance: true));
            AssertPose(result, HandPoseId.Fist, HandPoseId.Fist, 1f, 1f);
        }

        [Test]
        public void FistStance_LosesToHeldGripOnTheHoldingHand()
        {
            var result = Resolve(Input(HeldKind.Melee1H, drawn: true, fistStance: true));
            AssertPose(result, HandPoseId.Fist, HandPoseId.Grip, 1f, 1f);
        }

        [Test]
        public void FistStance_LosesToClipYield()
        {
            var result = Resolve(Input(fistStance: true, leftClipAnimates: true));
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.Fist, 0f, 1f);
        }

        [Test]
        public void RidingWithoutDrawnWeapon_ReinsBeatsFistStance()
        {
            var result = Resolve(Input(riding: true, fistStance: true));
            AssertPose(result, HandPoseId.Reins, HandPoseId.Reins, 1f, 1f);
        }

        [Test]
        public void HeavyCarry_OpensFreeHands()
        {
            var result = Resolve(Input(heavyCarry: true));
            AssertPose(result, HandPoseId.Open, HandPoseId.Open, 1f, 1f);
        }

        [Test]
        public void LeftClipAnimation_YieldsOnlyTheLeftHand()
        {
            var result = Resolve(Input(leftClipAnimates: true));
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.Relaxed, 0f, 1f);
        }

        [Test]
        public void RightClipAnimation_YieldsOnlyTheRightHand()
        {
            var result = Resolve(Input(rightClipAnimates: true));
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.Relaxed, 1f, 0f);
        }

        [Test]
        public void HeldWeapon_BeatsBothClipYields()
        {
            var result = Resolve(Input(
                HeldKind.Pistol, drawn: true, leftClipAnimates: true, rightClipAnimates: true));
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.TriggerGrip, 1f, 1f);
        }

        [Test]
        public void Riding_BeatsHeavyCarryForAFreeHand()
        {
            var result = Resolve(Input(riding: true, heavyCarry: true));
            AssertPose(result, HandPoseId.Reins, HandPoseId.Reins, 1f, 1f);
        }

        [Test]
        public void NoState_NothingHeld_RelaxesBoth()
        {
            var result = Resolve(Input());
            AssertPose(result, HandPoseId.Relaxed, HandPoseId.Relaxed, 1f, 1f);
        }

        [Test]
        public void TalkClip_RequiresSamplesBodyRangeAndFingerRange()
        {
            Assert.IsTrue(HandPoseClipRule.TalkPasses(21, 0.540f, 1.878f));
            Assert.IsFalse(HandPoseClipRule.TalkPasses(0, 0.540f, 1.878f));
            Assert.IsFalse(HandPoseClipRule.TalkPasses(21, 0.010f, 1.878f));
            Assert.IsFalse(HandPoseClipRule.TalkPasses(21, 0.540f, 0.010f));
        }

        [Test]
        public void RifleAim_AcceptsAnExtendedTriggerFingerWhenTheSupportHandCurls()
        {
            // Measured live: right -0.128 (extended), left -0.576 (support grip), relaxed -0.150.
            Assert.IsTrue(HandPoseClipRule.RifleAimPasses(true, 21, 0.019f, -0.576f, -0.150f));
        }

        [Test]
        public void RifleAim_RequiresHumanMotion()
        {
            Assert.IsFalse(HandPoseClipRule.RifleAimPasses(false, 21, 0.019f, -0.576f, -0.150f));
        }

        [Test]
        public void RifleAim_RequiresSamplesAndBodyMovement()
        {
            Assert.IsFalse(HandPoseClipRule.RifleAimPasses(true, 0, 0.019f, -0.576f, -0.150f));
            Assert.IsFalse(HandPoseClipRule.RifleAimPasses(true, 21, 0.005f, -0.576f, -0.150f));
            Assert.IsFalse(HandPoseClipRule.RifleAimPasses(true, 21, 0.001f, -0.576f, -0.150f));
        }

        [Test]
        public void RifleAim_RequiresTheLeftSupportIndexToCurl()
        {
            Assert.IsFalse(HandPoseClipRule.RifleAimPasses(true, 21, 0.019f, -0.150f, -0.150f));
            Assert.IsFalse(HandPoseClipRule.RifleAimPasses(true, 21, 0.019f, -0.100f, -0.150f));
        }

        private static HandPoseResult Resolve(in HandPoseInput input)
        {
            return HandPoseRules.Resolve(in input);
        }

        private static HandPoseInput Input(
            HeldKind heldKind = HeldKind.None,
            bool drawn = false,
            bool reloading = false,
            bool riding = false,
            bool heavyCarry = false,
            bool dead = false,
            bool leftClipAnimates = false,
            bool rightClipAnimates = false,
            bool fistStance = false,
            HandPoseId overrideLeft = HandPoseId.None,
            HandPoseId overrideRight = HandPoseId.None,
            float overrideWeight = 1f)
        {
            return new HandPoseInput(
                heldKind, drawn, reloading, riding, heavyCarry, dead, leftClipAnimates,
                rightClipAnimates, fistStance, overrideLeft, overrideRight, overrideWeight);
        }

        private static void AssertPose(
            in HandPoseResult result,
            HandPoseId left,
            HandPoseId right,
            float leftWeight,
            float rightWeight)
        {
            Assert.AreEqual(left, result.Left);
            Assert.AreEqual(right, result.Right);
            Assert.AreEqual(leftWeight, result.LeftWeight, 1e-6);
            Assert.AreEqual(rightWeight, result.RightWeight, 1e-6);
        }
    }
}
