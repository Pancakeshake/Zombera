#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Pins the width contract (40 m rendered, 39 m carved, 0.5 m concealed a side), the shared cross-section the
    /// carve and the heightmap overlay both evaluate, and the precision overlay's behaviour at a tile boundary.
    /// </summary>
    public sealed class RiverWidthContractTests
    {
        private const int Side = 40;
        private const float Cell = 15f;
        private const float SeaLevel = 0f;

        private readonly List<Object> _created = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _created.Count; i++)
                Object.DestroyImmediate(_created[i]);
            _created.Clear();
        }

        private HydrologyProfile BuildProfile()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(
                seaLevel: SeaLevel,
                maxRiverLandElevationAboveSeaMeters: 950f);
            _created.Add(profile);
            return profile;
        }

        private static LandformField BuildFlat(float height)
        {
            var field = new LandformField(Side, Side, Cell, Vector2.zero);
            for (var z = 0; z < Side; z++)
            {
                for (var x = 0; x < Side; x++)
                    field.SetHeight(x, z, height);
            }

            return field;
        }

        /// <summary>A straight river across the middle of the grid, at the profile's own authored width.</summary>
        private static RiverPolyline BuildRiver(HydrologyProfile profile, float surfaceY)
        {
            var points = new List<Vector2>();
            for (var x = 2; x < Side - 2; x++)
                points.Add(new Vector2((x + 0.5f) * Cell, (Side / 2 + 0.5f) * Cell));

            var widths = new float[points.Count];
            var surfaces = new float[points.Count];
            for (var i = 0; i < points.Count; i++)
            {
                widths[i] = profile.RiverWidthMeters;
                surfaces[i] = surfaceY;
            }

            return new RiverPolyline
            {
                StableId = 0x57494454480001UL,
                RiverSystemStableId = 0x57494454480001UL,
                Kind = RiverKind.MainStem,
                PointsXZ = points.ToArray(),
                WidthMeters = widths,
                DepthMeters = widths,
                SurfaceWorldYMeters = surfaces,
                HasOceanMouth = true,
                OceanMouthXZ = points[points.Count - 1]
            };
        }

        private InlandWaterFootprintPlan BuildFootprint(
            HydrologyProfile profile, LandformField field, out RiverPolyline river, float surfaceY = 30f)
        {
            river = BuildRiver(profile, surfaceY);
            var plan = WorldBuilderTestFixtures.CreateWaterPlan(Side, Side, Cell, new[] { river });
            return plan.EnsureFootprintPlan(profile, InlandWaterFootprintOptions.Default, field);
        }

        [Test]
        public void Profile_ExposesThe40And39MetreContractWithAHalfMetreOverlapPerBank()
        {
            var profile = BuildProfile();

            Assert.AreEqual(40f, profile.RiverWidthMeters, 0.001f, "the generated river renders at 40 m");
            Assert.AreEqual(39f, profile.CarveOpeningWidthMeters, 0.001f, "the terrain opening is 39 m");
            Assert.AreEqual(0.5f, profile.ConcealedEdgeOverlapMeters, 0.001f,
                "the concealed overlap is derived, not authored separately");
            Assert.AreEqual(19.5f, profile.CarveOpeningHalfWidthMeters, 0.001f, "the opening half-width is 19.5 m");
        }

        [Test]
        public void FootprintPoint_CarriesBothWidthsAndDerivesTheOverlapFromThem()
        {
            var profile = BuildProfile();
            var field = BuildFlat(40f);
            var footprint = BuildFootprint(profile, field, out var river);

            Assert.IsTrue(footprint.TryGetRiverRuns(river.StableId, out var runs), "the river must produce a run");
            var point = runs[0].Points[0];

            Assert.AreEqual(40f, point.RenderedWetWidthMeters, 0.001f, "the rendered width is the profile's");
            Assert.AreEqual(39f, point.CarveOpeningWidthMeters, 0.001f, "the carve opening is its own datum");
            Assert.AreEqual(0.5f, point.ConcealedEdgeOverlapMeters, 0.001f, "0.5 m of ribbon is concealed a side");
            Assert.AreEqual(19.5f, InlandWaterFootprintPlan.ResolveShorelineHalfWidth(point, profile), 0.001f,
                "the waterline sits inside the rendered edge by exactly the concealed band");
        }

        [Test]
        public void ResolveRadiusMultiplier_IsOneForAFortyMetreRiverAtAFortyMetreRadius()
        {
            // Crest renders radius * multiplier, so a fixed 40 m ribbon over a 40 m preset radius is a multiplier of
            // one at every control - which is what the river builder now forces.
            Assert.AreEqual(1f, InlandWaterFootprintPlan.ResolveRadiusMultiplier(40f, 40f), 0.0001f);
        }

        [Test]
        public void FitToCarvedField_DoesNotShrinkTheRenderedWidth()
        {
            var profile = BuildProfile();
            var field = BuildFlat(40f);
            var footprint = BuildFootprint(profile, field, out var river);
            var options = InlandWaterFootprintOptions.Default.WithProfileFloor(profile);

            // The fit's job is to narrow a control to the waterline it measures. On a generated river the rendered
            // width is ONE value along the whole course, so a fit that adopted a narrower measurement would leave
            // the ribbon over ground the carve no longer digs.
            footprint.FitToCarvedField(field, options);

            Assert.IsTrue(footprint.TryGetRiverRuns(river.StableId, out var runs), "the river must survive the fit");
            var points = runs[0].Points;
            for (var i = 0; i < points.Count; i++)
            {
                Assert.GreaterOrEqual(points[i].RenderedWetWidthMeters, 40f - 0.001f,
                    "repair narrowed the rendered width at control " + i);
                Assert.AreEqual(39f, points[i].CarveOpeningWidthMeters, 0.001f,
                    "the carve opening must survive repair unchanged at control " + i);
            }
        }

        [Test]
        public void Adopt_KeepsThePlanPolylineAtTheProfileWidth()
        {
            var profile = BuildProfile();
            var field = BuildFlat(40f);
            var river = BuildRiver(profile, 30f);
            var plan = WorldBuilderTestFixtures.CreateWaterPlan(Side, Side, Cell, new[] { river });
            var footprint = plan.EnsureFootprintPlan(profile, InlandWaterFootprintOptions.Default, field);
            Assert.IsTrue(footprint.TryGetFeature(river.StableId, out var feature));

            // A prior report measuring the SOURCE control far narrower than the plan is the case that used to
            // publish a 14.60 m river. The source is a CONSTRAINED ENDPOINT, and `ResolveAdoptFloor` deliberately
            // lets such a control adopt below the profile floor (2 m instead of 20 m) - a behaviour
            // InlandWaterWidthFloorTests pins on purpose. The adopt is free to narrow the footprint's own working
            // datum; what it must never do is write that number into the array the polyline documents as the
            // RENDERED width, because the next created footprint re-reads it as the authored width and the ribbon
            // ratchets narrower on every rebuild.
            var prior = new InlandWaterFootprintReport();
            prior.Add(
                river.StableId,
                InlandWaterFootprintPlan.FeatureKind.River,
                0,
                feature.Points[0].CenterXZ,
                InlandWaterFootprintFailure.EdgeMismatch,
                measuredMeters: 2f,
                limitMeters: feature.Points[0].TargetWetHalfWidthMeters);

            footprint.AdoptEdgeMismatchWidths(prior);

            for (var i = 0; i < river.WidthMeters.Length; i++)
            {
                Assert.AreEqual(
                    profile.RiverWidthMeters, river.WidthMeters[i], 0.001f,
                    "polyline control " + i + " is documented as the rendered width, and the renderer draws one " +
                    "radius with a multiplier of one");
            }
        }

        [Test]
        public void CrossSection_PlacesTheBedAtClearanceAndTapersToTheBaselineAcrossTheShoulder()
        {
            var profile = BuildProfile();
            var field = BuildFlat(40f);
            var footprint = BuildFootprint(profile, field, out var river);
            Assert.IsTrue(footprint.TryGetRiverRuns(river.StableId, out var runs));

            var point = runs[0].Points[0];
            var section = RiverCrossSection.At(point, profile, Cell, isRiver: true);
            var clearance = Mathf.Max(0.25f, point.RequestedBedClearanceMeters);

            Assert.AreEqual(section.SurfaceWorldY - clearance, section.BedWorldY, 0.001f,
                "the flat bed is held exactly the clearance below the surface");

            var bedTarget = section.Evaluate(0f, 100f, out var bedBand);
            Assert.AreEqual(RiverSectionBand.Bed, bedBand);
            Assert.AreEqual(section.BedWorldY, bedTarget, 0.001f, "the centreline is the bed floor");

            // The bank must merge back into the ground it replaced, not into the water surface. Falling to the
            // surface instead leaves a step of the whole ditch depth at the blend edge.
            var baseline = 100f;
            var atBlendEdge = section.Evaluate(section.BankRadius, baseline, out var blendBand);
            Assert.AreEqual(baseline, atBlendEdge, 0.001f, "the shoulder must land on the untouched baseline");

            section.Evaluate(section.BankRadius + 1f, baseline, out var outsideBand);
            Assert.AreEqual(RiverSectionBand.Untouched, outsideBand,
                "beyond the shoulder the cross-section has no opinion");

            section.Evaluate(section.BedRadius * 0.5f, baseline, out var wetBand);
            Assert.AreEqual(RiverSectionBand.Bed, wetBand, "the deep bed is inside the opening");
            Assert.IsTrue(section.IsWet(section.BedRadius * 0.5f), "the bed is wet, so nothing may raise it");
        }

        [Test]
        public void CrossSection_BankFreeboardNeverExceedsTheAuthoredMaximum()
        {
            var profile = BuildProfile();
            var field = BuildFlat(40f);
            var footprint = BuildFootprint(profile, field, out var river);
            Assert.IsTrue(footprint.TryGetRiverRuns(river.StableId, out var runs));

            var section = RiverCrossSection.At(runs[0].Points[0], profile, Cell, isRiver: true);
            var ceiling = section.SurfaceWorldY + profile.InlandWaterBankFreeboardMeters + 0.001f;

            for (var d = 0f; d <= section.BankRadius; d += 0.5f)
            {
                var target = section.Evaluate(d, -500f, out _);
                Assert.LessOrEqual(target, ceiling,
                    "no sample may be raised past water plus freeboard, at distance " + d);
            }
        }

        [Test]
        public void Overlay_ReplacesTheCoarseContributionInsideTheEnvelopeAndLeavesOutsideAlone()
        {
            var profile = BuildProfile();
            var field = BuildFlat(40f);
            var footprint = BuildFootprint(profile, field, out var river, surfaceY: 30f);
            var preCarve = (float[])field.WorldHeights.Clone();
            var plan = WorldBuilderTestFixtures.CreateWaterPlan(Side, Side, Cell, new[] { river });

            var overlay = InlandWaterHeightmapOverlay.Build(
                field, preCarve, footprint, profile, plan, null, 300f, Vector2.zero, 1.953125f);
            Assert.IsNotNull(overlay, "a river must produce an overlay");
            Assert.Greater(overlay.SegmentCount, 0, "the overlay must index the river's segments");

            Assert.IsTrue(footprint.TryGetRiverRuns(river.StableId, out var runs));
            var centre = runs[0].Points[runs[0].Points.Count / 2];
            var section = RiverCrossSection.At(centre, profile, Cell, isRiver: true);

            // The coarse field is flat at 40 m; the overlay must place the bed at the cross-section's own floor
            // rather than leaving the planner's height, which is what "replace, do not lower again" means.
            var overlaid = overlay.Resolve(centre.CenterXZ.x, centre.CenterXZ.y, 40f);
            Assert.AreEqual(section.BedWorldY, overlaid, 1.5f, "the bed must be dug to the cross-section floor");

            // Far outside every bank the overlay has no opinion and the field height must pass straight through.
            var untouched = overlay.Resolve(field.OriginXZ.x + Cell, field.OriginXZ.y + Cell, 40f);
            Assert.AreEqual(40f, untouched, 0.001f, "outside the envelope the coarse field is authoritative");
        }

        [Test]
        public void Overlay_CutsTheBedUnderTheRenderedCubic()
        {
            var profile = BuildProfile();
            var field = BuildFlat(85f);
            var footprint = BuildFootprint(profile, field, out var river);
            var plan = WorldBuilderTestFixtures.CreateWaterPlan(Side, Side, Cell, new[] { river });
            Assert.IsTrue(footprint.TryGetRiverRuns(river.StableId, out var runs));
            var feature = runs[0];
            feature.Points.Clear();
            feature.Points.Add(BuildOverlayControl(new Vector2(80f, 100f), 80f));
            feature.Points.Add(BuildOverlayControl(new Vector2(150f, 180f), 72f));
            feature.Points.Add(BuildOverlayControl(new Vector2(250f, 180f), 40f));
            feature.Points.Add(BuildOverlayControl(new Vector2(320f, 100f), 38f));

            var settings = WaterRibbonValidationSettings.Default;
            var sampler = new WaterRibbonSampler();
            Assert.IsTrue(InlandWaterFootprintPlan.TrySampleRenderedRibbon(feature, settings, sampler));
            var overlay = InlandWaterHeightmapOverlay.Build(
                field, field.WorldHeights, footprint, profile, plan, null, 300f, Vector2.zero, 1.953125f, settings);
            Assert.IsNotNull(overlay);
            Assert.AreEqual(4, feature.Points.Count);

            for (var i = 0; i < sampler.Count; i++)
            {
                var station = sampler.Center(i);
                var bed = overlay.Resolve(station.x, station.z, 85f);
                Assert.LessOrEqual(bed, station.y - 5f + 0.25f, $"Sample {i} at {station}");
            }
        }

        private static InlandWaterFootprintPlan.Point BuildOverlayControl(Vector2 center, float surface) => new()
        {
            CenterXZ = center,
            SurfaceWorldY = surface,
            TargetWetHalfWidthMeters = 19.5f,
            RenderedWetHalfWidthMeters = 20f,
            CarveOpeningHalfWidthMeters = 19.5f,
            BedHalfWidthMeters = 9.75f,
            RequestedBedClearanceMeters = 5f
        };

        /// <summary>
        ///     The overlay is indexed per terrain tile. A sample resolved on either side of a tile boundary inside the
        ///     envelope must agree, or the river would show a seam exactly where the heightmaps join.
        /// </summary>
        [Test]
        public void Overlay_IsContinuousAcrossATerrainTileBoundary()
        {
            var profile = BuildProfile();
            var field = BuildFlat(40f);

            // A river laid along the boundary between the two tiles so samples on both sides are inside it.
            const float TileSize = 300f;
            var boundaryX = TileSize;
            var points = new List<Vector2>();
            for (var z = 2; z < Side - 2; z++)
                points.Add(new Vector2(boundaryX, (z + 0.5f) * Cell));
            var widths = new float[points.Count];
            for (var i = 0; i < widths.Length; i++)
                widths[i] = profile.RiverWidthMeters;
            var river = new RiverPolyline
            {
                StableId = 0x57494454480002UL,
                RiverSystemStableId = 0x57494454480002UL,
                Kind = RiverKind.MainStem,
                PointsXZ = points.ToArray(),
                WidthMeters = widths,
                DepthMeters = widths,
                HasOceanMouth = true,
                OceanMouthXZ = points[points.Count - 1]
            };

            var plan = WorldBuilderTestFixtures.CreateWaterPlan(Side, Side, Cell, new[] { river });
            var footprint = plan.EnsureFootprintPlan(profile, InlandWaterFootprintOptions.Default, field);
            var overlay = InlandWaterHeightmapOverlay.Build(
                field, (float[])field.WorldHeights.Clone(), footprint, profile, plan, null, TileSize, Vector2.zero, 1.953125f);

            Assert.IsNotNull(overlay, "a river must produce an overlay");
            Assert.GreaterOrEqual(overlay.TileCount, 2, "the river must span at least two tiles for this to mean anything");

            var zMid = (Side / 2 + 0.5f) * Cell;
            var inside = overlay.Resolve(boundaryX - 0.01f, zMid, 40f);
            var outside = overlay.Resolve(boundaryX + 0.01f, zMid, 40f);
            Assert.AreEqual(inside, outside, 0.05f, "the overlay must not step at a terrain tile boundary");
        }

        [Test]
        public void Overlay_YieldsToPadsLakesAndOcean()
        {
            var profile = BuildProfile();
            var field = BuildFlat(40f);
            var footprint = BuildFootprint(profile, field, out var river, surfaceY: 30f);
            var plan = WorldBuilderTestFixtures.CreateWaterPlan(Side, Side, Cell, new[] { river });

            // The ocean owns one cell on the river, and a pad owns another. Neither may be overlaid.
            var oceanX = 10;
            var oceanZ = Side / 2;
            plan.WaterClass[plan.Index(oceanX, oceanZ)] = WorldWaterClass.Ocean;
            var padCell = 14;
            var exclusion = new bool[Side * Side];
            exclusion[field.Index(padCell, oceanZ)] = true;

            var overlay = InlandWaterHeightmapOverlay.Build(
                field, (float[])field.WorldHeights.Clone(), footprint, profile, plan, exclusion, 300f, Vector2.zero, 1.953125f);
            Assert.IsNotNull(overlay);

            var oceanXZ = field.CellCenterXZ(oceanX, oceanZ);
            Assert.AreEqual(40f, overlay.Resolve(oceanXZ.x, oceanXZ.y, 40f), 0.001f,
                "an ocean-owned cell must be left exactly as the carve left it");

            var padXZ = field.CellCenterXZ(padCell, oceanZ);
            Assert.AreEqual(40f, overlay.Resolve(padXZ.x, padXZ.y, 40f), 0.001f,
                "a carve-excluded cell must not be overlaid");
        }
    }
}
#endif
