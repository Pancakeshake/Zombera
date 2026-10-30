// HotwireSession tests: completion exactly once, distance/damage cancellation and zero-duration completion.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class HotwireSessionTests
    {
        [Test]
        public void Session_CompletesOnceAndThenGoesIdle()
        {
            var session = new HotwireSession();
            session.Begin(2f, 0f, 0f, 10f);

            Assert.That(session.Tick(1f, 0f, 0f, false), Is.EqualTo(HotwireTick.Running));
            Assert.That(session.Tick(1f, 0f, 0f, false), Is.EqualTo(HotwireTick.Completed));
            Assert.That(session.IsRunning, Is.False);
            Assert.That(session.Tick(1f, 0f, 0f, false), Is.EqualTo(HotwireTick.Idle));
        }

        [Test]
        public void Session_TracksProgressAndRemainingSeconds()
        {
            var session = new HotwireSession();
            session.Begin(4f, 0f, 0f, 10f);
            session.Tick(1f, 0f, 0f, false);

            Assert.That(session.Progress01, Is.EqualTo(0.25f).Within(1e-5f));
            Assert.That(session.RemainingSeconds, Is.EqualTo(3f).Within(1e-5f));
        }

        [Test]
        public void Session_CancelsWhenTheActorLeavesTheStartPoint()
        {
            var session = new HotwireSession();
            session.Begin(5f, 0f, 0f, 2f);

            Assert.That(session.Tick(0.5f, 3f, 0f, false), Is.EqualTo(HotwireTick.Cancelled));
            Assert.That(session.IsRunning, Is.False);
            Assert.That(session.Tick(0.5f, 0f, 0f, false), Is.EqualTo(HotwireTick.Idle));
        }

        [Test]
        public void Session_CancelsOnDamage()
        {
            var session = new HotwireSession();
            session.Begin(5f, 1f, 1f, 10f);

            Assert.That(session.Tick(0.5f, 1f, 1f, true), Is.EqualTo(HotwireTick.Cancelled));
            Assert.That(session.IsRunning, Is.False);
        }

        [Test]
        public void ZeroDuration_CompletesOnTheFirstStep()
        {
            var session = new HotwireSession();
            session.Begin(0f, 0f, 0f, 10f);

            Assert.That(session.Tick(0f, 0f, 0f, false), Is.EqualTo(HotwireTick.Completed));
            Assert.That(session.Progress01, Is.EqualTo(1f));
        }

        [Test]
        public void NegativeDuration_CompletesOnTheFirstStep()
        {
            var session = new HotwireSession();
            session.Begin(-1f, 0f, 0f, 10f);

            Assert.That(session.Tick(0.1f, 0f, 0f, false), Is.EqualTo(HotwireTick.Completed));
        }

        [Test]
        public void BeforeBegin_StepsAreIdle()
        {
            var session = new HotwireSession();

            Assert.That(session.IsRunning, Is.False);
            Assert.That(session.Tick(0.1f, 0f, 0f, false), Is.EqualTo(HotwireTick.Idle));
        }

        [Test]
        public void Cancel_StopsARunningSession()
        {
            var session = new HotwireSession();
            session.Begin(5f, 0f, 0f, 10f);

            session.Cancel();

            Assert.That(session.IsRunning, Is.False);
            Assert.That(session.Tick(0.1f, 0f, 0f, false), Is.EqualTo(HotwireTick.Idle));
        }
    }
}
