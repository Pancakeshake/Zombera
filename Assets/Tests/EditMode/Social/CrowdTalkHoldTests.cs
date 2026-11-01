// Decision 7/8: the crowd hold lifecycle behind fakes - open, face, one release, Flee, trade hand-off.
using System;
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class CrowdTalkHoldTests
    {
        private sealed class FakeSeam : ICrowdTalkHoldSeam
        {
            public int Holds;
            public int Updates;
            public int Releases;
            public int LastId = -1;
            public CrowdTalkReleaseMode LastMode;
            public bool HoldResult = true;

            public bool TryHold(int civilianId)
            {
                Holds++;
                LastId = civilianId;
                return HoldResult;
            }

            public void UpdateFacing(int civilianId)
            {
                Updates++;
            }

            public bool Release(int civilianId, CrowdTalkReleaseMode mode)
            {
                Releases++;
                LastId = civilianId;
                LastMode = mode;
                return true;
            }
        }

        private sealed class FakeSession : ICrowdTalkSessionSeam
        {
            public event Action Closed;

            public void Close()
            {
                var handler = Closed;
                if (handler != null) handler();
            }
        }

        [Test]
        public void OpenHoldsOnceAndTickFaces()
        {
            var seam = new FakeSeam();
            var hold = new CrowdTalkHold(seam);

            Assert.IsTrue(hold.Begin(7));
            Assert.AreEqual(1, seam.Holds);
            Assert.AreEqual(7, seam.LastId);
            Assert.IsTrue(hold.IsActive);

            hold.TickFacing();
            Assert.AreEqual(1, seam.Updates);
        }

        [Test]
        public void RefusedHoldIsInactiveAndNeverFaces()
        {
            var seam = new FakeSeam { HoldResult = false };
            var hold = new CrowdTalkHold(seam);

            Assert.IsFalse(hold.Begin(7));
            Assert.IsFalse(hold.IsActive);
            hold.TickFacing();
            Assert.AreEqual(0, seam.Updates);

            hold.Release(CrowdTalkReleaseMode.Resume);
            Assert.AreEqual(0, seam.Releases, "there was no hold to release");
        }

        [Test]
        public void CloseReleasesOnceWithResume()
        {
            var seam = new FakeSeam();
            var hold = new CrowdTalkHold(seam);
            hold.Begin(3);

            hold.Release(CrowdTalkReleaseMode.Resume);
            hold.Release(CrowdTalkReleaseMode.Resume);

            Assert.AreEqual(1, seam.Releases);
            Assert.AreEqual(CrowdTalkReleaseMode.Resume, seam.LastMode);
            Assert.AreEqual(3, seam.LastId);
        }

        [Test]
        public void DoubleCloseWithoutAHoldIsSafe()
        {
            var seam = new FakeSeam();
            var hold = new CrowdTalkHold(seam);

            Assert.DoesNotThrow(() => hold.Release(CrowdTalkReleaseMode.Resume));
            Assert.DoesNotThrow(() => hold.Release(CrowdTalkReleaseMode.Resume));
            Assert.AreEqual(0, seam.Releases);
        }

        [Test]
        public void FleeReleasesWithFlee()
        {
            var seam = new FakeSeam();
            var hold = new CrowdTalkHold(seam);
            hold.Begin(4);

            hold.Release(CrowdTalkReleaseMode.Flee);

            Assert.AreEqual(1, seam.Releases);
            Assert.AreEqual(CrowdTalkReleaseMode.Flee, seam.LastMode);
        }

        [Test]
        public void TradeHandsOverAndReleasesOnSessionClose()
        {
            var seam = new FakeSeam();
            var session = new FakeSession();
            var hold = new CrowdTalkHold(seam);
            hold.Begin(11);

            hold.HandOff(session);
            hold.Release(CrowdTalkReleaseMode.Resume);
            Assert.AreEqual(0, seam.Releases, "the trade window owns the hold after a successful open");

            session.Close();
            Assert.AreEqual(1, seam.Releases);
            Assert.AreEqual(CrowdTalkReleaseMode.Resume, seam.LastMode);
            Assert.AreEqual(11, seam.LastId);
        }

        [Test]
        public void BodyGoneDuringTradeDoesNotThrow()
        {
            var seam = new FakeSeam();
            var session = new FakeSession();
            var hold = new CrowdTalkHold(seam);
            hold.Begin(12);
            hold.HandOff(session);

            // The body left first (run-over): the crowd released it outside the conversation.
            seam.Release(12, CrowdTalkReleaseMode.Resume);

            Assert.DoesNotThrow(() => session.Close());
            Assert.AreEqual(2, seam.Releases, "the session's Resume release is a harmless false release");
        }

        [Test]
        public void NoSessionEventReleasesAtOnce()
        {
            var seam = new FakeSeam();
            var hold = new CrowdTalkHold(seam);
            hold.Begin(13);

            hold.HandOff(null);

            Assert.AreEqual(1, seam.Releases);
            Assert.AreEqual(CrowdTalkReleaseMode.Resume, seam.LastMode);
        }
    }
}
