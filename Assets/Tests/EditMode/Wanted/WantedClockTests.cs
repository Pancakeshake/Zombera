// Pure tests for the wanted game clock: the fallback still scales and holds while paused, the PerceptionService
// game-time source syncs without a jump, survives a restart at 0, holds while paused, and maps game stamps
// monotonically. These run under `dotnet test` (the lab project links Core/Wanted and this folder), so the
// clock's rules cannot drift from the host without a red test.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class WantedClockTests
    {
        [Test]
        public void Advance_ScalesWithTheDeltaItIsGiven()
        {
            var clock = new WantedClock();
            clock.Advance(0.5f);
            clock.Advance(0.25f);
            Assert.AreEqual(0.75f, clock.Now, 0.0001f);

            // Slow motion: Time.deltaTime already carries timeScale, so half speed is half the advance.
            clock.Advance(0.02f * 0.5f);
            Assert.AreEqual(0.76f, clock.Now, 0.0001f);
        }

        [Test]
        public void Advance_HoldsTimeWhilePaused()
        {
            var clock = new WantedClock();
            clock.Advance(1f);
            clock.Advance(0f);   // paused frame: Time.deltaTime is 0
            clock.Advance(-1f);  // ignored
            Assert.AreEqual(1f, clock.Now, 0.0001f);
        }

        [Test]
        public void SyncTo_FirstSyncAfterFallbackDoesNotJump()
        {
            var clock = new WantedClock();
            clock.Advance(3f);
            clock.Advance(2f);

            clock.SyncTo(100f);   // source is older: offset = Now - gameTime, so Now stays at 5
            Assert.AreEqual(5f, clock.Now, 0.0001f);

            clock.SyncTo(101f);   // later syncs follow the source
            Assert.AreEqual(6f, clock.Now, 0.0001f);
        }

        [Test]
        public void SyncTo_FirstSyncFromZeroDoesNotJumpForward()
        {
            var clock = new WantedClock();
            clock.SyncTo(50f);   // offset = -50, so the clock still starts at 0
            Assert.AreEqual(0f, clock.Now, 0.0001f);

            clock.SyncTo(52.5f);
            Assert.AreEqual(2.5f, clock.Now, 0.0001f);
        }

        [Test]
        public void SyncTo_PerceptionRestartAtZeroKeepsNowMonotonic()
        {
            var clock = new WantedClock();
            clock.SyncTo(10f);
            clock.SyncTo(12f);
            float before = clock.Now;
            Assert.AreEqual(2f, before, 0.0001f);

            clock.SyncTo(0f);   // a new service installed: offset = Now - 0, so Now holds
            Assert.AreEqual(before, clock.Now, 0.0001f);

            clock.SyncTo(1f);
            Assert.Greater(clock.Now, before);
        }

        [Test]
        public void SyncTo_SameGameTimeAcrossSyncsHoldsNow()
        {
            var clock = new WantedClock();
            clock.SyncTo(10f);
            clock.SyncTo(15f);
            Assert.AreEqual(5f, clock.Now, 0.0001f);

            // Paused: PerceptionService.GameTime is held, so repeated syncs must not move the wanted clock.
            clock.SyncTo(15f);
            clock.SyncTo(15f);
            Assert.AreEqual(5f, clock.Now, 0.0001f);

            clock.SyncTo(16f);
            Assert.AreEqual(6f, clock.Now, 0.0001f);
        }

        [Test]
        public void MapGameStamp_StampTakenBeforeAPauseDoesNotAgeByThePause()
        {
            var clock = new WantedClock();
            clock.SyncTo(0f);
            clock.SyncTo(10f);

            // Paused: the source holds at 10 while 30 s of wall time passes. The stamp is already game seconds.
            clock.SyncTo(10f);
            float mapped = clock.MapGameStamp(9.75f);

            Assert.AreEqual(9.75f, mapped, 0.0001f);
            Assert.AreEqual(10f, clock.Now, 0.0001f);
        }

        [Test]
        public void MapGameStamp_IsMonotonicAndClampedToNow()
        {
            var clock = new WantedClock();
            clock.SyncTo(100f);   // offset = -100, Now 0
            clock.SyncTo(110f);   // Now 10

            float inRange = clock.MapGameStamp(105f);   // 5
            float older = clock.MapGameStamp(103f);     // 3 -> held at 5
            float future = clock.MapGameStamp(120f);    // 20 -> clamped to Now 10

            Assert.AreEqual(5f, inRange, 0.0001f);
            Assert.AreEqual(inRange, older, 0.0001f);
            Assert.AreEqual(clock.Now, future, 0.0001f);
        }

        [Test]
        public void MapGameStamp_AfterRestartDoesNotGoBelowThePreviousMapping()
        {
            var clock = new WantedClock();
            clock.SyncTo(10f);
            clock.SyncTo(20f);
            float before = clock.MapGameStamp(20f);
            Assert.AreEqual(10f, before, 0.0001f);

            clock.SyncTo(0f);   // restart rebases the offset onto Now, which holds
            float after = clock.MapGameStamp(0f);

            Assert.AreEqual(before, after, 0.0001f);
            Assert.LessOrEqual(after, clock.Now);
        }
    }
}
