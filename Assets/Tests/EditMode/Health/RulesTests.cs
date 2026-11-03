// Classifier, summary health, zombie damage, target and squad-wipe rules.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class RulesTests
    {
        [Test]
        public void Classifier_ReportsDeadFirst()
        {
            VitalsState s = TestHelp.Vitals();
            s.IsDead = true;
            s.IsOut = true;
            Assert.IsTrue(HealthStateClassifier.Classify(s) == HealthState.Dead);
        }

        [Test]
        public void Classifier_DistinguishesKnockedOutAndBleedingOut()
        {
            VitalsState outSafe = TestHelp.Vitals(0f);
            outSafe.IsOut = true;
            Assert.IsTrue(HealthStateClassifier.Classify(outSafe) == HealthState.KnockedOut);

            VitalsState bleeding = TestHelp.Vitals(0f);
            bleeding.IsOut = true;
            bleeding.BloodLost = 90f;
            bleeding.BleedRate = 1f;
            Assert.IsTrue(HealthStateClassifier.Classify(bleeding) == HealthState.BleedingOut);
        }

        [Test]
        public void Classifier_ReportsWakingBeforeWounded()
        {
            VitalsState s = TestHelp.Vitals();
            s.GroggyLeft = 5f;
            s.Wound[(int)BodyPart.Head] = 20f;
            Assert.IsTrue(HealthStateClassifier.Classify(s) == HealthState.Waking);
        }

        [Test]
        public void Classifier_ReportsWoundedByPartOrBlood()
        {
            VitalsState part = TestHelp.Vitals();
            part.Wound[(int)BodyPart.Head] = 20f;
            Assert.IsTrue(HealthStateClassifier.Classify(part) == HealthState.Wounded);

            VitalsState blood = TestHelp.Vitals();
            blood.BloodLost = 40f;
            Assert.IsTrue(HealthStateClassifier.Classify(blood) == HealthState.Wounded);
        }

        [Test]
        public void Classifier_ReportsHealthyWhenNothingIsWrong()
        {
            Assert.IsTrue(HealthStateClassifier.Classify(TestHelp.Vitals()) == HealthState.Healthy);
        }

        [Test]
        public void SummaryHealthUsesTheWorseVitalAndDiesToZero()
        {
            VitalsState full = TestHelp.Vitals();
            Assert.AreEqual(100f, HealthRules.SummaryHealth(full), TestHelp.Tol);

            VitalsState head = TestHelp.Vitals();
            head.Wound[(int)BodyPart.Head] = 17.5f;
            Assert.AreEqual(50f, HealthRules.SummaryHealth(head), TestHelp.Tol);

            VitalsState torso = TestHelp.Vitals();
            torso.Wound[(int)BodyPart.Torso] = 22.5f;
            Assert.AreEqual(50f, HealthRules.SummaryHealth(torso), TestHelp.Tol);

            VitalsState dead = TestHelp.Vitals();
            dead.IsDead = true;
            dead.Wound[(int)BodyPart.Head] = 5f;
            Assert.AreEqual(0f, HealthRules.SummaryHealth(dead), TestHelp.Tol);
        }

        [Test]
        public void DeathFloorScalesWithConstitution()
        {
            Assert.AreEqual(52.5f, HealthRules.DeathFloor(TestHelp.Vitals(0f), BodyPart.Head), TestHelp.Tol);
            Assert.AreEqual(70f, HealthRules.DeathFloor(TestHelp.Vitals(1f), BodyPart.Head), TestHelp.Tol);
            Assert.AreEqual(67.5f, HealthRules.DeathFloor(TestHelp.Vitals(0f), BodyPart.Torso), TestHelp.Tol);
            Assert.AreEqual(90f, HealthRules.DeathFloor(TestHelp.Vitals(1f), BodyPart.Torso), TestHelp.Tol);
        }

        [Test]
        public void ZombieDamageMultipliesHeadHitsOnly()
        {
            Assert.AreEqual(15f, HealthRules.ZombieDamage(10f, BodyPart.Head), TestHelp.Tol);
            Assert.AreEqual(10f, HealthRules.ZombieDamage(10f, BodyPart.Torso), TestHelp.Tol);
            Assert.AreEqual(10f, HealthRules.ZombieDamage(10f, BodyPart.LeftLeg), TestHelp.Tol);
        }

        [Test]
        public void ProjectedBloodUsesTheClottingHalfLife()
        {
            VitalsState normal = TestHelp.Vitals(0f);
            normal.BloodLost = 50f;
            normal.BleedRate = 1f;
            Assert.AreEqual(-123.123f, WakeRules.ProjectedBlood(normal), 0.01f);

            VitalsState tough = TestHelp.Vitals(1f);
            tough.BloodLost = 50f;
            tough.BleedRate = 1f;
            Assert.AreEqual(-36.561f, WakeRules.ProjectedBlood(tough), 0.01f);

            VitalsState still = TestHelp.Vitals(0.5f);
            Assert.AreEqual(100f, WakeRules.ProjectedBlood(still), TestHelp.Tol);
        }

        [Test]
        public void KnockoutTargetRules_AllowZombiesAndKillIntentOnlyOnDownedTargets()
        {
            Assert.IsTrue(KnockoutTargetRules.MayTarget(CombatIntent.Default, false, false));
            Assert.IsTrue(KnockoutTargetRules.MayTarget(CombatIntent.Subdue, false, false));
            Assert.IsTrue(KnockoutTargetRules.MayTarget(CombatIntent.Kill, false, false));
            Assert.IsFalse(KnockoutTargetRules.MayTarget(CombatIntent.Default, true, false));
            Assert.IsFalse(KnockoutTargetRules.MayTarget(CombatIntent.Subdue, true, false));
            Assert.IsTrue(KnockoutTargetRules.MayTarget(CombatIntent.Kill, true, false));
            Assert.IsTrue(KnockoutTargetRules.MayTarget(CombatIntent.Default, true, true));
            Assert.IsTrue(KnockoutTargetRules.MayTarget(CombatIntent.Subdue, true, true));
        }

        [Test]
        public void SquadWipeRules_GameOverOnlyWhenNobodyLives()
        {
            Assert.IsTrue(SquadWipeRules.Evaluate(0, 5) == SquadWipeState.GameOver);
            Assert.IsTrue(SquadWipeRules.Evaluate(0, 0) == SquadWipeState.GameOver);
            Assert.IsTrue(SquadWipeRules.Evaluate(1, 0) == SquadWipeState.AllDown);
            Assert.IsTrue(SquadWipeRules.Evaluate(4, 0) == SquadWipeState.AllDown);
            Assert.IsTrue(SquadWipeRules.Evaluate(4, 1) == SquadWipeState.Fine);
            Assert.IsTrue(SquadWipeRules.Evaluate(1, 1) == SquadWipeState.Fine);
        }
    }
}
