using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    /// <summary>
    ///     The session rule the game bootstrap applies: create once when a world session starts, leave the
    ///     existing host alone while it runs, destroy it on MainMenu, and create a fresh one next session.
    /// </summary>
    public sealed class SessionLifecycleTests
    {
        private static LandscapingSessionAction Apply(LandscapingSessionPhase phase, ref bool exists)
        {
            var action = LandscapingSessionLifecycle.Decide(phase, exists);
            if (action == LandscapingSessionAction.Create)
                exists = true;
            else if (action == LandscapingSessionAction.Destroy)
                exists = false;
            return action;
        }

        [Test]
        public void MainMenu_WithNoRuntime_DoesNothing()
        {
            var exists = false;
            var action = Apply(LandscapingSessionPhase.MainMenu, ref exists);

            Assert.That(action, Is.EqualTo(LandscapingSessionAction.None));
            Assert.That(exists, Is.False);
        }

        [Test]
        public void LoadingWorld_CreatesOnce_AndPlayingDoesNotCreateAgain()
        {
            var exists = false;

            Assert.That(Apply(LandscapingSessionPhase.LoadingWorld, ref exists),
                Is.EqualTo(LandscapingSessionAction.Create));
            Assert.That(exists, Is.True);

            Assert.That(Apply(LandscapingSessionPhase.LoadingWorld, ref exists),
                Is.EqualTo(LandscapingSessionAction.None));
            Assert.That(Apply(LandscapingSessionPhase.Playing, ref exists),
                Is.EqualTo(LandscapingSessionAction.None));
            Assert.That(exists, Is.True);
        }

        [Test]
        public void Paused_KeepsTheRuntime()
        {
            var exists = true;

            Assert.That(Apply(LandscapingSessionPhase.Paused, ref exists),
                Is.EqualTo(LandscapingSessionAction.None));
            Assert.That(exists, Is.True);
        }

        [Test]
        public void BackToMainMenu_Destroys()
        {
            var exists = true;
            var action = Apply(LandscapingSessionPhase.MainMenu, ref exists);

            Assert.That(action, Is.EqualTo(LandscapingSessionAction.Destroy));
            Assert.That(exists, Is.False);
        }

        [Test]
        public void SecondSession_CreatesAgain()
        {
            var exists = false;

            Apply(LandscapingSessionPhase.LoadingWorld, ref exists);
            Apply(LandscapingSessionPhase.Playing, ref exists);
            Apply(LandscapingSessionPhase.MainMenu, ref exists);
            var action = Apply(LandscapingSessionPhase.LoadingWorld, ref exists);

            Assert.That(action, Is.EqualTo(LandscapingSessionAction.Create));
            Assert.That(exists, Is.True);
        }

        [Test]
        public void NonWorldStateWithNoRuntime_IsNotAWorldSession()
        {
            Assert.That(LandscapingSessionLifecycle.IsWorldSessionPhase(LandscapingSessionPhase.None), Is.False);
            Assert.That(LandscapingSessionLifecycle.IsWorldSessionPhase(LandscapingSessionPhase.MainMenu), Is.False);
            Assert.That(LandscapingSessionLifecycle.IsWorldSessionPhase(LandscapingSessionPhase.LoadingWorld), Is.True);
            Assert.That(LandscapingSessionLifecycle.IsWorldSessionPhase(LandscapingSessionPhase.Playing), Is.True);
            Assert.That(LandscapingSessionLifecycle.IsWorldSessionPhase(LandscapingSessionPhase.Paused), Is.True);
        }
    }
}
