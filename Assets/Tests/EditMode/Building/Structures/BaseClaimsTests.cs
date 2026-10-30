// BaseClaims tests (PLAN §5.2, §8.4): one claim per flag, radius containment and lookup.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class BaseClaimsTests
    {
        [Test]
        public void ClaimCreatesMonotonicBaseId()
        {
            var claims = new BaseClaims();

            Assert.That(claims.TryClaim(new StructureId(10L), Vec3.Zero, out var first), Is.True);
            Assert.That(claims.TryClaim(new StructureId(11L), new Vec3(100f, 0f, 0f), out var second), Is.True);

            Assert.That(first.BaseId.Value, Is.EqualTo(1L));
            Assert.That(second.BaseId.Value, Is.EqualTo(2L));
            Assert.That(claims.Count, Is.EqualTo(2));
            Assert.That(first.Radius, Is.EqualTo(25f));
        }

        [Test]
        public void OneClaimPerFlag()
        {
            var claims = new BaseClaims();
            Assert.That(claims.TryClaim(new StructureId(10L), Vec3.Zero, out _), Is.True);
            Assert.That(claims.TryClaim(new StructureId(10L), Vec3.Zero, out _), Is.False);
            Assert.That(claims.Count, Is.EqualTo(1));
            Assert.That(claims.LastAllocatedBaseId, Is.EqualTo(1L));
        }

        [Test]
        public void ZeroFlagIdIsRejected()
        {
            var claims = new BaseClaims();
            Assert.Throws<ArgumentException>(() => claims.TryClaim(StructureId.None, Vec3.Zero, out _));
        }

        [Test]
        public void ContainsIncludesBoundaryAndIgnoresHeight()
        {
            var claims = new BaseClaims();
            claims.TryClaim(new StructureId(1L), Vec3.Zero, out _);

            Assert.That(claims.Contains(Vec3.Zero), Is.True);
            Assert.That(claims.Contains(new Vec3(25f, 0f, 0f)), Is.True);
            Assert.That(claims.Contains(new Vec3(25.0001f, 0f, 0f)), Is.False);
            Assert.That(claims.Contains(new Vec3(0f, 100f, 0f)), Is.True);
            Assert.That(claims.Contains(new Vec3(0f, 0f, -25f)), Is.True);
        }

        [Test]
        public void FindBaseAtReturnsTheNearestOverlappingClaim()
        {
            var claims = new BaseClaims();
            claims.TryClaim(new StructureId(1L), Vec3.Zero, out var first);
            claims.TryClaim(new StructureId(2L), new Vec3(10f, 0f, 0f), out var second);

            Assert.That(claims.FindBaseAt(new Vec3(9f, 0f, 0f)), Is.EqualTo(second.BaseId));
            Assert.That(claims.FindBaseAt(new Vec3(1f, 0f, 0f)), Is.EqualTo(first.BaseId));
        }

        [Test]
        public void FindBaseAtReturnsNoneOutsideEveryClaim()
        {
            var claims = new BaseClaims();
            claims.TryClaim(new StructureId(1L), Vec3.Zero, out _);
            Assert.That(claims.FindBaseAt(new Vec3(100f, 0f, 0f)), Is.EqualTo(BaseId.None));
            Assert.That(claims.TryFindBaseAt(new Vec3(100f, 0f, 0f), out _), Is.False);
        }

        [Test]
        public void ReleaseFreesTheFlagAndItsBase()
        {
            var claims = new BaseClaims();
            claims.TryClaim(new StructureId(1L), Vec3.Zero, out var claim);

            Assert.That(claims.Release(new StructureId(1L)), Is.True);
            Assert.That(claims.Release(new StructureId(1L)), Is.False);
            Assert.That(claims.TryGet(claim.BaseId, out _), Is.False);
            Assert.That(claims.Count, Is.EqualTo(0));
        }

        [Test]
        public void RestoreFromMaxSavedIdContinuesAfterLargestBase()
        {
            var claims = new BaseClaims();
            claims.RestoreFromMaxSavedId(40L);

            claims.TryClaim(new StructureId(1L), Vec3.Zero, out var claim);

            Assert.That(claim.BaseId.Value, Is.EqualTo(41L));
        }

        [Test]
        public void ExplicitBaseIdRaisesTheAutoAllocatorCursor()
        {
            var claims = new BaseClaims();
            claims.TryClaim(new StructureId(1L), new BaseId(7L), Vec3.Zero, out var restored);

            Assert.That(restored.BaseId.Value, Is.EqualTo(7L));
            claims.TryClaim(new StructureId(2L), new Vec3(100f, 0f, 0f), out var automatic);
            Assert.That(automatic.BaseId.Value, Is.EqualTo(8L));
        }

        [Test]
        public void ExplicitDuplicateBaseIdIsRejected()
        {
            var claims = new BaseClaims();
            claims.TryClaim(new StructureId(1L), new BaseId(7L), Vec3.Zero, out _);
            Assert.That(claims.TryClaim(new StructureId(2L), new BaseId(7L), new Vec3(50f, 0f, 0f), out _), Is.False);
        }

        [Test]
        public void RemoveByBaseIdUpdatesFlagIndex()
        {
            var claims = new BaseClaims();
            claims.TryClaim(new StructureId(1L), Vec3.Zero, out var claim);

            Assert.That(claims.Remove(claim.BaseId), Is.True);
            Assert.That(claims.TryGetByFlag(new StructureId(1L), out _), Is.False);
            Assert.That(claims.Remove(claim.BaseId), Is.False);
        }
    }
}
