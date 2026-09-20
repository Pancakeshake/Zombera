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
            WorldMapBoundaryLayout? boundary = null)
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
                boundary ?? WorldMapBoundaryLayout.AllOcean);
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

        [Test]
        public void Route_KeepsTheWaterSurfaceNonIncreasingDownstreamAndWithinTheGrade()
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
            var grade = profile.MaxDownstreamGrade;
            for (var i = 0; i < points.Count - 1; i++)
            {
                var drop = points[i].SurfaceWorldY - points[i + 1].SurfaceWorldY;
                Assert.GreaterOrEqual(drop, -0.01f, "water must never run uphill at control " + i);
                var step = Vector2.Distance(points[i].CenterXZ, points[i + 1].CenterXZ);
                Assert.LessOrEqual(drop, grade * step + 0.05f,
                    "the surface may not fall faster than the configured grade at control " + i);
            }

            Assert.AreEqual(SeaLevel, points[points.Count - 1].SurfaceWorldY, 0.01f,
                "the mouth must be solved to exact sea level");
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
