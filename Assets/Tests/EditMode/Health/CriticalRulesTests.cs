// CriticalRules probability table and modifiers.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class CriticalRulesTests
    {
        [Test]
        public void Chance_IsZeroForSubdueAndNonLethalKinds()
        {
            Assert.AreEqual(0f, CriticalRules.Chance(WoundKind.Blade, 1f, BodyPart.Head,
                CombatIntent.Subdue, false), TestHelp.Tol);
            Assert.AreEqual(0f, CriticalRules.Chance(WoundKind.Blade, 1f, BodyPart.Head,
                CombatIntent.Subdue, true), TestHelp.Tol);
            Assert.AreEqual(0f, CriticalRules.Chance(WoundKind.Electric, 1f, BodyPart.Head,
                CombatIntent.Default, true), TestHelp.Tol);
            Assert.AreEqual(0f, CriticalRules.Chance(WoundKind.Fire, 1f, BodyPart.Torso,
                CombatIntent.Kill, false), TestHelp.Tol);
            Assert.AreEqual(0f, CriticalRules.Chance(WoundKind.ZombieClaw, 1f, BodyPart.Head,
                CombatIntent.Default, false), TestHelp.Tol);
            Assert.AreEqual(0f, CriticalRules.Chance(WoundKind.ZombieBite, 1f, BodyPart.Head,
                CombatIntent.Default, false), TestHelp.Tol);
        }

        [Test]
        public void Chance_ForceCritIsCertain()
        {
            Assert.AreEqual(1f, CriticalRules.Chance(WoundKind.Blunt, 0f, BodyPart.Torso,
                CombatIntent.Default, true), TestHelp.Tol);
            Assert.AreEqual(1f, CriticalRules.Chance(WoundKind.Impact, 0f, BodyPart.Torso,
                CombatIntent.Kill, true), TestHelp.Tol);
        }

        [Test]
        public void Chance_LerpsWithAttackerSkill()
        {
            Assert.AreEqual(0.08f, CriticalRules.Chance(WoundKind.Bullet, 0f, BodyPart.Torso,
                CombatIntent.Default, false), TestHelp.Tol);
            Assert.AreEqual(0.15f, CriticalRules.Chance(WoundKind.Bullet, 1f, BodyPart.Torso,
                CombatIntent.Default, false), TestHelp.Tol);
            Assert.AreEqual(0.03f, CriticalRules.Chance(WoundKind.Generic, 0f, BodyPart.Torso,
                CombatIntent.Default, false), TestHelp.Tol);
            Assert.AreEqual(0.10f, CriticalRules.Chance(WoundKind.Generic, 1f, BodyPart.Torso,
                CombatIntent.Default, false), TestHelp.Tol);
        }

        [Test]
        public void Chance_HeadDoublesAndKillDoublesThenCaps()
        {
            Assert.AreEqual(0.06f, CriticalRules.Chance(WoundKind.Generic, 0f, BodyPart.Head,
                CombatIntent.Default, false), TestHelp.Tol);
            Assert.AreEqual(0.16f, CriticalRules.Chance(WoundKind.Bullet, 0f, BodyPart.Head,
                CombatIntent.Default, false), TestHelp.Tol);
            Assert.AreEqual(0.16f, CriticalRules.Chance(WoundKind.Blade, 0f, BodyPart.Torso,
                CombatIntent.Kill, false), TestHelp.Tol);
            Assert.AreEqual(0.50f, CriticalRules.Chance(WoundKind.Bullet, 1f, BodyPart.Head,
                CombatIntent.Kill, false), TestHelp.Tol);
            Assert.AreEqual(0.32f, CriticalRules.Chance(WoundKind.Bullet, 0f, BodyPart.Head,
                CombatIntent.Kill, false), TestHelp.Tol);
        }
    }
}
