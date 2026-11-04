// Regression copy of A:\Zombera\tools\offline-combat\tests\Tests\ControlTests.cs
// Ported to the P1+P2 melee sources by the P2 combat-lab; assertions are unchanged unless regression.md says otherwise.
using NUnit.Framework;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     Control: the player-kind unit fights only through encounter ticks, at one exchange per 1.65 s side
    ///     (3.3 s per attacker). With a 0.467 s unarmed swing and a 0.32 s windup this MUST pass O1-O3 on the
    ///     current code; if it does not, the harness is wrong rather than the product.
    /// </summary>
    [TestFixture]
    public sealed class ControlTests
    {
#if FIXED_VARIANT
        /// <summary>
        ///     R3: a busy attacker hands the turn to a free opponent. In S2 none of the six zombies may be starved
        ///     by the survivor's swing, and the per-unit swing clock still prevents two open swings.
        /// </summary>
        [Test]
        [Category("Control")]
        public void Control_S2_ZombieRateMatchesS1()
        {
            var single = CombatSim.Run(Scenario.S1, FrameProfile.Fixed(60), 1f, ScenarioMatrix.Seed);
            var swarm = CombatSim.Run(Scenario.S2, FrameProfile.Fixed(60), 1f, ScenarioMatrix.Seed);

            var singleRate = Oracles.AttacksOf(single, single.Zombie).Count / single.DurationSeconds;
            var slowest = double.MaxValue;
            var slowestName = "none";
            foreach (var unit in swarm.Units)
            {
                if (CombatRecorder.KindOf(unit) != UnitKind.Zombie) continue;
                var rate = Oracles.AttacksOf(swarm, unit).Count / swarm.DurationSeconds;
                if (rate >= slowest) continue;
                slowest = rate;
                slowestName = unit.name;
            }

            var o3 = ScenarioMatrix.Audit(Scenario.S2).O3;
            TestContext.WriteLine(
                $"S2 R3: S1 zombie {singleRate:0.000} attacks/s; S2 slowest zombie {slowestName} {slowest:0.000} " +
                $"attacks/s ({slowest / singleRate * 100.0:0.0}% of S1); O3={o3.Pass}");

            Assert.That(slowest, Is.GreaterThanOrEqualTo(singleRate * 0.9),
                $"R3: every S2 zombie must reach 90% of the S1 rate; {slowestName} got {slowest:0.000}/s vs " +
                $"{singleRate:0.000}/s");
            Assert.That(o3.Pass, Is.True, "R3: the survivor must never have two swings open: " + o3.FirstFailure);
        }
#endif

        [Test]
        [Category("Control")]
        public void Control_S4_PlayerEncounter_PassesO1ToO3()
        {
            var audit = ScenarioMatrix.Audit(Scenario.S4);
            TestContext.WriteLine(
                $"S4 control: O1={audit.O1.Pass} ({audit.O1.Summary}); O2={audit.O2.Pass} ({audit.O2.Summary}); " +
                $"O3={audit.O3.Pass} ({audit.O3.Summary}); player {audit.SurvivorObservedPerSecond:0.00} attacks/s vs " +
                $"{audit.SurvivorAllowedPerSecond:0.00}/s allowed; {audit.Runs} runs");

            Assert.Multiple(() =>
            {
                Assert.That(audit.O1.Pass, Is.True, "control O1: " + audit.O1.FirstFailure);
                Assert.That(audit.O2.Pass, Is.True, "control O2: " + audit.O2.FirstFailure);
                Assert.That(audit.O3.Pass, Is.True, "control O3: " + audit.O3.FirstFailure);
            });
        }
    }
}
