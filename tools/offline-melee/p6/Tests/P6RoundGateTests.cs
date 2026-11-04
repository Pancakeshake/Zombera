// P6d: the probe's own round decisions, linked from artifacts/melee/p6/AgentScripts/melee.
// These are the rules the first live run lacked: a request only when the swing clock is free, a tick only
// for an accepted round, and a deadline derived from the swing's own length plus the stated margin.
using NUnit.Framework;

namespace Zombera.OfflineMeleeCombat.Tests
{
    [TestFixture]
    public sealed class P6RoundGateTests
    {
        [Test]
        public void Request_IsRefusedWhileAnAttackerSwingIsRunning()
        {
            Assert.That(RoundGate.CanRequest(true), Is.False, "a foreign/previous swing must not be requested over");
            Assert.That(RoundGate.CanRequest(false), Is.True);
        }

        [Test]
        public void ForeignTick_IsNotEvidence_WhenRequestWasRefused()
        {
            Assert.That(RoundGate.IsForeignTick(true, false, false), Is.True,
                "a tick on a refused round is foreign");
            Assert.That(RoundGate.IsForeignTick(true, true, true), Is.True,
                "a tick after the round closed is foreign");
            Assert.That(RoundGate.IsForeignTick(false, false, false), Is.True,
                "a tick with no round open is foreign");
            Assert.That(RoundGate.IsForeignTick(true, true, false), Is.False,
                "only an open, accepted, unfinished round may consume a tick");
        }

        [Test]
        public void Deadline_IsSwingLengthPlusStatedMargin()
        {
            Assert.That(RoundGate.Deadline(10f, 1.80f), Is.EqualTo(12.30f).Within(1e-4f),
                "Scratch 1.80 s + 0.50 s margin");
            Assert.That(RoundGate.Deadline(10f, 1.50f), Is.EqualTo(12.00f).Within(1e-4f),
                "Bite 1.50 s + 0.50 s margin");
            Assert.That(RoundGate.Deadline(10f, 0f), Is.EqualTo(10.55f).Within(1e-4f),
                "a missing length still has a 0.05 s floor plus the margin");
        }

        [Test]
        public void Timeout_FiresOnlyAfterTheDeadline_OnAnAcceptedOpenRound()
        {
            var deadline = RoundGate.Deadline(10f, 1.80f); // 12.30
            Assert.That(RoundGate.TimedOut(12.30f, deadline, true, false), Is.False, "not past the deadline");
            Assert.That(RoundGate.TimedOut(12.31f, deadline, true, false), Is.True, "past it: discard, no hang");
            Assert.That(RoundGate.TimedOut(12.31f, deadline, false, false), Is.False, "a refused round never arms it");
            Assert.That(RoundGate.TimedOut(12.31f, deadline, true, true), Is.False, "an already finalised round is done");
        }

        [Test]
        public void RefusalReason_NamesTheGateFromPublicSignals()
        {
            Assert.That(RoundGate.Refusal(true, true, 100f), Is.EqualTo("swing-clock"));
            Assert.That(RoundGate.Refusal(false, false, 100f), Is.EqualTo("permission"));
            StringAssert.StartsWith("stamina-or-other(", RoundGate.Refusal(false, true, 3f),
                "the private stamina cost cannot be named, so the pool actually present is recorded");
        }

        [Test]
        public void DeadAttackerRefusal_SpendsNoAttempt()
        {
            // The second live run spent PARRIED/BREAK's ten attempts on `attacker-dead`. A round that could
            // not be requested because the attacker was gone proves nothing, so it must leave the bounded
            // attempt count untouched; every other refusal still spends one.
            Assert.That(RoundGate.SpendsAttempt("attacker-dead"), Is.False);
            Assert.That(RoundGate.SpendsAttempt("swing-clock"), Is.True);
            Assert.That(RoundGate.SpendsAttempt("permission"), Is.True);
            Assert.That(RoundGate.SpendsAttempt("stamina-or-other(zombieStamina=100.000)"), Is.True);

            var attempts = 1;
            if (RoundGate.SpendsAttempt("attacker-dead")) attempts++;
            Assert.That(attempts, Is.EqualTo(1), "a missing attacker must not spend a bounded attempt");
        }
    }
}
