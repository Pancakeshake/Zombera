// Sight portals are answered by WORLD point through the one active provider. These tests pin the crossing rule
// (opening x opening multiplies, any wall face blocks, and the two faces of ONE wall are one crossing) and the
// classification order the host and LosParityProbe share: occluder wins over a portal, sound ignores portals, and a
// null registry is exactly the old behaviour.
using NUnit.Framework;
using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Perception;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class SightPortalCombineTests
    {
        private const float Window = 0.7f;
        private const float Epsilon = 0.0001f;

        private static PerceptionTuning Tuning => PerceptionTuning.CreateDefault();

        [SetUp]
        public void ClearRegistryBeforeTest()
        {
            SightPortalRegistry.Current = null;
        }

        [TearDown]
        public void ClearRegistry()
        {
            SightPortalRegistry.Current = null;
        }

        /// <summary>A world-space provider: an opening band on X, at any Y/Z.</summary>
        private sealed class FakePortalProvider : ISightPortalSet
        {
            private readonly float _halfWidth;
            private readonly float _transmission;

            public FakePortalProvider(float transmission, float halfWidth = 0.5f)
            {
                _transmission = transmission;
                _halfWidth = halfWidth;
            }

            public int Queries { get; private set; }

            public bool TryGetSightPortal(float worldX, float worldY, float worldZ, out float sightTransmission01)
            {
                Queries++;
                sightTransmission01 = _transmission;
                return worldX >= -_halfWidth && worldX <= _halfWidth;
            }
        }

        /// <summary>A structure with no opening at all: every point is its wall.</summary>
        private sealed class NoOpenings : ISightPortalSet
        {
            public bool TryGetSightPortal(float worldX, float worldY, float worldZ, out float sightTransmission01)
            {
                sightTransmission01 = 0f;
                return false;
            }
        }

        private sealed class FakeOccluder : IPerceptionOccluder
        {
            public FakeOccluder(float sightTransmission01, bool isOpen = false)
            {
                SightTransmission01 = sightTransmission01;
                SoundTransmission01 = sightTransmission01;
                IsOpen = isOpen;
            }

            public float SightTransmission01 { get; }

            public float SoundTransmission01 { get; }

            public bool IsOpen { get; }
        }

        private static float SightOf(PerceptionBlockerKind kind, float factor)
        {
            var blockers = new[] { kind };
            var factors = new[] { factor };
            return PerceptionOcclusionRules.SightTransmission(blockers, factors, 1, Tuning);
        }

        [Test]
        public void WallOnlyStructureBlocks()
        {
            var wall = new NoOpenings();
            var transmission = SightPortalCombine.Combine(1f, SightPortalCombine.CrossingFactor(wall, 0f, 1f, 0.1f));

            Assert.That(transmission, Is.EqualTo(0f));
        }

        [Test]
        public void RayThroughOneWindowFaceKeepsTheWindowTransmission()
        {
            var window = new FakePortalProvider(Window);
            var transmission = SightPortalCombine.Combine(1f, SightPortalCombine.CrossingFactor(window, 0f, 1f, 0.4f));

            Assert.That(transmission, Is.EqualTo(Window).Within(Epsilon));
        }

        [Test]
        public void EnterWindowExitWallBlocks()
        {
            var window = new FakePortalProvider(Window);
            var wall = new NoOpenings();
            var transmission = SightPortalCombine.Combine(1f, SightPortalCombine.CrossingFactor(window, 0f, 1f, 0.4f));
            transmission = SightPortalCombine.Combine(transmission, SightPortalCombine.CrossingFactor(wall, 0f, 1f, 0.4f));

            Assert.That(transmission, Is.EqualTo(0f));
        }

        [Test]
        public void EnterWindowExitWindowMultiplies()
        {
            var window = new FakePortalProvider(Window);
            var transmission = SightPortalCombine.Combine(1f, SightPortalCombine.CrossingFactor(window, 0f, 1f, 0.4f));
            transmission = SightPortalCombine.Combine(transmission, SightPortalCombine.CrossingFactor(window, 0f, 1f, 0.4f));

            Assert.That(transmission, Is.EqualTo(Window * Window).Within(Epsilon));
        }

        [Test]
        public void NullRegistryIsEverySolidHitToday()
        {
            Assert.That(SightPortalRegistry.Current, Is.Null);

            var kind = PerceptionService.ClassifyBlockerPoint(new Vector3(0f, 1f, 4f), false, null, null, null, null,
                true, out var factor, out var portalSet);

            Assert.That(kind, Is.EqualTo(PerceptionBlockerKind.Solid));
            Assert.That(factor, Is.EqualTo(1f));
            Assert.That(portalSet, Is.False);
            Assert.That(SightOf(kind, factor), Is.EqualTo(0f));
        }

        [Test]
        public void RegistryAnswersByWorldPoint()
        {
            var provider = new FakePortalProvider(Window);
            SightPortalRegistry.Current = provider;

            var through = PerceptionService.ClassifyBlockerPoint(new Vector3(0f, 1f, 4f), false, null, null, null,
                SightPortalRegistry.Current, true, out var throughFactor, out var throughPortal);
            var wall = PerceptionService.ClassifyBlockerPoint(new Vector3(3f, 1f, 4f), false, null, null, null,
                SightPortalRegistry.Current, true, out var wallFactor, out var wallPortal);

            Assert.That(through, Is.EqualTo(PerceptionBlockerKind.Occluder));
            Assert.That(throughFactor, Is.EqualTo(Window).Within(Epsilon));
            Assert.That(throughPortal, Is.True);
            Assert.That(SightOf(through, throughFactor), Is.EqualTo(Window).Within(Epsilon));

            Assert.That(wall, Is.EqualTo(PerceptionBlockerKind.Solid));
            Assert.That(wallFactor, Is.EqualTo(1f));
            Assert.That(wallPortal, Is.False);
            Assert.That(provider.Queries, Is.EqualTo(2));
        }

        [Test]
        public void AProviderThatSaysFalseIsTheStructureWall()
        {
            SightPortalRegistry.Current = new NoOpenings();

            var kind = PerceptionService.ClassifyBlockerPoint(Vector3.zero, false, null, null, null,
                SightPortalRegistry.Current, true, out var factor, out var portalSet);

            Assert.That(kind, Is.EqualTo(PerceptionBlockerKind.Solid));
            Assert.That(factor, Is.EqualTo(1f));
            Assert.That(portalSet, Is.False);
        }

        [Test]
        public void WindowGlassTimesClosedDoorBlocks()
        {
            var glass = new[] { PerceptionBlockerKind.Occluder, PerceptionBlockerKind.DoorClosed };
            var factors = new[] { Window, 1f };
            var shell = SightPortalCombine.Combine(1f, Window);

            var blockers = PerceptionOcclusionRules.SightTransmission(glass, factors, 2, Tuning);
            var throughGlassAndPortal = SightPortalCombine.Combine(blockers, shell);

            Assert.That(blockers, Is.EqualTo(0f));
            Assert.That(throughGlassAndPortal, Is.EqualTo(0f));
        }

        [Test]
        public void FakeProviderClassifiesWorldPoints()
        {
            ISightPortalSet portals = new FakePortalProvider(Window);

            Assert.That(SightPortalCombine.CrossingFactor(portals, 0.2f, 1.4f, 0.4f), Is.EqualTo(Window).Within(Epsilon));
            Assert.That(SightPortalCombine.CrossingFactor(portals, 5f, 1.4f, 0.4f), Is.EqualTo(0f));
        }

        [Test]
        public void MissingProviderIsAWall()
        {
            Assert.That(SightPortalCombine.CrossingFactor(null, 0f, 0f, 0f), Is.EqualTo(0f));
            Assert.That(SightPortalCombine.TryCrossingFactor(null, 0f, 0f, 0f, out var factor), Is.False);
            Assert.That(factor, Is.EqualTo(0f));
        }

        [Test]
        public void CombineClampsBothSides()
        {
            Assert.That(SightPortalCombine.Combine(1f, 1.5f), Is.EqualTo(1f));
            Assert.That(SightPortalCombine.Combine(1.5f, 1f), Is.EqualTo(1f));
            Assert.That(SightPortalCombine.Combine(1f, -0.2f), Is.EqualTo(0f));
        }

        [Test]
        public void OneWindowWallIsOneCrossingNotTwoFaces()
        {
            // Outside a house looking in through one window: the forward cast meets the wall's OUTER face (an
            // opening) and the reversed cast meets the same wall's INNER face. The wall is 0.10 m thick in the
            // SM_Wall kit and 0.20 m in the proxy plan blocker, so the two distances are at most 0.2 m short of the
            // segment — still one crossing, 0.7, never 0.7 x 0.7.
            var window = new FakePortalProvider(Window);
            var transmission = SightPortalCombine.Combine(1f,
                SightPortalCombine.CrossingFactor(window, 0f, 1f, 0.4f));

            Assert.That(SightPortalCombine.IsSameCrossing(0.7f, 9.2f, 10f), Is.True, "SM_Wall: 0.10 m wall");
            Assert.That(SightPortalCombine.IsSameCrossing(0.7f, 9.1f, 10f), Is.True, "proxy blocker: 0.20 m wall");
            Assert.That(transmission, Is.EqualTo(Window).Within(Epsilon));
        }

        [Test]
        public void SameWallIsNotCountedTwice()
        {
            Assert.That(SightPortalCombine.IsSameCrossing(2f, 8f, 10f), Is.True);
            // The tolerance boundary is inclusive: exactly 0.5 m of wall still counts once, 0.51 m does not.
            Assert.That(SightPortalCombine.IsSameCrossing(2f, 7.5f, 10f), Is.True);
            Assert.That(SightPortalCombine.IsSameCrossing(2f, 7.49f, 10f), Is.False);
            Assert.That(SightPortalCombine.IsSameCrossing(0f, 0f, 0f), Is.True);
        }

        [Test]
        public void TwoWallsThreeMetresApartBothWindowsMultiply()
        {
            // Two DIFFERENT walls 3 m apart, both with a window. The host gates IsSameCrossing on the collider id,
            // so each wall is one crossing and the factors multiply: 0.7 x 0.7.
            var window = new FakePortalProvider(Window);
            var first = SightPortalCombine.Combine(1f, SightPortalCombine.CrossingFactor(window, 0f, 1f, 0.4f));
            var both = SightPortalCombine.Combine(first, SightPortalCombine.CrossingFactor(window, 0f, 1f, 0.4f));

            Assert.That(SightPortalCombine.MaxWallThickness, Is.EqualTo(0.5f));
            Assert.That(both, Is.EqualTo(Window * Window).Within(Epsilon));
        }

        [Test]
        public void WindowInAndAnotherWallOutThreeMetresAwayBlocks()
        {
            // The far wall is a different collider 3 m beyond the window, so it is not "the same wall": a solid
            // structure there blocks the ray.
            var window = new FakePortalProvider(Window);
            var transmission = SightPortalCombine.Combine(1f,
                SightPortalCombine.CrossingFactor(window, 0f, 1f, 0.4f));
            transmission = SightPortalCombine.Combine(transmission,
                SightPortalCombine.CrossingFactor(new NoOpenings(), 0f, 1f, 3.4f));

            Assert.That(transmission, Is.EqualTo(0f));
        }

        [Test]
        public void SoundTreatsAPortalPointAsAWall()
        {
            var provider = new FakePortalProvider(Window);

            var kind = PerceptionService.ClassifyBlockerPoint(Vector3.zero, false, null, null, null, provider, false,
                out var factor, out var portalSet);

            Assert.That(kind, Is.EqualTo(PerceptionBlockerKind.Solid));
            Assert.That(factor, Is.EqualTo(1f));
            Assert.That(portalSet, Is.False);
        }

        [Test]
        public void WindowGlassWinsOverAPortalPoint()
        {
            var glass = new FakeOccluder(Window);
            var provider = new FakePortalProvider(0.2f);

            var kind = PerceptionService.ClassifyBlockerPoint(Vector3.zero, false, null, null, glass, provider, true,
                out var factor, out var portalSet);

            Assert.That(kind, Is.EqualTo(PerceptionBlockerKind.Occluder));
            Assert.That(factor, Is.EqualTo(Window).Within(Epsilon));
            Assert.That(portalSet, Is.False);
        }
    }
}
