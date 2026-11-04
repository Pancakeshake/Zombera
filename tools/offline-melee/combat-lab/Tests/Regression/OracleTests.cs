// Regression copy of A:\Zombera\tools\offline-combat\tests\Tests\OracleTests.cs
// Ported to the P1+P2 melee sources by the P2 combat-lab; assertions are unchanged unless regression.md says otherwise.
using NUnit.Framework;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     The oracle, one test per scenario x rule. "One attack per swing, landing in the swing."
    ///     These are expected to FAIL on Current — that is the reproduction.
    /// </summary>
    [TestFixture]
    public sealed class OracleTests
    {
        [Test]
        [Category("Oracle")]
        public void Oracle_O1_SwingRate_S1()
        {
            AssertPass(ScenarioMatrix.Audit(Scenario.S1).O1);
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O1_SwingRate_S2()
        {
            AssertPass(ScenarioMatrix.Audit(Scenario.S2).O1);
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O1_SwingRate_S3()
        {
            AssertPass(ScenarioMatrix.Audit(Scenario.S3).O1);
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O2_SwingPresence_S1()
        {
            AssertPass(ScenarioMatrix.Audit(Scenario.S1).O2);
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O2_SwingPresence_S2()
        {
            AssertPass(ScenarioMatrix.Audit(Scenario.S2).O2);
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O2_SwingPresence_S3()
        {
            AssertPass(ScenarioMatrix.Audit(Scenario.S3).O2);
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O3_OneSwingAtATime_S1()
        {
            AssertPass(ScenarioMatrix.Audit(Scenario.S1).O3);
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O3_OneSwingAtATime_S2()
        {
            AssertPass(ScenarioMatrix.Audit(Scenario.S2).O3);
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O3_OneSwingAtATime_S3()
        {
            AssertPass(ScenarioMatrix.Audit(Scenario.S3).O3);
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O4_Hitch_S2()
        {
            AssertPass(ScenarioMatrix.Audit(Scenario.S2).O4);
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O7_HitInsideSwing_S1()
        {
            AssertPass(Oracles.O7(ScenarioMatrix.AllRuns(Scenario.S1)));
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O7_HitInsideSwing_S2()
        {
            AssertPass(Oracles.O7(ScenarioMatrix.AllRuns(Scenario.S2)));
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O7_HitInsideSwing_S3()
        {
            AssertPass(Oracles.O7(ScenarioMatrix.AllRuns(Scenario.S3)));
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O7_HitInsideSwing_S4()
        {
            AssertPass(Oracles.O7(ScenarioMatrix.AllRuns(Scenario.S4)));
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O8_AnnouncedStyle()
        {
            // One long S2 run: six zombies plus the survivor produce > 2,000 windups OF EACH KIND, enough for the
            // 80/20 zombie split and the seven-way unarmed pool to be measured to 3 percentage points.
            var run = CombatSim.Run(Scenario.S2, FrameProfile.Fixed(30), 1f, ScenarioMatrix.Seed, 3000f);
            var check = Oracles.O8(new[] { run });
            TestContext.WriteLine($"{check.Oracle}: {(check.Pass ? "PASS" : "FAIL")} — {check.Summary}");
            Assert.That(check.Pass, Is.True, check.FirstFailure);
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O5_PairDedupe()
        {
            AssertPass(Oracles.O5(ScenarioMatrix.Seed));
        }

        [Test]
        [Category("Oracle")]
        public void Oracle_O6_TimeScale()
        {
            AssertPass(ScenarioMatrix.O6());
        }

        private static void AssertPass(OracleCheck check)
        {
            TestContext.WriteLine($"{check.Oracle}: {(check.Pass ? "PASS" : "FAIL")} — {check.Summary}");
            Assert.That(check.Pass, Is.True, check.FirstFailure);
        }
    }
}
