#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    ///     Locks the site↔pad identity contract.
    /// </summary>
    /// <remarks>
    ///     <see cref="CityPadCoreUtility.BuildCityCorePads"/> can skip a site while still appending the pads
    ///     it did build, so a shared loop index over the site list and the pad list silently shifts every
    ///     pair after the first drop. Measured on the built world (Large, seed 1, region seed 1589847769):
    ///     re-deriving the pad list produced 19 pads for 22 sites, and one city ended up 609 m from the pad
    ///     it had been reserved on. These tests fail if positional pairing is ever reintroduced.
    /// </remarks>
    public sealed class CityPadSiteIdentityTests
    {
        private const float CellSize = 16f;
        private const int GridSize = 64;

        [Test]
        public void FindPadForSite_PrefersStableIdOverListPosition()
        {
            var siteA = MakeSite(new Vector2(100f, 100f), stableId: 11UL);
            var siteB = MakeSite(new Vector2(900f, 900f), stableId: 22UL);

            // Pads deliberately stored in the opposite order to the sites.
            var pads = new List<CityFlattenPad>
            {
                MakePad(new Rect(850f, 850f, 100f, 100f), siteB, siteIndex: 1),
                MakePad(new Rect(50f, 50f, 100f, 100f), siteA, siteIndex: 0)
            };

            var found = CityPadLookup.FindPadForSite(pads, siteB, siteIndex: 0, siteStableId: 22UL);

            Assert.IsNotNull(found);
            Assert.AreEqual(22UL, found.SiteStableId);
            Assert.AreEqual(new Vector2(900f, 900f), found.CenterXZ);
        }

        [Test]
        public void SyncSitePadHeights_PairsByStableId_NotByIndex()
        {
            var siteA = MakeSite(new Vector2(100f, 100f), stableId: 11UL);
            var siteB = MakeSite(new Vector2(900f, 900f), stableId: 22UL);
            var plan = new WorldSitePlan(new List<WorldCitySite> { siteA, siteB });

            var padForA = MakePad(new Rect(50f, 50f, 100f, 100f), siteA, siteIndex: 0);
            padForA.TargetHeightWorldY = 10f;
            var padForB = MakePad(new Rect(850f, 850f, 100f, 100f), siteB, siteIndex: 1);
            padForB.TargetHeightWorldY = 40f;

            // Reversed order: a positional loop would give siteA padForB's height.
            var pads = new List<CityFlattenPad> { padForB, padForA };
            var result = CityPadSiteSync.SyncSitePadHeights(plan, pads);

            Assert.AreEqual(2, result.Paired);
            Assert.AreEqual(0, result.MissingPads);
            Assert.AreEqual(0, result.OrphanPads);
            Assert.AreEqual(10f, siteA.PadHeightWorldY, 0.001f);
            Assert.AreEqual(40f, siteB.PadHeightWorldY, 0.001f);
        }

        [Test]
        public void SyncSitePadHeights_ReportsCityThatHasNoPad()
        {
            var siteA = MakeSite(new Vector2(100f, 100f), stableId: 11UL);
            var siteB = MakeSite(new Vector2(900f, 900f), stableId: 22UL);
            var plan = new WorldSitePlan(new List<WorldCitySite> { siteA, siteB });

            // Only siteA got a pad — siteB must be reported, never silently given siteA's pad.
            var pads = new List<CityFlattenPad>
            {
                MakePad(new Rect(50f, 50f, 100f, 100f), siteA, siteIndex: 0)
            };

            var result = CityPadSiteSync.SyncSitePadHeights(plan, pads);

            Assert.AreEqual(1, result.Paired);
            Assert.AreEqual(1, result.MissingPads);
            Assert.IsFalse(result.IsClean);
        }

        [Test]
        public void BuildCityCorePads_AssignsIdentityToEveryPad()
        {
            var siteA = MakeSite(new Vector2(400f, 400f), stableId: 11UL);
            var siteB = MakeSite(new Vector2(1200f, 300f), stableId: 22UL);
            var plan = new WorldSitePlan(new List<WorldCitySite> { siteA, siteB });

            var pads = new List<CityFlattenPad>();
            CityPadCoreUtility.BuildCityCorePads(
                plan,
                null,
                landforms: null,
                landformProfile: null,
                pruneMargin: 16f,
                pads);

            Assert.AreEqual(2, pads.Count);
            Assert.AreEqual(0, pads[0].SiteIndex);
            Assert.AreEqual(11UL, pads[0].SiteStableId);
            Assert.AreEqual(1, pads[1].SiteIndex);
            Assert.AreEqual(22UL, pads[1].SiteStableId);
        }

        [Test]
        public void BuildCityCorePads_LegacyReservedList_KeepsPositionalPairing()
        {
            // A pad list persisted before pad identity existed carries SiteIndex = -1 on every pad and was
            // index-parallel by construction, so the positional fallback is the only available pairing.
            var siteA = MakeSite(new Vector2(400f, 400f), stableId: 11UL);
            var siteB = MakeSite(new Vector2(1200f, 300f), stableId: 22UL);
            var plan = new WorldSitePlan(new List<WorldCitySite> { siteA, siteB });

            var legacy = new List<CityFlattenPad>
            {
                MakePad(new Rect(300f, 300f, 200f, 200f), null, CityPadLookup.NoSiteIndex),
                MakePad(new Rect(1100f, 200f, 200f, 200f), null, CityPadLookup.NoSiteIndex)
            };

            Assert.AreEqual(0, CityPadCoreUtility.ResolveReservedOffset(legacy, siteA, 0));
            Assert.AreEqual(1, CityPadCoreUtility.ResolveReservedOffset(legacy, siteB, 1));
        }

        [Test]
        public void BuildCityCorePads_ReservedSiteKeepsPad_WhenNewSiteWouldBeRejected()
        {
            var reservedSite = MakeSite(new Vector2(200f, 200f), stableId: 11UL);
            var newSite = MakeSite(new Vector2(500f, 500f), stableId: 22UL);

            var landforms = MakeLandformField();
            var hydrology = MakeHydrologyPlan();
            // Water inside the conservative setback band of BOTH sites.
            hydrology.WaterClass[hydrology.Index(14, 14)] = WorldWaterClass.River;
            hydrology.WaterClass[hydrology.Index(33, 33)] = WorldWaterClass.River;

            var reserved = new List<CityFlattenPad>
            {
                MakePad(new Rect(120f, 120f, 160f, 160f), reservedSite, siteIndex: 0)
            };
            reserved[0].SiteStableId = 11UL;

            var plan = new WorldSitePlan(new List<WorldCitySite> { reservedSite, newSite });
            var pads = new List<CityFlattenPad>();
            CityPadCoreUtility.BuildCityCorePads(
                plan,
                null,
                landforms,
                landformProfile: null,
                pruneMargin: 16f,
                hydrology,
                hydrologySetbackMeters: 64f,
                pads,
                reserved,
                out var dropped);

            // The reserved site keeps its pad (it was already pruned at Solve Hydrology); the site that was
            // never reserved is still rejected by the post-carve setback.
            Assert.AreEqual(1, dropped);
            Assert.AreEqual(1, pads.Count);
            Assert.AreEqual(11UL, pads[0].SiteStableId);
        }

        [Test]
        public void BuildCityCorePads_DroppedSiteDoesNotShiftLaterPads()
        {
            var siteA = MakeSite(new Vector2(200f, 200f), stableId: 11UL);
            var siteB = MakeSite(new Vector2(500f, 500f), stableId: 22UL);
            var siteC = MakeSite(new Vector2(900f, 900f), stableId: 33UL);

            var landforms = MakeLandformField();
            var hydrology = MakeHydrologyPlan();
            // Only siteB is blocked, so siteB is dropped and siteC follows it in the list.
            hydrology.WaterClass[hydrology.Index(33, 33)] = WorldWaterClass.River;

            var plan = new WorldSitePlan(new List<WorldCitySite> { siteA, siteB, siteC });
            var pads = new List<CityFlattenPad>();
            CityPadCoreUtility.BuildCityCorePads(
                plan,
                null,
                landforms,
                landformProfile: null,
                pruneMargin: 16f,
                hydrology,
                hydrologySetbackMeters: 64f,
                pads,
                System.Array.Empty<CityFlattenPad>(),
                out var dropped);

            Assert.AreEqual(1, dropped);
            Assert.AreEqual(2, pads.Count);

            // The whole point: siteC's pad must still belong to siteC, not be the second list entry that a
            // positional loop would have handed to siteB.
            var padForC = CityPadLookup.FindPadForSite(pads, siteC, 2, 33UL);
            Assert.IsNotNull(padForC, "siteC lost its pad to the positional shift.");
            Assert.AreEqual(33UL, padForC.SiteStableId);

            var sync = CityPadSiteSync.SyncSitePadHeights(plan, pads);
            Assert.AreEqual(2, sync.Paired);
            Assert.AreEqual(1, sync.MissingPads);
        }

        [Test]
        public void BuildCityCorePads_KeepsCarvedPlateau_AndDoesNotMoveSite()
        {
            // The carve is the authority. The reserved plateau is ground that erosion froze and hydrology
            // pruned, so it must be carried forward EXACTLY. The site must NOT be dragged onto it either:
            // nothing relocates a city off its reserved pad any more (ImproveHighwayConnectivity refuses to
            // reroll one), so re-pinning here would be undoing a move that never happened. If a stage does
            // ever move a city, ApplyCityPads fails on the drift instead of hiding it.
            var site = MakeSite(new Vector2(400f, 400f), stableId: 11UL);
            var plan = new WorldSitePlan(new List<WorldCitySite> { site });

            var reserved = new List<CityFlattenPad>();
            CityPadCoreUtility.BuildCityCorePads(
                sites: plan,
                builder: null,
                landforms: null,
                landformProfile: null,
                pruneMargin: 16f,
                pads: reserved);
            Assert.AreEqual(1, reserved.Count);
            var carvedPlateau = reserved[0].PlateauBoundsXZ;
            Assert.AreEqual(new Vector2(400f, 400f), reserved[0].CenterXZ);

            // The reserved pad is exactly what the carve produced; carry it through untouched.
            var rebuilt = new List<CityFlattenPad>();
            CityPadCoreUtility.BuildCityCorePads(
                sites: plan,
                builder: null,
                landforms: null,
                landformProfile: null,
                pruneMargin: 16f,
                hydrology: null,
                hydrologySetbackMeters: 0f,
                pads: rebuilt,
                reservedPads: reserved,
                droppedSiteCount: out var dropped);

            Assert.AreEqual(0, dropped);
            Assert.AreEqual(1, rebuilt.Count);
            Assert.AreEqual(11UL, rebuilt[0].SiteStableId, "the carved pad must keep the reserved identity.");

            Assert.AreEqual(
                carvedPlateau,
                rebuilt[0].PlateauBoundsXZ,
                "the carved plateau must be carried forward untouched — it is the ground the city stands on.");

            Assert.AreEqual(
                new Vector2(400f, 400f),
                site.CenterXZ,
                "the site must not be moved: a reserved site is never relocated, so nothing should re-pin it.");

            var sync = CityPadSiteSync.SyncSitePadHeights(plan, rebuilt);
            Assert.AreEqual(1, sync.Paired);
            Assert.AreEqual(0, sync.MissingPads);
        }

        [Test]
        public void BuildCityCorePads_ReservedPlateauWinsOverHydrologySetback()
        {
            // A reserved site's core was pruned at Solve Hydrology, so the conservative post-carve setback
            // must not delete the pad it is standing on.
            var site = MakeSite(new Vector2(200f, 200f), stableId: 11UL);
            var landforms = MakeLandformField();
            var hydrology = MakeHydrologyPlan();
            hydrology.WaterClass[hydrology.Index(14, 14)] = WorldWaterClass.River;

            var reserved = new List<CityFlattenPad>();
            CityPadCoreUtility.BuildCityCorePads(
                sites: new WorldSitePlan(new List<WorldCitySite> { site }),
                builder: null,
                landforms: null,
                landformProfile: null,
                pruneMargin: 16f,
                pads: reserved);
            var carvedPlateau = reserved[0].PlateauBoundsXZ;

            var rebuilt = new List<CityFlattenPad>();
            CityPadCoreUtility.BuildCityCorePads(
                sites: new WorldSitePlan(new List<WorldCitySite> { site }),
                builder: null,
                landforms,
                landformProfile: null,
                pruneMargin: 16f,
                hydrology,
                hydrologySetbackMeters: 64f,
                pads: rebuilt,
                reservedPads: reserved,
                droppedSiteCount: out var dropped);

            Assert.AreEqual(0, dropped, "a reserved site must never lose its pad to the post-carve setback.");
            Assert.AreEqual(1, rebuilt.Count);
            Assert.AreEqual(carvedPlateau, rebuilt[0].PlateauBoundsXZ);
        }

        private static WorldCitySite MakeSite(Vector2 centerXZ, ulong stableId)
        {
            var site = new WorldCitySite
            {
                StableId = stableId,
                DisplayName = "Site_" + stableId,
                CenterXZ = centerXZ,
                HalfWidthMeters = 200f,
                HalfDepthMeters = 180f
            };
            return site;
        }

        private static CityFlattenPad MakePad(Rect plateau, WorldCitySite site, int siteIndex)
        {
            var pad = new CityFlattenPad(plateau, 10f, falloffMeters: 60f);
            CityPadLookup.BindSite(pad, site, siteIndex);
            return pad;
        }

        private static LandformField MakeLandformField() =>
            new LandformField(GridSize, GridSize, CellSize, Vector2.zero);

        private static HydrologyPlan MakeHydrologyPlan() =>
            new HydrologyPlan(GridSize, GridSize, CellSize, Vector2.zero);
    }
}
#endif
