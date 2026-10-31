// BaseAnchors tests (PLAN §8.4): the scheduler-tick read over the session's one BaseClaims.
// The registry is static, so every test starts and ends from an empty claim set.
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class BaseAnchorsTests
    {
        [SetUp]
        public void SetUp() => BaseAnchors.Claims.Clear();

        [TearDown]
        public void TearDown() => BaseAnchors.Claims.Clear();

        [Test]
        public void NoBase_ReturnsFalseAndZeroesOutputs()
        {
            Assert.That(BaseAnchors.TryGetNearest(5f, 7f, out var anchorX, out var anchorZ, out var radius), Is.False);
            Assert.That(anchorX, Is.EqualTo(0f));
            Assert.That(anchorZ, Is.EqualTo(0f));
            Assert.That(radius, Is.EqualTo(0f));
        }

        [Test]
        public void OneBase_ReturnsTheFlagAnchorAndItsRadius()
        {
            Assert.That(BaseAnchors.Claims.TryClaim(new StructureId(10L), new Vec3(12f, 3f, -8f), out _), Is.True);

            Assert.That(BaseAnchors.TryGetNearest(0f, 0f, out var anchorX, out var anchorZ, out var radius), Is.True);
            Assert.That(anchorX, Is.EqualTo(12f));
            Assert.That(anchorZ, Is.EqualTo(-8f));
            Assert.That(radius, Is.EqualTo(StructureTuning.BaseClaimRadiusMeters));
            Assert.That(radius, Is.EqualTo(25f));
        }

        [Test]
        public void TwoBases_ReturnsTheNearestClaim()
        {
            BaseAnchors.Claims.TryClaim(new StructureId(10L), new Vec3(0f, 0f, 0f), out _);
            BaseAnchors.Claims.TryClaim(new StructureId(11L), new Vec3(100f, 5f, 0f), out _);

            Assert.That(BaseAnchors.TryGetNearest(80f, 20f, out var anchorX, out var anchorZ, out _), Is.True);
            Assert.That(anchorX, Is.EqualTo(100f));
            Assert.That(anchorZ, Is.EqualTo(0f));

            Assert.That(BaseAnchors.TryGetNearest(10f, 0f, out anchorX, out anchorZ, out _), Is.True);
            Assert.That(anchorX, Is.EqualTo(0f));
            Assert.That(anchorZ, Is.EqualTo(0f));
        }

        [Test]
        public void Release_RemovesOnlyTheReleasedBase()
        {
            BaseAnchors.Claims.TryClaim(new StructureId(10L), new Vec3(0f, 0f, 0f), out _);
            BaseAnchors.Claims.TryClaim(new StructureId(11L), new Vec3(30f, 0f, 0f), out _);

            Assert.That(BaseAnchors.Claims.Release(new StructureId(10L)), Is.True);
            Assert.That(BaseAnchors.TryGetNearest(0f, 0f, out var anchorX, out _, out _), Is.True);
            Assert.That(anchorX, Is.EqualTo(30f));

            Assert.That(BaseAnchors.Claims.Release(new StructureId(11L)), Is.True);
            Assert.That(BaseAnchors.TryGetNearest(0f, 0f, out _, out _, out _), Is.False);
        }

        [Test]
        public void Clear_RemovesEveryBaseForTheNextSession()
        {
            BaseAnchors.Claims.TryClaim(new StructureId(10L), new Vec3(0f, 0f, 0f), out _);
            BaseAnchors.Claims.TryClaim(new StructureId(11L), new Vec3(50f, 0f, 0f), out _);

            BaseAnchors.Claims.Clear();

            Assert.That(BaseAnchors.Claims.Count, Is.EqualTo(0));
            Assert.That(BaseAnchors.TryGetNearest(0f, 0f, out _, out _, out _), Is.False);
        }
    }
}
