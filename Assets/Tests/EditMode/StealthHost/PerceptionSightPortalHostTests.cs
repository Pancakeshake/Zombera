// Host-side rules of the sight portal work: the sight ray also reports layer-2 door triggers, a trigger counts
// only when it carries an occluder, and sound keeps its old mask and ignores triggers entirely. Everything here
// runs through the same public statics the live host and LosParityProbe use, so the rules cannot drift.
using NUnit.Framework;
using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Perception;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class PerceptionSightPortalHostTests
    {
        private const int BaseMask = (1 << 0) | (1 << 7);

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

        private sealed class FakeOccluder : IPerceptionOccluder
        {
            public FakeOccluder(float sightTransmission01, float soundTransmission01, bool isOpen = false)
            {
                SightTransmission01 = sightTransmission01;
                SoundTransmission01 = soundTransmission01;
                IsOpen = isOpen;
            }

            public float SightTransmission01 { get; }

            public float SoundTransmission01 { get; }

            public bool IsOpen { get; }
        }

        /// <summary>Records whether the classifier asked it at all.</summary>
        private sealed class CountingProvider : ISightPortalSet
        {
            public int Queries { get; private set; }

            public bool TryGetSightPortal(float worldX, float worldY, float worldZ, out float sightTransmission01)
            {
                Queries++;
                sightTransmission01 = 0.7f;
                return true;
            }
        }

        private static float SightOf(PerceptionBlockerKind kind, float factor)
        {
            var blockers = new[] { kind };
            var factors = new[] { factor };
            return PerceptionOcclusionRules.SightTransmission(blockers, factors, 1, Tuning);
        }

        [Test]
        public void SightCastAddsLayerTwoAndReportsTriggers()
        {
            var sight = PerceptionCast.Sight(BaseMask);

            Assert.That(sight.Mask, Is.EqualTo(BaseMask | (1 << PerceptionCast.DoorTriggerLayer)));
            Assert.That(sight.Triggers, Is.EqualTo(QueryTriggerInteraction.Collide));
        }

        [Test]
        public void SoundCastKeepsItsMaskAndIgnoresTriggers()
        {
            // The sound ray never sees a layer-2 door proxy, so a focused house's leaf is not attenuated twice.
            var sound = PerceptionCast.Sound(BaseMask);

            Assert.That(sound.Mask, Is.EqualTo(BaseMask));
            Assert.That(sound.Triggers, Is.EqualTo(QueryTriggerInteraction.Ignore));
        }

        [Test]
        public void SoundHasNoTriggerRule()
        {
            // A trigger without an occluder is Solid for sound: the sight-only skip must not leak into hearing.
            var kind = PerceptionService.ClassifyBlockerPoint(Vector3.zero, true, null, null, null, null, false,
                out var factor, out var portalSet);

            Assert.That(kind, Is.EqualTo(PerceptionBlockerKind.Solid));
            Assert.That(factor, Is.EqualTo(1f));
            Assert.That(portalSet, Is.False);
        }

        [Test]
        public void TriggerOccluderWithZeroSightBlocks()
        {
            var closedDoorProxy = new FakeOccluder(0f, 0f);

            var kind = PerceptionService.ClassifyBlockerPoint(Vector3.zero, true, null, null, closedDoorProxy, null,
                true, out var factor, out var portalSet);

            Assert.That(kind, Is.EqualTo(PerceptionBlockerKind.Occluder));
            Assert.That(factor, Is.EqualTo(0f));
            Assert.That(portalSet, Is.False);
            Assert.That(SightOf(kind, factor), Is.EqualTo(0f));
        }

        [Test]
        public void TriggerWithoutOccluderIsIgnored()
        {
            var provider = new CountingProvider();
            SightPortalRegistry.Current = provider;

            var kind = PerceptionService.ClassifyBlockerPoint(new Vector3(0f, 1f, 2f), true, null, null, null,
                SightPortalRegistry.Current, true, out var factor, out var portalSet);

            Assert.That(kind, Is.EqualTo(PerceptionBlockerKind.Unit));
            Assert.That(factor, Is.EqualTo(1f));
            Assert.That(portalSet, Is.False);
            Assert.That(provider.Queries, Is.EqualTo(0), "an ignored trigger must not pay for a portal query");
        }

        [Test]
        public void ClosedLeafPlusClosedTriggerBlocks()
        {
            var blockers = new[] { PerceptionBlockerKind.DoorClosed, PerceptionBlockerKind.Occluder };
            var factors = new[] { 1f, 0f };

            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, factors, blockers.Length, Tuning),
                Is.EqualTo(0f));
        }

        [Test]
        public void OpenLeafPlusOpenTriggerIsClear()
        {
            var openTrigger = new FakeOccluder(1f, 1f, isOpen: true);
            var kind = PerceptionService.ClassifyBlockerPoint(Vector3.zero, true, null, null, openTrigger, null, true,
                out var factor, out _);
            var blockers = new[] { PerceptionBlockerKind.DoorOpen, kind };
            var factors = new[] { 1f, factor };

            Assert.That(PerceptionOcclusionRules.SightTransmission(blockers, factors, blockers.Length, Tuning),
                Is.EqualTo(1f));
        }

        [Test]
        public void NonTriggerSolidIsQueriedAtItsPoint()
        {
            var provider = new CountingProvider();
            SightPortalRegistry.Current = provider;

            var kind = PerceptionService.ClassifyBlockerPoint(new Vector3(0f, 1f, 2f), false, null, null, null,
                SightPortalRegistry.Current, true, out var factor, out var portalSet);

            Assert.That(kind, Is.EqualTo(PerceptionBlockerKind.Occluder));
            Assert.That(factor, Is.EqualTo(0.7f).Within(0.0001f));
            Assert.That(portalSet, Is.True);
            Assert.That(provider.Queries, Is.EqualTo(1));
        }
    }
}
