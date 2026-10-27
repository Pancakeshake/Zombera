// OutbreakGateClockTests.cs
// EditMode matrix for the clock-resolution policy. Pure: no scene, no clock instance, no Unity time.

using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.EditMode.Outbreak
{
    public sealed class OutbreakGateClockTests
    {
        [Test]
        public void LiveClock_NeverRescans_HoweverLongItHasBeenCached()
        {
            Assert.IsFalse(OutbreakGate.ShouldRescan(true, false, 0f, 0f));
            Assert.IsFalse(OutbreakGate.ShouldRescan(true, false, 1000f, 0f));
            Assert.IsFalse(OutbreakGate.ShouldRescan(true, true, 1000f, 0f));
        }

        [Test]
        public void MissingClock_UsesInstanceBeforeScanning_EvenAfterTheInterval()
        {
            // Instance is a live object, so the scene must not be searched regardless of the throttle.
            Assert.IsFalse(OutbreakGate.ShouldRescan(false, true, 0f, 10f));
            Assert.IsFalse(OutbreakGate.ShouldRescan(false, true, 10f, 10f));
            Assert.IsFalse(OutbreakGate.ShouldRescan(false, true, 1000f, 0f));
        }

        [Test]
        public void MissingClockAndInstance_ScansOnlyOncePerInterval()
        {
            Assert.IsFalse(OutbreakGate.ShouldRescan(false, false, 0.99f, 1f));
            Assert.IsTrue(OutbreakGate.ShouldRescan(false, false, 1f, 1f));
            Assert.IsTrue(OutbreakGate.ShouldRescan(false, false, 1.01f, 1f));
        }
    }
}
