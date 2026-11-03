// Scope: offline tests for fire hazard circles and the safe-point push.
using NUnit.Framework;

namespace Zombera.Fire.Tests
{
    [TestFixture]
    public sealed class FireHazardSetTests
    {
        private const float Epsilon = 1e-4f;

        private static float Distance(float x, float z, float cx, float cz)
        {
            var dx = x - cx;
            var dz = z - cz;
            return (float)System.Math.Sqrt(dx * dx + dz * dz);
        }

        [Test]
        public void IsInside_ReturnsTrueForPointInCircle()
        {
            var hazards = new FireHazardSet();
            hazards.Set(5, 0f, 0f, 2f);

            var inside = hazards.IsInside(1f, 1f, out var id);

            Assert.That(inside, Is.True);
            Assert.That(id, Is.EqualTo(5));
        }

        [Test]
        public void IsInside_ReturnsFalseOutside()
        {
            var hazards = new FireHazardSet();
            hazards.Set(5, 0f, 0f, 2f);

            var inside = hazards.IsInside(3f, 0f, out _);

            Assert.That(inside, Is.False);
        }

        [Test]
        public void IsInside_MatchesBoundary()
        {
            var hazards = new FireHazardSet();
            hazards.Set(5, 0f, 0f, 2f);

            var inside = hazards.IsInside(2f, 0f, out var id);

            Assert.That(inside, Is.True);
            Assert.That(id, Is.EqualTo(5));
        }

        [Test]
        public void Set_UpdatesExistingCircle()
        {
            var hazards = new FireHazardSet();
            hazards.Set(5, 0f, 0f, 2f);
            hazards.Set(5, 10f, 10f, 2f);

            Assert.That(hazards.Count, Is.EqualTo(1));
            Assert.That(hazards.IsInside(0f, 0f, out _), Is.False);
            Assert.That(hazards.IsInside(10f, 10f, out var id), Is.True);
            Assert.That(id, Is.EqualTo(5));
        }

        [Test]
        public void Remove_RemovesCircle()
        {
            var hazards = new FireHazardSet();
            hazards.Set(5, 0f, 0f, 2f);

            var removed = hazards.Remove(5);

            Assert.That(removed, Is.True);
            Assert.That(hazards.Count, Is.EqualTo(0));
            Assert.That(hazards.IsInside(0f, 0f, out _), Is.False);
        }

        [Test]
        public void Remove_UnknownId_ReturnsFalse()
        {
            var hazards = new FireHazardSet();

            var removed = hazards.Remove(42);

            Assert.That(removed, Is.False);
        }

        [Test]
        public void Set_FullRefusesNewCircle()
        {
            var hazards = new FireHazardSet(1);
            hazards.Set(1, 0f, 0f, 1f);

            var added = hazards.Set(2, 5f, 5f, 1f);

            Assert.That(added, Is.False);
            Assert.That(hazards.Count, Is.EqualTo(1));
        }

        [Test]
        public void NearestSafePoint_PushesOutside()
        {
            var hazards = new FireHazardSet();
            hazards.Set(5, 0f, 0f, 2f);

            hazards.NearestSafePoint(1f, 0f, 0.5f, out var x, out var z);

            Assert.That(x, Is.EqualTo(2.5f).Within(Epsilon));
            Assert.That(z, Is.EqualTo(0f).Within(Epsilon));
        }

        [Test]
        public void NearestSafePoint_UsesMargin()
        {
            var hazards = new FireHazardSet();
            hazards.Set(5, 0f, 0f, 1f);

            hazards.NearestSafePoint(0.5f, 0f, 0.75f, out var x, out var z);

            Assert.That(x, Is.EqualTo(1.75f).Within(Epsilon));
            Assert.That(z, Is.EqualTo(0f).Within(Epsilon));
        }

        [Test]
        public void NearestSafePoint_LeavesSafePointAlone()
        {
            var hazards = new FireHazardSet();
            hazards.Set(5, 0f, 0f, 2f);

            hazards.NearestSafePoint(5f, 0f, 0.5f, out var x, out var z);

            Assert.That(x, Is.EqualTo(5f).Within(Epsilon));
            Assert.That(z, Is.EqualTo(0f).Within(Epsilon));
        }

        [Test]
        public void NearestSafePoint_CentrePushesAlongPositiveX()
        {
            var hazards = new FireHazardSet();
            hazards.Set(5, 10f, 20f, 2f);

            hazards.NearestSafePoint(10f, 20f, 1f, out var x, out var z);

            Assert.That(x, Is.EqualTo(13f).Within(Epsilon));
            Assert.That(z, Is.EqualTo(20f).Within(Epsilon));
        }

        [Test]
        public void NearestSafePoint_OverlappingCircles()
        {
            var hazards = new FireHazardSet();
            hazards.Set(1, 0f, 0f, 1f);
            hazards.Set(2, 1.5f, 0f, 1f);

            hazards.NearestSafePoint(0.75f, 0.1f, 0.1f, out var x, out var z);

            Assert.That(Distance(x, z, 0f, 0f), Is.GreaterThan(1f));
            Assert.That(Distance(x, z, 1.5f, 0f), Is.GreaterThan(1f));
        }

        [Test]
        public void NearestSafePoint_NoCircles_ReturnsInput()
        {
            var hazards = new FireHazardSet();

            hazards.NearestSafePoint(3f, 4f, 1f, out var x, out var z);

            Assert.That(x, Is.EqualTo(3f).Within(Epsilon));
            Assert.That(z, Is.EqualTo(4f).Within(Epsilon));
        }
    }
}
