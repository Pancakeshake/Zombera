#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Pins the whole-course river router: that it is deterministic, that it descends to a real coastline, that it
    /// keeps the swept trench clear of pads and mountains, and that a course which cannot reach the sea is OMITTED
    /// rather than approximated.
    /// </summary>
    public sealed class HydrologyRiverRouterTests
    {
        private const int Side = 64;
        private const float Cell = 15f;
        private const float SeaLevel = 0f;
        private const float HighGround = 120f;
        private const float LowGround = -20f;

        private readonly List<Object> _created = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _created.Count; i++)
                Object.DestroyImmediate(_created[i]);
            _created.Clear();
        }

        /// <summary>
        ///     A field that falls steadily from west to east and crosses sea level, so the ocean mask's frontier is a
        ///     real north-south coastline in the middle of the map rather than a map edge.
        /// </summary>
        private LandformField BuildSlope(out bool[] oceanMask)
        {
            var field = new LandformField(Side, Side, Cell, Vector2.zero);
            oceanMask = new bool[Side * Side];
            for (var z = 0; z < Side; z++)
            {
                for (var x = 0; x < Side; x++)
                {
                    var y = Mathf.Lerp(HighGround, LowGround, x / (float)(Side - 1));
                    field.SetHeight(x, z, y);
                    oceanMask[field.Index(x, z)] = y <= SeaLevel;
                }
            }

            return field;
        }

        private HydrologyProfile BuildProfile()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(
                seaLevel: SeaLevel,
                maxRiverLandElevationAboveSeaMeters: 950f);
            _created.Add(profile);
            return profile;
        }

        private RiverRouteRequest BuildRequest(
            LandformField field,
            HydrologyProfile profile,
            bool[] oceanMask,
            bool[] padCore = null,
            bool[] padApron = null,
            Vector2[] authoredCourse = null,
            WorldMapBoundaryLayout? boundary = null,
            Rect? mouthBounds = null,
            Rect? requiredTransitBounds = null)
        {
            var padMask = padCore ?? new bool[Side * Side];
            return new RiverRouteRequest(
                field,
                profile,
                oceanMask,
                padMask,
                padApron ?? new bool[Side * Side],
                authoredCourse,
                profile.RiverWidthMeters * 0.5f,
                profile.CarveShoulderWidthMeters,
                profile.SeaLevelWorldY,
                profile.SeaLevelWorldY + profile.MaxWaterSurfaceElevationAboveSeaMeters,
                boundary ?? WorldMapBoundaryLayout.AllOcean,
                0f,
                mouthBounds,
                requiredTransitBounds);
        }

        [Test]
        public void Route_IsDenseAndDescendsToTheCoastRatherThanBeingATwoPointDiagonal()
        {
            var field = BuildSlope(out var oceanMask);
            var profile = BuildProfile();

            Assert.IsTrue(
                HydrologyRiverRouter.TryRoute(BuildRequest(field, profile, oceanMask), out var route, out var error),
                error);

            // The placeholder this replaced emitted exactly two points, corner to corner. A routed course is
            // resampled at no more than one planning cell between controls, because the carver stamps a disc per
            // control and a longer gap leaves the bed undug.
            Assert.Greater(route.Points.Length, 20, "a routed course is resampled, not a two-point diagonal");
            // The LAND course must be resampled at no more than one planning cell between controls. The final
            // segment is deliberately exempt: it is the one-rendered-half-width ocean overlap the mouth appends, so
            // its length is half the river's width rather than a cell.
            var maximumSpacing = 0f;
            for (var i = 1; i < route.Points.Length - 1; i++)
                maximumSpacing = Mathf.Max(maximumSpacing, Vector2.Distance(route.Points[i - 1], route.Points[i]));
            Assert.LessOrEqual(maximumSpacing, Cell * 1.01f, "controls must be within one hydrology cell of each other");

            Assert.IsTrue(route.HasOceanMouth, "the routed course must reach the sea");
            Assert.Greater(route.LengthMeters, 400f, "the course must actually cross the map");
        }

        [Test]
        public void Route_IsDeterministicForTheSameWorld()
        {
            var field = BuildSlope(out var oceanMask);
            var profile = BuildProfile();
            var request = BuildRequest(field, profile, oceanMask);

            Assert.IsTrue(HydrologyRiverRouter.TryRoute(request, out var first, out var firstError), firstError);
            Assert.IsTrue(HydrologyRiverRouter.TryRoute(request, out var second, out var secondError), secondError);

            // The result feeds the world fingerprint that decides whether a build mutates the scene, so an unstable
            // route would show up as a rebuild that never converges.
            CollectionAssert.AreEqual(first.Points, second.Points, "same world, different route");
            Assert.AreEqual(first.MouthXZ, second.MouthXZ, "same world, different mouth");
        }

        [Test]
        public void Route_TargetedCoastUsesAPlannedSourceAndReachesTheRequestedCorridor()
        {
            var field = BuildSlope(out var oceanMask);
            var profile = BuildProfile();
            var source = new Vector2(435f, 670f);
            var mouth = new Rect(790f, 600f, 50f, 145f);
            var transit = new Rect(535f, 610f, 160f, 100f);
            var course = new[] { source, transit.center, mouth.center };
            var request = BuildRequest(field, profile, oceanMask, authoredCourse: course,
                mouthBounds: mouth, requiredTransitBounds: transit);

            Assert.IsTrue(HydrologyRiverRouter.TryRoute(request, out var route, out var error), error);
            Assert.AreEqual(source, route.Points[0]);
            Assert.IsTrue(mouth.Contains(route.MouthXZ));
            Assert.IsTrue(System.Array.Exists(route.Points, transit.Contains));

            var unavailableMouth = new Rect(70f, 600f, 70f, 150f);
            var unavailable = BuildRequest(field, profile, oceanMask, authoredCourse: course,
                mouthBounds: unavailableMouth, requiredTransitBounds: transit);
            Assert.IsFalse(HydrologyRiverRouter.TryRoute(unavailable, out _, out _));
        }

        /// <summary>
        ///     A course that falls steadily still has to be a real gradient: every control below the mouth is water
        ///     running uphill into the sea, which is what the old placeholder's dry-land mouth produced.
        /// </summary>
        [Test]
        public void Route_MouthSitsOnTheCoastlineAtSeaLevelWithAnOverlapControlInsideTheOcean()
        {
            var field = BuildSlope(out var oceanMask);
            var profile = BuildProfile();

            Assert.IsTrue(
                HydrologyRiverRouter.TryRoute(BuildRequest(field, profile, oceanMask), out var route, out var error),
                error);

            var mouthGround = LandformFieldSampling.SampleBilinear(field, route.MouthXZ.x, route.MouthXZ.y);
            Assert.AreEqual(SeaLevel, mouthGround, 0.5f, "the mouth must be resolved at the land/ocean crossing");

            // The final LAND control is the mouth; the control after it is the ocean overlap the ribbon joins on.
            var lastLand = route.Points.Length - 1;
            while (lastLand > 0 && route.InOcean[lastLand])
                lastLand--;
            Assert.IsFalse(route.InOcean[lastLand], "the mouth control must be the final one still on land");

            var overlapCell = ToCell(field, route.Points[route.Points.Length - 1]);
            Assert.IsTrue(
                oceanMask[field.Index(overlapCell.x, overlapCell.y)],
                "the terminal overlap control must lie inside the ocean mask");

            var overlapDistance = Vector2.Distance(route.Points[route.Points.Length - 1], route.MouthXZ);
            Assert.AreEqual(profile.RiverWidthMeters * 0.5f, overlapDistance, 1.5f,
                "the overlap must be one rendered half-width of course inside the sea");
        }

        [Test]
        public void Route_ClearsTheSweptRibbonOfAPadCorePlacedAcrossIt()
        {
            var field = BuildSlope(out var oceanMask);
            var profile = BuildProfile();

            // A pad straddling the natural straight course west of the coast, so the route has to move.
            var pad = new CityFlattenPad(new Rect(300f, 0f, 150f, 200f), 50f) { HydrologyPruneMarginMeters = 16f };
            var pads = new[] { pad };
            var padCore = HydrologyPadProtection.BuildMask(
                field, pads, 0f, HydrologyPadProtection.PadFootprint.Core);

            Assert.IsTrue(
                HydrologyRiverRouter.TryRoute(
                    BuildRequest(field, profile, oceanMask, padCore: padCore), out var route, out var error),
                error);

            // The promise is about the SWEPT RIBBON, not the centreline: the bank is part of what the river digs, so
            // a route that only cleared the centreline would put the pad boundary inside the bank.
            var sweptRadius = profile.RiverWidthMeters * 0.5f + profile.CarveShoulderWidthMeters;
            var closest = float.MaxValue;
            for (var i = 0; i < route.Points.Length; i++)
            {
                for (var z = 0; z < Side; z++)
                {
                    for (var x = 0; x < Side; x++)
                    {
                        if (!padCore[field.Index(x, z)])
                            continue;
                        closest = Mathf.Min(closest, Vector2.Distance(route.Points[i], field.CellCenterXZ(x, z)));
                    }
                }
            }

            Assert.Greater(closest, sweptRadius - 5f,
                "every control must keep the whole swept trench clear of the pad core");
            Assert.Greater(closest, 1f, "the route must have been obstructed, or the test proves nothing");
        }

        /// <summary>
        ///     A terrain-following surface is NOT graded, and these are the two bounds that replace the grade: the
        ///     level may never float above the ground it occupies, and it may never sit more than the ditch depth
        ///     below it. The second bound is the one that keeps the carve shallow.
        /// </summary>
        /// <remarks>
        ///     THIS TEST USED TO ASSERT THE OPPOSITE - that the surface is non-increasing downstream and never falls
        ///     faster than the profile grade. That is the contract for a GRADED surface (<c>FollowTerrain</c> off),
        ///     and it cannot also hold for one that follows the terrain, because the ground climbs and falls at its
        ///     own rate. Clamping the level to the grade is exactly what excavated the chasms this work removed:
        ///     measured on seed 1, a 45.23 m cut at the opening edge through a channel the profile describes as 5 m
        ///     deep, and a level standing 55.03 m ABOVE its own ground where the land dipped. So the grade bound is
        ///     gone from the product and must not be asserted here either - a rise is legal now.
        /// </remarks>
        [Test]
        public void Route_TerrainFollowingSurface_StaysWithinTheDitchAndNeverFloatsAboveTheGround()
        {
            var field = BuildSlope(out var oceanMask);
            var profile = BuildProfile();

            Assert.IsTrue(
                HydrologyRiverRouter.TryRoute(BuildRequest(field, profile, oceanMask), out var route, out var error),
                error);

            var river = new RiverPolyline
            {
                StableId = 0x515745525459,
                RiverSystemStableId = 0x515745525459,
                Kind = RiverKind.MainStem,
                PointsXZ = route.Points,
                WidthMeters = Filled(route.Points.Length, profile.RiverWidthMeters),
                DepthMeters = Filled(route.Points.Length, profile.MaxRiverDepthMeters),
                HasOceanMouth = route.HasOceanMouth,
                OceanMouthXZ = route.MouthXZ,
                InOceanAtPoint = route.InOcean
            };

            var plan = WorldBuilderTestFixtures.CreateWaterPlan(Side, Side, Cell, new[] { river });
            var footprint = plan.EnsureFootprintPlan(profile, InlandWaterFootprintOptions.Default, field);
            Assert.IsTrue(footprint.TryGetRiverRuns(river.StableId, out var runs), "the routed river must produce a run");

            var points = runs[0].Points;
            var ditch = profile.DitchDepthMeters;
            var deepest = float.NegativeInfinity;
            var highest = float.NegativeInfinity;
            var checkedControls = 0;
            for (var i = 0; i < points.Count; i++)
            {
                // Ocean-overlap controls are SEA, not river: they are pinned to exact sea level by the solve and the
                // ditch rule deliberately does not apply to them.
                if (points[i].InOceanOverlap || points[i].CarveSkipped)
                    continue;

                var ground = LowestGroundInHalfCell(field, points[i].CenterXZ);
                deepest = Mathf.Max(deepest, ground - points[i].SurfaceWorldY);
                highest = Mathf.Max(highest, points[i].SurfaceWorldY - ground);
                checkedControls++;
            }

            Assert.Greater(checkedControls, 0, "the test must have checked something, or it proves nothing");

            // THE BOUND THAT KEEPS THE CARVE SHALLOW. The level is the lowest ground the control occupies, less the
            // ditch depth, so it can never be dug deeper than the ditch - which is the property that replaced the
            // grade clamp. Measured before this bound existed, on seed 1: a 45.23 m cut through a 5 m ditch.
            //
            // The allowance is for passes that run AFTER the solve - ribbon repair and the waterline fit may lower a
            // level a little, and on this 95%-slope fixture the worst such correction measured 1.11 m. It is held
            // small on purpose: it must stay far below the chasm this assertion exists to catch, so 2 m against a
            // 45 m failure is the whole discrimination.
            const float PostSolveRepairAllowanceMeters = 2f;
            Assert.LessOrEqual(deepest, ditch + PostSolveRepairAllowanceMeters,
                "the level may never sit deeper than the ditch below its own ground; a larger value is a chasm, " +
                "not a channel. Deepest was " + deepest.ToString("F2") + " m against a " + ditch.ToString("F2") +
                " m ditch.");

            // AND THE BOUND THAT KEEPS IT IN THE GROUND. A follower cannot rise above the lowest ground it occupies,
            // because the level IS that ground less a non-negative ditch.
            Assert.LessOrEqual(highest, 0.01f,
                "the water may never sit above the lowest ground it occupies. Highest was " +
                highest.ToString("F2") + " m.");

            Assert.AreEqual(SeaLevel, points[points.Count - 1].SurfaceWorldY, 0.01f,
                "the mouth must be solved to exact sea level");
        }

        /// <summary>
        ///     The lowest ground in a HALF-CELL disc of cell centres around a position, reproducing
        ///     <c>InlandWaterFootprintPlan.SampleCenterlineGround</c>.
        /// </summary>
        /// <remarks>
        ///     A reconstruction, because that method is private to the plan - and kept EXACT on purpose. The level
        ///     solve is required to take this value less the ditch depth, so a tolerance wide enough to hide a wrong
        ///     reconstruction would also be wide enough to pass a chasm, which is the one thing this test exists to
        ///     catch. Measured on this fixture, which slopes at roughly 95%: the half-cell minimum stands about 7 m
        ///     ABOVE the bilinear sample at the control's own centre, so sampling the centre instead would report a
        ///     ~2 m float on a surface that is in fact exactly right.
        /// </remarks>
        private static float LowestGroundInHalfCell(LandformField field, Vector2 centerXZ)
        {
            var radius = field.CellSize * 0.5f;
            var minY = float.MaxValue;
            var minX = Mathf.FloorToInt((centerXZ.x - radius - field.OriginXZ.x) / field.CellSize);
            var maxX = Mathf.CeilToInt((centerXZ.x + radius - field.OriginXZ.x) / field.CellSize);
            var minZ = Mathf.FloorToInt((centerXZ.y - radius - field.OriginXZ.y) / field.CellSize);
            var maxZ = Mathf.CeilToInt((centerXZ.y + radius - field.OriginXZ.y) / field.CellSize);
            var radiusSq = radius * radius;

            for (var z = minZ; z <= maxZ; z++)
            {
                if (z < 0 || z >= field.Height)
                    continue;
                for (var x = minX; x <= maxX; x++)
                {
                    if (x < 0 || x >= field.Width)
                        continue;
                    var cell = field.CellCenterXZ(x, z);
                    if ((cell - centerXZ).sqrMagnitude > radiusSq)
                        continue;
                    minY = Mathf.Min(minY, field.WorldHeights[z * field.Width + x]);
                }
            }

            return minY == float.MaxValue
                ? LandformFieldSampling.SampleBilinear(field, centerXZ.x, centerXZ.y)
                : minY;
        }

        [Test]
        public void Route_WithoutAnOceanFrontierIsRefusedWithADiagnostic()
        {
            var field = new LandformField(Side, Side, Cell, Vector2.zero);
            for (var z = 0; z < Side; z++)
            {
                for (var x = 0; x < Side; x++)
                    field.SetHeight(x, z, 40f);
            }

            var profile = BuildProfile();
            var dryOceanMask = new bool[Side * Side];

            // A river that cannot reach the sea is OMITTED. Shipping one that stops in a field is exactly how the
            // placeholder's dry-land mouth survived as long as it did.
            Assert.IsFalse(
                HydrologyRiverRouter.TryRoute(
                    BuildRequest(field, profile, dryOceanMask), out _, out var error),
                "a world with no ocean frontier must not produce a route");
            StringAssert.Contains("ocean frontier", error);
        }

        [Test]
        public void Route_ThroughAMountainWallEdgeIsRefusedRatherThanEndingOnTheWall()
        {
            var field = BuildSlope(out var oceanMask);
            var profile = BuildProfile();

            // Every edge is a mountain wall, so the coastline in the middle of the map is the only way out and the
            // guard band must not be mistaken for it.
            var boundary = WorldMapBoundaryLayout.AllMountains;
            Assert.IsTrue(
                HydrologyRiverRouter.TryRoute(
                    BuildRequest(field, profile, oceanMask, boundary: boundary), out var route, out var error),
                error);

            for (var i = 0; i < route.Points.Length; i++)
            {
                var cell = ToCell(field, route.Points[i]);
                Assert.Greater(cell.x, 1, "no control may stand in the western mountain guard band");
                Assert.Less(cell.x, Side - 2, "no control may stand in the eastern mountain guard band");
            }
        }

        private static float[] Filled(int count, float value)
        {
            var values = new float[count];
            for (var i = 0; i < count; i++)
                values[i] = value;
            return values;
        }

        private static Vector2Int ToCell(LandformField field, Vector2 worldXZ) => new(
            Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize),
            Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize));
    }
}
#endif
