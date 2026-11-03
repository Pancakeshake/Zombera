// Adapter-rule coverage: legacy kind mapping, capsule coordinates and the tick gate.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class HealthAdapterRulesTests
    {
        [Test]
        public void KindForLegacy_MapsTheThreeGenericTypesAndTheTwoSpecialOnes()
        {
            Assert.IsTrue(HealthAdapterRules.KindForLegacy(0) == WoundKind.Generic);
            Assert.IsTrue(HealthAdapterRules.KindForLegacy(1) == WoundKind.Generic);
            Assert.IsTrue(HealthAdapterRules.KindForLegacy(2) == WoundKind.Generic);
            Assert.IsTrue(HealthAdapterRules.KindForLegacy(3) == WoundKind.Explosive);
            Assert.IsTrue(HealthAdapterRules.KindForLegacy(4) == WoundKind.Fire);
        }

        [Test]
        public void KindForLegacy_UnknownFallsBackToGeneric()
        {
            Assert.IsTrue(HealthAdapterRules.KindForLegacy(5) == WoundKind.Generic);
            Assert.IsTrue(HealthAdapterRules.KindForLegacy(-1) == WoundKind.Generic);
            Assert.IsTrue(HealthAdapterRules.KindForLegacy(99) == WoundKind.Generic);
        }

        [Test]
        public void PointToCapsule_NormalisesHeightAndKeepsSignedLateral()
        {
            HealthAdapterRules.PointToCapsule(0.9f, 1.8f, 0.15f, 0.3f,
                out var height01, out var lateral01);

            Assert.AreEqual(0.5f, height01, TestHelp.Tol);
            Assert.AreEqual(0.5f, lateral01, TestHelp.Tol);
        }

        [Test]
        public void PointToCapsule_ClampsHeightOnly()
        {
            HealthAdapterRules.PointToCapsule(-0.5f, 1.8f, -1f, 0.5f,
                out var low, out var negativeLateral);

            Assert.AreEqual(0f, low, TestHelp.Tol);
            Assert.AreEqual(-2f, negativeLateral, TestHelp.Tol);

            HealthAdapterRules.PointToCapsule(5f, 1.8f, 1f, 0.5f,
                out var high, out var positiveLateral);

            Assert.AreEqual(1f, high, TestHelp.Tol);
            Assert.AreEqual(2f, positiveLateral, TestHelp.Tol);
        }

        [Test]
        public void PointToCapsule_GuardsZeroCapsuleAndRadius()
        {
            HealthAdapterRules.PointToCapsule(0.9f, 0f, 0.4f, 0f,
                out var height01, out var lateral01);

            Assert.AreEqual(0f, height01, TestHelp.Tol);
            Assert.AreEqual(0f, lateral01, TestHelp.Tol);
        }

        [Test]
        public void NeedsTick_FalseWhenHealthyOrDead()
        {
            Assert.IsFalse(HealthAdapterRules.NeedsTick(TestHelp.Vitals()));

            VitalsState dead = TestHelp.Vitals();
            dead.IsDead = true;
            dead.BleedRate = 5f;
            dead.Wound[(int)BodyPart.Torso] = 10f;
            Assert.IsFalse(HealthAdapterRules.NeedsTick(dead));
        }

        [Test]
        public void NeedsTick_TrueForEveryLiveCondition()
        {
            VitalsState bleed = TestHelp.Vitals();
            bleed.BleedRate = 0.1f;
            Assert.IsTrue(HealthAdapterRules.NeedsTick(bleed));

            VitalsState stun = TestHelp.Vitals();
            stun.Stun[(int)BodyPart.Head] = 0.1f;
            Assert.IsTrue(HealthAdapterRules.NeedsTick(stun));

            VitalsState outState = TestHelp.Vitals();
            outState.IsOut = true;
            Assert.IsTrue(HealthAdapterRules.NeedsTick(outState));

            VitalsState groggy = TestHelp.Vitals();
            groggy.GroggyLeft = 1f;
            Assert.IsTrue(HealthAdapterRules.NeedsTick(groggy));

            VitalsState wound = TestHelp.Vitals();
            wound.Wound[(int)BodyPart.LeftLeg] = 0.1f;
            Assert.IsTrue(HealthAdapterRules.NeedsTick(wound));

            VitalsState blood = TestHelp.Vitals();
            blood.BloodLost = 1f;
            Assert.IsTrue(HealthAdapterRules.NeedsTick(blood));
        }

        [Test]
        public void TickInterval_IsTwoHertz()
        {
            Assert.AreEqual(0.5f, HealthAdapterRules.TickIntervalSeconds, TestHelp.Tol);
        }
    }
}
