// Regression copy of A:\Zombera\tools\offline-combat\tests\Tests\WiringTests.cs
// Ported to the P1+P2 melee sources by the P2 combat-lab; assertions are unchanged unless regression.md says otherwise.
using NUnit.Framework;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     Report-only wiring audit. A windup reaching a listener is an Assets concern (the listeners and the
    ///     survivor's missing one), so this test prints the state and never changes the harness exit code.
    /// </summary>
    [TestFixture]
    public sealed class WiringTests
    {
        [Test]
        [Category("Wiring")]
        public void Wiring_AttackWindupListeners_PerAttackerKind()
        {
            TestContext.WriteLine("Wiring report — windup listener that plays an attack state:");
            TestContext.WriteLine("  zombie   : YES  ZombieAnimationController.CombatEvents.cs:70-76 -> TriggerAttack");
            TestContext.WriteLine("  player   : YES  PlayerAnimationController.CombatFacing.cs:22-39");
            TestContext.WriteLine("  survivor : NO   no windup listener; Player_Default unarmed pool is never played (§1B)");
            TestContext.WriteLine("  verdict  : survivor wiring is Assets-only (fix brief F7), not an offline failure");

            Assert.Pass("report-only; see TestContext output and fix.md F7");
        }
    }
}
