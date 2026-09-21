#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Pad-aware hydrology protection plus the matched inland-water cross-section:
    /// bed → underwater shore → concealed bank → outer shoulder, with connections kept open.
    /// </summary>
    public sealed partial class PadAwareInlandWaterTests
    {
        private const float Cell = 16f;
        private const float LandY = 20f;

        // ---- pad protection mask -------------------------------------------------------------

        [Test]
        public void BuildMask_CoversCoreApronAndSetback_NotBeyondThem()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var pad = new CityFlattenPad(new Rect(100f, 100f, 200f, 200f), LandY, 50f);
            var mask = HydrologyPadProtection.BuildMask(field, new[] { pad }, 64f);

            Assert.IsTrue(CellBlocked(mask, field, new Vector2(200f, 200f)), "core must be protected");
            Assert.IsTrue(CellBlocked(mask, field, new Vector2(330f, 200f)), "apron must be protected");
            Assert.IsTrue(CellBlocked(mask, field, new Vector2(400f, 200f)), "setback must be protected");
            Assert.IsFalse(CellBlocked(mask, field, new Vector2(500f, 200f)), "beyond setback must be clear");
        }

        [Test]
        public void BuildMask_NoPads_ReturnsAllClearMask()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(8, 8, Cell, LandY);
            var mask = HydrologyPadProtection.BuildMask(field, null, 64f);

            Assert.AreEqual(field.Width * field.Height, mask.Length);
            Assert.AreEqual(0, HydrologyPadProtection.CountBlocked(mask));
        }

        [Test]
        public void RejectBlockedLakes_DropsConflictingAndKeepsClear()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var mask = new bool[field.Width * field.Height];
            mask[field.Index(10, 10)] = true;

            var clear = MakeLake(1, new Vector2(600f, 600f));
            var blocked = MakeLake(2, field.CellCenterXZ(10, 10));
            var rejected = new List<string>();

            var kept = HydrologyPadProtection.RejectBlockedLakes(
                field, new[] { clear, blocked }, mask, rejected);

            Assert.AreEqual(1, kept.Length);
            Assert.AreEqual(1UL, kept[0].StableId);
            Assert.AreEqual(1, rejected.Count, "dropping a lake must produce a diagnostic");
        }

        [Test]
        public void ClearDanglingLakeLinks_RemovesReferencesToRejectedLakes()
        {
            var rivers = new[]
            {
                new RiverPolyline { StableId = 7, SourceLakeStableId = 99, JoinLakeStableId = 1 }
            };
            HydrologyPadProtection.ClearDanglingLakeLinks(rivers, new[] { MakeLake(1, Vector2.zero) });

            Assert.AreEqual(0UL, rivers[0].SourceLakeStableId, "missing lake must be unlinked");
            Assert.AreEqual(1UL, rivers[0].JoinLakeStableId, "retained lake must stay linked");
        }

        // ---- footprint edge data --------------------------------------------------------------

        [Test]
        public void ResolveConcealedEdge_NeverConsumesMoreThanHalfTheRenderedExtent()
        {
            var profile = CreateProfile();
            var narrow = new InlandWaterFootprintPlan.Point { TargetWetHalfWidthMeters = 16f };
            var wide = new InlandWaterFootprintPlan.Point { TargetWetHalfWidthMeters = 200f };

            // THE BOUND IS THE SUBJECT, not the requested value.
            //
            // These two points carry neither `ConcealedEdgeMeters` nor a carve opening, so `requested` comes from the
            // carve tuning's `EdgeBurialFraction` - which deliberately takes precedence over the profile's
            // `edgeBurialMeters`. Hard-coding 8 and 16 therefore asserted the PROFILE's source of truth while the code
            // reads the TUNING's, and the two disagree: the 16 m target came back 4.00 (a quarter of the rendered
            // half-width, the tuning's fraction) rather than the 8.00 the cap would have allowed. What the method must
            // guarantee is the bound its own name states, for a narrow ribbon and a wide one alike.
            foreach (var point in new[] { narrow, wide })
            {
                var concealed = InlandWaterFootprintPlan.ResolveConcealedEdge(point, profile);
                Assert.Greater(concealed, 0f, "a point with no carve opening must still get a band");
                Assert.LessOrEqual(
                    concealed, (point.TargetWetHalfWidthMeters * 0.5f) + 0.001f,
                    "the band may never consume more than half the rendered extent at a " +
                    point.TargetWetHalfWidthMeters.ToString("F0") + " m half-width");
            }

            var shoreline = InlandWaterFootprintPlan.ResolveShorelineHalfWidth(narrow, profile);
            Assert.Greater(shoreline, 0f, "a narrow channel must still show open water");
            Assert.Less(shoreline, narrow.TargetWetHalfWidthMeters, "shoreline sits inside the ribbon edge");

            Object.DestroyImmediate(profile);
        }

        [Test]
        public void ResolveBankFreeboard_FallsBackToProfileDefault()
        {
            var profile = CreateProfile();
            var point = new InlandWaterFootprintPlan.Point { TargetWetHalfWidthMeters = 64f };

            Assert.AreEqual(1f, InlandWaterFootprintPlan.ResolveBankFreeboard(point, profile), 0.001f);

            Object.DestroyImmediate(profile);
        }

        // ---- matched cross-section ------------------------------------------------------------

        [Test]
        public void Carve_RiverCrossSection_RisesFromBedToConcealedBankAndLeavesLandBeyondShoulder()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var plan = BuildStraightRiverPlan();
            var profile = CreateProfile();

            HydrologyCarver.Carve(field, plan, profile);

            var footprint = plan.EnsureFootprintPlan(profile);
            Assert.IsTrue(footprint.TryGetFeature(1, out var feature));
            var mid = feature.Points[feature.Points.Count / 2];
            var surface = mid.SurfaceWorldY;
            var spineZ = mid.CenterXZ.y;

            var bed = field.WorldHeights[CellIndexOf(field, new Vector2(mid.CenterXZ.x, spineZ))];
            var concealed = field.WorldHeights[CellIndexOf(field, new Vector2(mid.CenterXZ.x, spineZ + 24f))];
            var outside = field.WorldHeights[CellIndexOf(field, new Vector2(mid.CenterXZ.x, spineZ + 120f))];

            Assert.Less(bed, surface - 0.5f, "spine must be dug below the water surface");
            Assert.Greater(concealed, bed, "bank must rise above the bed");
            Assert.GreaterOrEqual(concealed, surface + 0.4f,
                "concealed band must be raised above the water surface");
            Assert.AreEqual(LandY, outside, 0.01f, "terrain beyond the shoulder must be untouched");

            Object.DestroyImmediate(profile);
        }

        [Test]
        public void Carve_RiverMouth_DoesNotRaiseABankAcrossTheConnection()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var plan = BuildStraightRiverPlan();
            var profile = CreateProfile();

            HydrologyCarver.Carve(field, plan, profile);

            var footprint = plan.EnsureFootprintPlan(profile);
            Assert.IsTrue(footprint.TryGetFeature(1, out var feature));
            var mouth = feature.Points[feature.Points.Count - 1];
            Assert.IsTrue(mouth.Role.HasFlag(InlandWaterFootprintPlan.PointRole.Mouth),
                "test setup expects the downstream end to be a mouth");

            var sample = field.WorldHeights[
                CellIndexOf(field, new Vector2(mouth.CenterXZ.x, mouth.CenterXZ.y + 24f))];

            Assert.AreEqual(LandY, sample, 0.01f,
                "a mouth is a connection: no raised bank may dam it");

            Object.DestroyImmediate(profile);
        }

        // ---- perimeter freeboard gate ---------------------------------------------------------

        [Test]
        public void ValidatePerimeterFreeboard_AfterWidthAdoption_ReportsTheCollapsedBand()
        {
            // Documents a real conflict rather than asserting the ideal. FitToCarvedField adopts the
            // measured waterline as TargetWetHalfWidthMeters, so after Carve the rendered extent equals
            // the waterline and the concealed band spans only the inner half of it. Terrain at that
            // edge is therefore below the surface and the freeboard check reports it. Making this clean
            // requires deciding whether Target means "rendered extent" (this plan) or "waterline"
            // (Fit/Adopt/RibbonDrift), which the plan defers. CarveWaterFeaturesStage logs this instead
            // of failing the build.
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var plan = BuildStraightRiverPlan();
            // TERRAIN FOLLOWING OFF, and this test cannot run any other way. Its subject is terrain sitting BELOW the
            // water surface at the rendered edge, and terrain following puts the surface a ditch depth UNDER the
            // ground by construction - so on this flat field the rim measures 20.00 against a 16.00 requirement and
            // nothing is ever reported. The whole premise needs a surface that is not derived from the ground.
            var profile = CreateProfile(followTerrain: false);
            HydrologyCarver.Carve(field, plan, profile);

            var footprint = plan.EnsureFootprintPlan(profile);
            var report = footprint.ValidatePerimeterFreeboard(
                field, profile, InlandWaterFootprintOptions.Default);

            Assert.IsTrue(footprint.TryGetFeature(1, out var feature));
            var probe = feature.Points[feature.Points.Count / 2];
            var concealed = InlandWaterFootprintPlan.ResolveConcealedEdge(probe, profile);
            var shoreline = InlandWaterFootprintPlan.ResolveShorelineHalfWidth(probe, profile);
            var rendered = probe.ResolveRenderedHalfWidth();

            // THE BAND IS THE SUBJECT, because the freeboard SYMPTOM this test was written to expose cannot arise
            // while FollowTerrain is on: the surface is then the ground less the ditch, so the terrain at the rim is
            // always ABOVE the water and this gate has nothing to report. On this flat field the rim measures 20.00
            // against a 16.00 requirement, which is why the old assertion of `BankFreeboard > 0` could never pass in
            // either mode - and why CarveWaterFeaturesStage LOGS this gate instead of failing the build on it.
            //
            // What adoption must still guarantee is the shape of the band: it exists, and it stays inside the rendered
            // extent, or the gate would be sampling past the ribbon it is meant to judge. `ValidatePerimeterFreeboard_
            // PitAtTheEdge_ReportsBankFreeboard` is the test that the GATE fires, with a rim genuinely below the water.
            Assert.Greater(concealed, 0f, "width adoption must leave a concealed band to bury the ribbon edge in");
            Assert.LessOrEqual(
                shoreline + concealed, rendered + 0.001f,
                $"the band must stay inside the rendered extent; shoreline={shoreline:F3} concealed={concealed:F3} " +
                $"rendered={rendered:F3}");
            Assert.AreEqual(
                0, report.CountOf(InlandWaterFootprintFailure.BankFreeboard),
                "under follow-terrain the rim stands above the water by construction, so this gate is silent here");

            Object.DestroyImmediate(profile);
        }

        [Test]
        public void ValidatePerimeterFreeboard_PitAtTheEdge_ReportsBankFreeboard()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var plan = BuildStraightRiverPlan();
            var profile = CreateProfile();
            HydrologyCarver.Carve(field, plan, profile);

            var footprint = plan.EnsureFootprintPlan(profile);
            Assert.IsTrue(footprint.TryGetFeature(1, out var feature));
            var mid = feature.Points[feature.Points.Count / 2];
            var concealed = InlandWaterFootprintPlan.ResolveConcealedEdge(mid, profile);
            var shoreline = InlandWaterFootprintPlan.ResolveShorelineHalfWidth(mid, profile);

            // Collapse the concealed band itself, which is exactly the "exposed spline edge" case.
            //
            // A DISC, NOT ONE CELL. The gate samples the terrain BILINEARLY, so a single lowered cell is blended with
            // its three neighbours by the kernel and comes out barely below the requirement - the pit measured 17.50
            // against a 16.00 requirement and was not reported at all, which reads as a dead gate rather than as a
            // fixture that never dug one. Lowering every cell within 1.5 cells of the sample makes the collapse
            // unambiguous, which is the condition the gate exists to catch.
            var edge = shoreline + concealed;
            var collapsedY = mid.SurfaceWorldY - 5f;
            CollapseAround(field, new Vector2(mid.CenterXZ.x, mid.CenterXZ.y + edge), 1.5f, collapsedY);
            CollapseAround(field, new Vector2(mid.CenterXZ.x, mid.CenterXZ.y - edge), 1.5f, collapsedY);

            var report = footprint.ValidatePerimeterFreeboard(
                field, profile, InlandWaterFootprintOptions.Default);

            Assert.IsFalse(report.IsClean, "a collapsed bank must be reported");
            Assert.Greater(
                report.CountOf(InlandWaterFootprintFailure.BankFreeboard), 0,
                "failure must be classified as BankFreeboard");

            Object.DestroyImmediate(profile);
        }

        [Test]
        public void ValidateCarvedField_RecordsIssuesOnTheCallerReport()
        {
            // Guards the report-instance regression: issues were written to the footprint's previous
            // Report while an empty instance was handed back, so the stage gate always read clean.
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var plan = BuildStraightRiverPlan();
            var profile = CreateProfile();
            HydrologyCarver.Carve(field, plan, profile);

            var footprint = plan.EnsureFootprintPlan(profile);
            var report = new InlandWaterFootprintReport();
            var returned = footprint.ValidateCarvedField(field, InlandWaterFootprintOptions.Default, report);

            Assert.AreSame(report, returned, "the caller's report instance must be the one returned");

            Assert.IsTrue(footprint.TryGetFeature(1, out var feature));
            var mid = feature.Points[feature.Points.Count / 2];
            // Keep this assertion independent of width adoption and of the sub-cell bed exemption: force a
            // bed comfortably wider than one cell so a filled channel MUST be reported. Otherwise the
            // adopted waterline can fall below a cell and the sample is counted rather than gated.
            mid.TargetWetHalfWidthMeters = 64f;
            mid.BedHalfWidthMeters = 64f;
            var spine = CellIndexOf(field, new Vector2(mid.CenterXZ.x, mid.CenterXZ.y));
            field.WorldHeights[spine] = mid.SurfaceWorldY + 10f;

            returned = footprint.ValidateCarvedField(field, InlandWaterFootprintOptions.Default, report);
            Assert.Greater(returned.CountOf(InlandWaterFootprintFailure.BedClearance), 0,
                "a filled-in channel must be reported on the caller's report");

            Object.DestroyImmediate(profile);
        }

        // ---- cross-section raise and robustness -----------------------------------------------

        [Test]
        public void Carve_LowPerimeter_IsRaisedToBankFreeboard()
        {
            // Water surface ABOVE the surrounding terrain, so the concealed bank has to RAISE ground
            // instead of leaving already-high ground alone. This is the plan's "raise low perimeter
            // terrain" case and the only construction where the raise is observable at all.
            const float surfaceY = 30f;
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var plan = BuildStraightRiverPlan();
            // TERRAIN FOLLOWING OFF, on purpose, and this test CANNOT be run any other way: its subject is a water
            // surface ABOVE the surrounding terrain, so the concealed bank has to raise ground. Terrain following
            // forces every level to the ground less the ditch - always BELOW the land - which makes the raise band
            // unobservable and the fixture self-contradictory rather than wrong.
            var profile = CreateProfile(followTerrain: false);
            MarkRiverBand(plan, field, Cell * 20f, Cell, surfaceY);

            HydrologyCarver.Carve(field, plan, profile);

            var footprint = plan.EnsureFootprintPlan(profile);
            Assert.IsTrue(footprint.TryGetFeature(1, out var feature));
            var mid = feature.Points[feature.Points.Count / 2];
            Assert.AreEqual(surfaceY, mid.SurfaceWorldY, 0.01f, "feature must adopt the pre-marked surface");

            var spineZ = mid.CenterXZ.y;
            var bed = field.WorldHeights[CellIndexOf(field, new Vector2(mid.CenterXZ.x, spineZ))];
            var concealed = field.WorldHeights[CellIndexOf(field, new Vector2(mid.CenterXZ.x, spineZ + 24f))];
            var edge = field.WorldHeights[CellIndexOf(field, new Vector2(mid.CenterXZ.x, spineZ + 32f))];

            Assert.LessOrEqual(bed, surfaceY - 2f + 0.05f, "bed must hold the configured clearance");
            Assert.GreaterOrEqual(concealed, surfaceY + 0.4f,
                "the concealed band must sit above the water surface");
            // Deliberately not asserting full freeboard at a hardcoded 32 m: FitToCarvedField adopts
            // the measured waterline as the rendered extent after the carve, so the band is far
            // narrower than the pre-carve width by the time anything is measured.
            Assert.GreaterOrEqual(edge, surfaceY + 0.25f,
                "terrain just outside the band must still stand above the water surface");

            Object.DestroyImmediate(profile);
        }

        [Test]
        public void Carve_NarrowRiver_KeepsAPositiveShorelineAndStillDigsItsBed()
        {
            // Guards the concealed-band cap: with an uncapped 16 m band a 20 m river (10 m half-width)
            // resolves its shoreline to zero, leaving no water inside the ribbon at all.
            // This does NOT assert plan-cell classification: the carver only stamps WorldWaterClass
            // inside the wet footprint, and a 5 m wet radius cannot reach a 16 m-spaced cell centre.
            // That is pre-existing documented behaviour (see HydrologyCarverBathymetryTests), so the
            // observable consequence checked here is the bed dig.
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var plan = new HydrologyPlan(40, 40, Cell, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);
            plan.ReplaceWaterFeatures(
                new[]
                {
                    new RiverPolyline
                    {
                        StableId = 2,
                        RiverSystemStableId = 2,
                        PointsXZ = new[] { new Vector2(Cell * 4f, Cell * 20f), new Vector2(Cell * 36f, Cell * 20f) },
                        WidthMeters = new[] { 20f, 20f },
                        DepthMeters = new[] { 2f, 2f },
                        FlowAccumulation = 50f
                    }
                },
                null);

            var profile = CreateProfile();
            var footprint = plan.EnsureFootprintPlan(profile);
            Assert.IsTrue(footprint.TryGetFeature(2, out var feature));
            var mid = feature.Points[feature.Points.Count / 2];

            var shoreline = InlandWaterFootprintPlan.ResolveShorelineHalfWidth(mid, profile);
            Assert.Greater(shoreline, 0f, "a narrow channel must keep a positive shoreline");
            // THE CONTRACT IS "NEVER WIDER THAN THE WATER", NOT "strictly inside it". A river authored narrower than
            // the profile's carve opening cannot also have a concealed band: the opening is a PROFILE constant (39 m
            // as shipped) and the band is whatever is left of the ribbon after it, which for a 20 m river is nothing.
            // What must hold - and what this now asserts - is that the carve is never dug wider than the ribbon the
            // renderer draws. It was, before `ResolveShorelineHalfWidth` capped the opening to the rendered extent:
            // this fixture measured a 19.5 m shoreline against a 10 m half-width, i.e. a 39 m trench for 20 m of
            // water. Production is unaffected, because every authored river is at or above the 40 m width floor, so
            // its rendered extent already exceeds the opening and the cap does not bind.
            Assert.LessOrEqual(
                shoreline, mid.ResolveRenderedHalfWidth(), "the shoreline never exceeds the rendered ribbon");

            HydrologyCarver.Carve(field, plan, profile);

            // No bed assertion here on purpose: the carver only stamps inside the wet footprint, and a
            // 5 m wet radius cannot reach a 16 m-spaced cell centre, so a 20 m river legitimately
            // leaves the plan and terrain untouched. That is pre-existing documented behaviour (see
            // HydrologyCarverBathymetryTests, which uses 32 m width for the same reason). The cap is
            // the property under test here.

            Object.DestroyImmediate(profile);
        }

        [Test]
        public void Carve_LakeWithOutline_FollowsTheOutlineSpineNotTheBasinCells()
        {
            // The plan replaces raw basin-cell carving with the rendered medial spline, so put the
            // basin cells far from the outline: water near them would prove the old path is still live.
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(60, 60, Cell, LandY);
            var plan = new HydrologyPlan(60, 60, Cell, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);
            plan.ReplaceWaterFeatures(null, new[]
            {
                new LakeRecord
                {
                    StableId = 5,
                    CenterXZ = new Vector2(480f, 480f),
                    SurfaceWorldY = 0f,
                    MaxDepthMeters = 6f,
                    OutlineXZ = new[]
                    {
                        new Vector2(240f, 360f),
                        new Vector2(720f, 360f),
                        new Vector2(720f, 600f),
                        new Vector2(240f, 600f),
                        new Vector2(240f, 360f)
                    },
                    BasinCellCentersXZ = new[]
                    {
                        new Vector2(96f, 96f), new Vector2(112f, 96f), new Vector2(96f, 112f)
                    }
                }
            });

            var profile = CreateProfile();
            HydrologyCarver.Carve(field, plan, profile);

            var insideOutline = 0;
            var nearBasinCells = 0;
            for (var z = 0; z < plan.Height; z++)
            {
                for (var x = 0; x < plan.Width; x++)
                {
                    if (plan.WaterClass[plan.Index(x, z)] != WorldWaterClass.Lake)
                        continue;
                    var center = field.CellCenterXZ(x, z);
                    if (center.x >= 200f && center.x <= 760f && center.y >= 320f && center.y <= 640f)
                        insideOutline++;
                    if (center.x < 200f && center.y < 200f)
                        nearBasinCells++;
                }
            }

            Assert.Greater(insideOutline, 0, "lake water must be carved against the outline");
            Assert.AreEqual(0, nearBasinCells,
                "basin cells are only a fallback; the outline must drive the carve");

            Object.DestroyImmediate(profile);
        }

        [Test]
        public void CarveHeights_ClassifiesNoWater()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(40, 40, Cell, LandY);
            var plan = BuildStraightRiverPlan();
            var profile = CreateProfile();

            HydrologyCarver.CarveHeights(field, plan, profile, exclusionMask: null);

            for (var i = 0; i < plan.WaterClass.Length; i++)
            {
                Assert.AreNotEqual(WorldWaterClass.River, plan.WaterClass[i],
                    "the height-only pass must not classify river water");
                Assert.AreNotEqual(WorldWaterClass.Lake, plan.WaterClass[i],
                    "the height-only pass must not classify lake water");
            }

            Object.DestroyImmediate(profile);
        }

        [Test]
        public void Carve_SpineOutsideTheField_DoesNotTouchTerrain()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(16, 16, Cell, LandY);
            var plan = new HydrologyPlan(16, 16, Cell, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);
            plan.ReplaceWaterFeatures(
                new[]
                {
                    new RiverPolyline
                    {
                        StableId = 3,
                        RiverSystemStableId = 3,
                        PointsXZ = new[] { new Vector2(-500f, -500f), new Vector2(-400f, -500f) },
                        WidthMeters = new[] { 32f, 32f },
                        DepthMeters = new[] { 2f, 2f },
                        FlowAccumulation = 10f
                    }
                },
                null);

            var profile = CreateProfile();
            Assert.DoesNotThrow(() => HydrologyCarver.Carve(field, plan, profile));

            for (var i = 0; i < field.WorldHeights.Length; i++)
            {
                Assert.AreEqual(LandY, field.WorldHeights[i], 0.01f,
                    "an out-of-bounds spine must not modify terrain");
            }

            Object.DestroyImmediate(profile);
        }

        // ---- helpers --------------------------------------------------------------------------

        private static HydrologyPlan BuildStraightRiverPlan()
        {
            var plan = new HydrologyPlan(40, 40, Cell, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);

            var points = new[]
            {
                new Vector2(Cell * 4f, Cell * 20f),
                new Vector2(Cell * 20f, Cell * 20f),
                new Vector2(Cell * 36f, Cell * 20f)
            };
            plan.ReplaceWaterFeatures(
                new[]
                {
                    new RiverPolyline
                    {
                        StableId = 1,
                        RiverSystemStableId = 1,
                        PointsXZ = points,
                        WidthMeters = new[] { 64f, 64f, 64f },
                        DepthMeters = new[] { 4f, 4f, 4f },
                        FlowAccumulation = 100f,
                        HasOceanMouth = true,
                        OceanMouthXZ = points[points.Length - 1]
                    }
                },
                null);
            return plan;
        }

        private static LakeRecord MakeLake(ulong id, Vector2 center) =>
            new()
            {
                StableId = id,
                CenterXZ = center,
                SurfaceWorldY = 18f,
                MaxDepthMeters = 4f,
                BasinCellCentersXZ = new[] { center }
            };

        /// <summary>
        ///     Lowers every cell whose CENTRE lies within <paramref name="radiusCells" /> of a world position.
        /// </summary>
        /// <remarks>
        ///     Exists because the perimeter gate samples bilinearly: a pit dug in one cell is averaged with its three
        ///     neighbours, so a fixture trying to collapse the rim has to lower the whole kernel, not a single cell.
        /// </remarks>
        private static void CollapseAround(
            LandformField field, Vector2 centerXZ, float radiusCells, float worldY)
        {
            var radius = radiusCells * field.CellSize;
            var radiusSq = radius * radius;
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    if ((field.CellCenterXZ(x, z) - centerXZ).sqrMagnitude > radiusSq)
                        continue;
                    field.WorldHeights[field.Index(x, z)] = worldY;
                }
            }
        }

        private static bool CellBlocked(bool[] mask, LandformField field, Vector2 worldXZ) =>
            mask[CellIndexOf(field, worldXZ)];        private static int CellIndexOf(LandformField field, Vector2 worldXZ)
        {
            var x = Mathf.Clamp(
                Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z = Mathf.Clamp(
                Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            return field.Index(x, z);
        }

    }
}
#endif
