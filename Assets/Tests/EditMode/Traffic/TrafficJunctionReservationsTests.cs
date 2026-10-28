using NUnit.Framework;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>Junction reservation table: exclusive holder, explicit release, 6 s timeout.</summary>
    [TestFixture]
    public sealed class TrafficJunctionReservationsTests
    {
        [Test]
        public void Reserve_IsExclusiveToOneCar()
        {
            var reservations = new TrafficJunctionReservations();

            Assert.IsTrue(reservations.TryReserve(3, 1, 0f, 6f));
            Assert.IsFalse(reservations.TryReserve(3, 2, 1f, 6f));
            Assert.IsTrue(reservations.IsHeldBy(3, 1, 1f, 6f));
            Assert.IsTrue(reservations.IsHeldByOther(3, 2, 1f, 6f));
            Assert.AreEqual(1, reservations.Count);
        }

        [Test]
        public void Release_FreesTheNodeForTheNextCar()
        {
            var reservations = new TrafficJunctionReservations();
            reservations.TryReserve(3, 1, 0f, 6f);

            reservations.Release(3, 2); // not the holder: no-op
            Assert.IsFalse(reservations.TryReserve(3, 2, 1f, 6f));

            reservations.Release(3, 1);
            Assert.IsTrue(reservations.TryReserve(3, 2, 1f, 6f));
        }

        [Test]
        public void Reserve_ExpiresAfterTheTimeout()
        {
            var reservations = new TrafficJunctionReservations();

            Assert.IsTrue(reservations.TryReserve(5, 1, 0f, 6f));
            Assert.IsFalse(reservations.TryReserve(5, 2, 5.9f, 6f));
            Assert.IsTrue(reservations.TryReserve(5, 2, 6f, 6f));
            Assert.IsTrue(reservations.IsHeldBy(5, 2, 6f, 6f));
        }

        [Test]
        public void IsExpired_ZeroTimeoutNeverExpires()
        {
            Assert.IsTrue(TrafficJunctionReservations.IsExpired(0f, 6f, 6f));
            Assert.IsFalse(TrafficJunctionReservations.IsExpired(0f, 5.99f, 6f));
            Assert.IsFalse(TrafficJunctionReservations.IsExpired(0f, 1000f, 0f));
        }

        [Test]
        public void ReReserve_BySameCar_KeepsTheOriginalGrant()
        {
            var reservations = new TrafficJunctionReservations();

            Assert.IsTrue(reservations.TryReserve(1, 7, 0f, 6f));
            Assert.IsTrue(reservations.TryReserve(1, 7, 5f, 6f));
            // The original grant time still applies, so it expires on schedule.
            Assert.IsTrue(TrafficJunctionReservations.IsExpired(0f, 6f, 6f));
            Assert.IsFalse(reservations.IsHeldBy(1, 7, 6f, 6f));
        }
    }
}
