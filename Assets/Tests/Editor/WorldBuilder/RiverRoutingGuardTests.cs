#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Pins the two guards that took the live carve from 1197 footprint failures to 2 - that a river cannot descend a
    /// cliff, and that the precision overlay can say whether its envelope reached a sample - plus the omit-on-failure
    /// contract that goes with them.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY A CLIFF IS A REFUSAL AND NOT A DETOUR. A downhill-only cost model cannot see a cliff at all, and
    ///     allowing a route over one is what produced a chasm: because the water surface must be non-increasing
    ///     downstream, crossing a cliff pins the upper control to the level below it and the carve then has to
    ///     excavate through everything in between. Measured on seed 1 - a course that stepped 700 m down a wall put
    ///     its water at 90 m under an 800 m plateau and dug 712 m of rock.
    ///     </para>
    ///     <para>
    ///     A waterfall is AUTHORED, never generated, so a generated course that would have to fall off a cliff is
    ///     refused and the river omitted with a diagnostic - not approximated.
    ///     </para>
    /// </remarks>
    public sealed class RiverRoutingGuardTests
    {
        private const int Side = 64;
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

        private static RiverRouteRequest BuildRequest(
            LandformField field, HydrologyProfile profile, bool[] oceanMask) =>
            new(
                field,
                profile,
                oceanMask,
                new bool[Side * Side],
                new bool[Side * Side],
                null,
                profile.RiverWidthMeters * 0.5f,
                profile.CarveShoulderWidthMeters,
                profile.SeaLevelWorldY,
                profile.SeaLevelWorldY + profile.MaxWaterSurfaceElevationAboveSeaMeters,
                WorldMapBoundaryLayout.AllOcean);

        /// <summary>A flat plateau at <paramref name="plateauY" /> dropping to sea level in ONE cell step.</summary>
        private static LandformField BuildCliffField(out bool[] oceanMask, float plateauY)
        {
            var field = new LandformField(Side, Side, Cell, Vector2.zero);
            oceanMask = new bool[Side * Side];
            const int CliffColumn = 30;
            for (var z = 0; z < Side; z++)
            {
                for (var x = 0; x < Side; x++)
                {
                    var y = x < CliffColumn ? plateauY : -2f;
                    field.SetHeight(x, z, y);
                    oceanMask[field.Index(x, z)] = y <= SeaLevel;
                }
            }

            return field;
        }

        [Test]
        public void Route_RefusesAWorldWhoseOnlyDescentIsACliff()
        {
            var field = BuildCliffField(out var oceanMask, plateauY: 800f);
            var profile = BuildProfile();

            // The plateau is flat and the low ground is flat; the ONLY way down is one cell step of 800 m. Every
            // eastward step off the plateau therefore exceeds the cascade limit, and the cliff cells themselves are
            // hard obstacles, so no course exists.
            var routed = HydrologyRiverRouter.TryRoute(
                BuildRequest(field, profile, oceanMask), out var route, out var error);

            Assert.IsFalse(routed, "a world whose only descent is a cliff must produce no route");
            Assert.IsNotEmpty(error, "and it must say why, rather than failing silently");
            Assert.IsNull(route.Points, "no course may be returned alongside a refusal");
        }

        [Test]
        public void Route_AllowsASteepDescentThatStaysUnderTheCascadeLimit()
        {
            // The counterpart to the refusal: a genuinely steep river is still a river. This one falls 14.4 m per
            // 15 m cell, comfortably inside the 25 m cascade limit, so the guard must not block it.
            var field = new LandformField(Side, Side, Cell, Vector2.zero);
            var oceanMask = new bool[Side * Side];
            for (var z = 0; z < Side; z++)
            {
                for (var x = 0; x < Side; x++)
                {
                    var y = Mathf.Lerp(900f, -10f, x / (float)(Side - 1));
                    field.SetHeight(x, z, y);
                    oceanMask[field.Index(x, z)] = y <= SeaLevel;
                }
            }

            var profile = BuildProfile();
            var routed = HydrologyRiverRouter.TryRoute(
                BuildRequest(field, profile, oceanMask), out var route, out var error);

            Assert.IsTrue(routed, error);
            Assert.IsTrue(route.HasOceanMouth, "the course must reach the sea");

            // And it must obey the limit it was allowed through under.
            var limit = profile.RouteMaxStepDropMeters;
            for (var i = 1; i < route.Points.Length - 1; i++)
            {
                var drop = LandformFieldSampling.SampleBilinear(
                               field, route.Points[i - 1].x, route.Points[i - 1].y) -
                           LandformFieldSampling.SampleBilinear(
                               field, route.Points[i].x, route.Points[i].y);
                Assert.LessOrEqual(
                    drop, limit + 0.5f,
                    "a routed step may not fall further than the cascade limit, at control " + i);
            }
        }

        [Test]
        public void Overlay_ReportsWhetherItsEnvelopeReachedASample()
        {
            // Without this flag the only way to ask "did the overlay cut somewhere it should not have" is to measure
            // distance to whichever segment the caller happened to be looking at - and a dense course means a
            // NEIGHBOURING station's trench legitimately reaches points far outside that station's own shoulder. The
            // flag is what makes the claim checkable.
            const int side = 40;
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(side, side, Cell, 30f);
            var profile = BuildProfile();

            var row = side / 2;
            var points = new List<Vector2>();
            for (var x = 2; x < side - 2; x++)
                points.Add(new Vector2((x + 0.5f) * Cell, (row + 0.5f) * Cell));
            var widths = new float[points.Count];
            for (var i = 0; i < widths.Length; i++)
                widths[i] = profile.RiverWidthMeters;

            var river = new RiverPolyline
            {
                StableId = 0x47554152440001UL,
                RiverSystemStableId = 0x47554152440001UL,
                Kind = RiverKind.MainStem,
                PointsXZ = points.ToArray(),
                WidthMeters = widths,
                DepthMeters = widths,
                HasOceanMouth = true,
                OceanMouthXZ = points[points.Count - 1]
            };

            var plan = WorldBuilderTestFixtures.CreateWaterPlan(side, side, Cell, new[] { river });
            var footprint = plan.EnsureFootprintPlan(profile, InlandWaterFootprintOptions.Default, field);
            var overlay = InlandWaterHeightmapOverlay.Build(
                field,
                (float[])field.WorldHeights.Clone(),
                footprint,
                profile,
                plan,
                null,
                300f,
                Vector2.zero,
                1.953125f);
            Assert.IsNotNull(overlay, "the river must produce an overlay");

            var onCourse = points[points.Count / 2];
            overlay.Resolve(onCourse.x, onCourse.y, 30f, out var onCourseInEnvelope);
            Assert.IsTrue(onCourseInEnvelope, "the course centreline is inside the envelope by definition");

            // 150 m clear of the course - well outside the 44 m envelope, and still INSIDE the 600 m field, so this
            // exercises the envelope test rather than the out-of-field early return.
            var farXZ = new Vector2(onCourse.x, onCourse.y + 150f);
            var far = overlay.Resolve(farXZ.x, farXZ.y, 30f, out var farInEnvelope);
            Assert.IsFalse(farInEnvelope, "150 m off the course is outside every segment's envelope");
            Assert.AreEqual(30f, far, 0.001f, "and outside its envelope the overlay must not change the height");
        }
    }
}
#endif
