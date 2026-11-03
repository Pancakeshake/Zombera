// LimbEffects and AllowsWeapon pure multipliers and gates.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class LimbEffectsTests
    {
        [Test]
        public void FullHealthIsNeutral()
        {
            LimbEffectsResult r = LimbEffects.Compute(TestHelp.Vitals());
            Assert.AreEqual(1f, r.MoveMultiplier, TestHelp.Tol);
            Assert.IsTrue(r.CanWalk);
            Assert.IsTrue(r.CanSprint);
            Assert.IsTrue(r.CanDodge);
            Assert.AreEqual(1f, r.AttackSpeedMultiplier, TestHelp.Tol);
            Assert.AreEqual(1f, r.MeleeDamageMultiplier, TestHelp.Tol);
            Assert.AreEqual(1f, r.GunConeMultiplier, TestHelp.Tol);
            Assert.AreEqual(1f, r.PerceptionMultiplier, TestHelp.Tol);
            Assert.AreEqual(1f, r.StaminaRegenMultiplier, TestHelp.Tol);
            Assert.IsFalse(r.MustDropWeapon);
            Assert.IsFalse(r.FightsUnarmedOffHand);
            Assert.AreEqual(0f, r.OffHandUnarmedMultiplier, TestHelp.Tol);
            Assert.IsTrue(r.CanUseTwoHanded);
            Assert.IsTrue(r.CanCarryBodies);
            Assert.IsTrue(r.CanAttack);
            Assert.IsTrue(r.CanTreatOthers);
            Assert.IsTrue(r.CanLoot);
        }

        [Test]
        public void DamagedLegScalesMovement()
        {
            VitalsState s = TestHelp.Vitals();
            s.Wound[(int)BodyPart.LeftLeg] = 20f;
            LimbEffectsResult r = LimbEffects.Compute(s);
            Assert.AreEqual(0.9f, r.MoveMultiplier, TestHelp.Tol);
            Assert.IsTrue(r.CanWalk);
            Assert.IsTrue(r.CanSprint);
            Assert.IsTrue(r.CanDodge);
        }

        [Test]
        public void OneCrippledLegLimpsAndBlocksSprintAndDodge()
        {
            VitalsState s = TestHelp.Vitals();
            s.CrippledMask = 1 << (int)BodyPart.LeftLeg;
            s.Wound[(int)BodyPart.LeftLeg] = 40f;
            LimbEffectsResult r = LimbEffects.Compute(s);
            Assert.AreEqual(0.4f, r.MoveMultiplier, TestHelp.Tol);
            Assert.IsTrue(r.CanWalk);
            Assert.IsFalse(r.CanSprint);
            Assert.IsFalse(r.CanDodge);
        }

        [Test]
        public void BothCrippledLegsCannotWalk()
        {
            VitalsState s = TestHelp.Vitals();
            s.CrippledMask = (1 << (int)BodyPart.LeftLeg) | (1 << (int)BodyPart.RightLeg);
            s.Wound[(int)BodyPart.LeftLeg] = 40f;
            s.Wound[(int)BodyPart.RightLeg] = 40f;
            LimbEffectsResult r = LimbEffects.Compute(s);
            Assert.AreEqual(0.15f, r.MoveMultiplier, TestHelp.Tol);
            Assert.IsFalse(r.CanWalk);
            Assert.IsFalse(r.CanSprint);
            Assert.IsFalse(r.CanDodge);
        }

        [Test]
        public void SplintedCrippledLegCountsAsWorkingAtHalfStrength()
        {
            VitalsState s = TestHelp.Vitals();
            int bit = 1 << (int)BodyPart.LeftLeg;
            s.CrippledMask = bit;
            s.SplintedMask = bit;
            s.Wound[(int)BodyPart.LeftLeg] = 40f;
            LimbEffectsResult r = LimbEffects.Compute(s);
            Assert.AreEqual(0.9f, r.MoveMultiplier, TestHelp.Tol);
            Assert.IsTrue(r.CanWalk);
            Assert.IsTrue(r.CanSprint);
        }

        [Test]
        public void WeaponArmDamageScalesAttackSpeedDamageAndCone()
        {
            VitalsState s = TestHelp.Vitals();
            s.Wound[(int)BodyPart.RightArm] = 17.5f;
            LimbEffectsResult r = LimbEffects.Compute(s);
            Assert.AreEqual(0.9f, r.AttackSpeedMultiplier, TestHelp.Tol);
            Assert.AreEqual(0.9f, r.MeleeDamageMultiplier, TestHelp.Tol);
            Assert.AreEqual(1.125f, r.GunConeMultiplier, TestHelp.Tol);
            Assert.IsFalse(r.MustDropWeapon);
        }

        [Test]
        public void CrippledWeaponArmDropsWeaponAndFightsOffHand()
        {
            VitalsState s = TestHelp.Vitals();
            s.CrippledMask = 1 << (int)BodyPart.RightArm;
            s.Wound[(int)BodyPart.RightArm] = 40f;
            LimbEffectsResult r = LimbEffects.Compute(s);
            Assert.AreEqual(0.8f, r.AttackSpeedMultiplier, TestHelp.Tol);
            Assert.AreEqual(0.8f, r.MeleeDamageMultiplier, TestHelp.Tol);
            Assert.AreEqual(1.25f, r.GunConeMultiplier, TestHelp.Tol);
            Assert.IsTrue(r.MustDropWeapon);
            Assert.IsTrue(r.FightsUnarmedOffHand);
            Assert.AreEqual(0.7f, r.OffHandUnarmedMultiplier, TestHelp.Tol);
            Assert.IsFalse(r.CanUseTwoHanded);
            Assert.IsTrue(r.CanAttack);
            Assert.IsTrue(r.CanTreatOthers);
            Assert.IsFalse(LimbEffects.AllowsWeapon(s, false));
            Assert.IsFalse(LimbEffects.AllowsWeapon(s, true));
        }

        [Test]
        public void SplintedWeaponArmKeepsTheWeapon()
        {
            VitalsState s = TestHelp.Vitals();
            int bit = 1 << (int)BodyPart.RightArm;
            s.CrippledMask = bit;
            s.SplintedMask = bit;
            s.Wound[(int)BodyPart.RightArm] = 40f;
            LimbEffectsResult r = LimbEffects.Compute(s);
            Assert.IsFalse(r.MustDropWeapon);
            Assert.IsFalse(r.FightsUnarmedOffHand);
            Assert.AreEqual(0.9f, r.AttackSpeedMultiplier, TestHelp.Tol);
            Assert.IsTrue(r.CanUseTwoHanded);
            Assert.IsTrue(LimbEffects.AllowsWeapon(s, true));
        }

        [Test]
        public void CrippledOffArmBlocksTwoHandedAndCarrying()
        {
            VitalsState s = TestHelp.Vitals();
            s.CrippledMask = 1 << (int)BodyPart.LeftArm;
            s.Wound[(int)BodyPart.LeftArm] = 40f;
            LimbEffectsResult r = LimbEffects.Compute(s);
            Assert.IsFalse(r.MustDropWeapon);
            Assert.IsFalse(r.CanUseTwoHanded);
            Assert.IsFalse(r.CanCarryBodies);
            Assert.IsTrue(r.CanAttack);
            Assert.IsTrue(r.CanLoot);
            Assert.IsTrue(LimbEffects.AllowsWeapon(s, false));
            Assert.IsFalse(LimbEffects.AllowsWeapon(s, true));
        }

        [Test]
        public void BothArmsGoneBlocksAttackingTreatingCarryingAndLooting()
        {
            VitalsState s = TestHelp.Vitals();
            s.CrippledMask = (1 << (int)BodyPart.LeftArm) | (1 << (int)BodyPart.RightArm);
            s.Wound[(int)BodyPart.LeftArm] = 40f;
            s.Wound[(int)BodyPart.RightArm] = 40f;
            LimbEffectsResult r = LimbEffects.Compute(s);
            Assert.IsFalse(r.CanAttack);
            Assert.IsFalse(r.CanTreatOthers);
            Assert.IsFalse(r.CanCarryBodies);
            Assert.IsFalse(r.CanLoot);
            Assert.IsTrue(r.MustDropWeapon);
            Assert.IsFalse(r.FightsUnarmedOffHand);
            Assert.AreEqual(0f, r.OffHandUnarmedMultiplier, TestHelp.Tol);
            Assert.IsFalse(LimbEffects.AllowsWeapon(s, false));
            Assert.IsFalse(LimbEffects.AllowsWeapon(s, true));
        }

        [Test]
        public void HeadAndTorsoScaleConePerceptionAndStamina()
        {
            VitalsState s = TestHelp.Vitals();
            s.Wound[(int)BodyPart.Head] = 17.5f;
            s.Wound[(int)BodyPart.Torso] = 22.5f;
            LimbEffectsResult r = LimbEffects.Compute(s);
            Assert.AreEqual(1.081081f, r.GunConeMultiplier, 1e-4f);
            Assert.AreEqual(0.925f, r.PerceptionMultiplier, TestHelp.Tol);
            Assert.AreEqual(0.85f, r.StaminaRegenMultiplier, TestHelp.Tol);
        }

        [Test]
        public void OffHandMultiplierUsesTheDamagedLeftArm()
        {
            VitalsState s = TestHelp.Vitals();
            s.CrippledMask = 1 << (int)BodyPart.RightArm;
            s.Wound[(int)BodyPart.RightArm] = 40f;
            s.Wound[(int)BodyPart.LeftArm] = 17.5f;
            LimbEffectsResult r = LimbEffects.Compute(s);
            Assert.IsTrue(r.FightsUnarmedOffHand);
            Assert.AreEqual(0.63f, r.OffHandUnarmedMultiplier, TestHelp.Tol);
        }

        [Test]
        public void AllowsWeaponNeedsTheRightArmForOneHandedAndBothForTwoHanded()
        {
            VitalsState full = TestHelp.Vitals();
            Assert.IsTrue(LimbEffects.AllowsWeapon(full, false));
            Assert.IsTrue(LimbEffects.AllowsWeapon(full, true));

            VitalsState leftGone = TestHelp.Vitals();
            leftGone.CrippledMask = 1 << (int)BodyPart.LeftArm;
            Assert.IsTrue(LimbEffects.AllowsWeapon(leftGone, false));
            Assert.IsFalse(LimbEffects.AllowsWeapon(leftGone, true));

            VitalsState rightGone = TestHelp.Vitals();
            rightGone.CrippledMask = 1 << (int)BodyPart.RightArm;
            Assert.IsFalse(LimbEffects.AllowsWeapon(rightGone, false));
            Assert.IsFalse(LimbEffects.AllowsWeapon(rightGone, true));
        }
    }
}
