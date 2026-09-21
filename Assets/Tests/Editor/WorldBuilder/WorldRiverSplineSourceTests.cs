#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Ocean;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Spline-sampled positions to <see cref="AuthoredWaterCourse" />: the spline authoring surface's pure half.
    /// </summary>
    /// <remarks>
    ///     These exercise the sampler directly rather than through a <c>SplineContainer</c>, because that type
    ///     exposes no public API to add a spline - a container-based test could only be written by writing its
    ///     private serialized list through a <c>SerializedObject</c>, which would pin the test to a package
    ///     internal. The MonoBehaviour that reads real splines is a thin adapter over exactly these methods.
    /// </remarks>
    public sealed class WorldRiverSplineSourceTests
    {
        [Test]
        public void ResolveSegments_KeepsControlsWithinTheSpacing()
        {
            // 600 m at a 60 m ceiling is ten segments; anything less would leave a 100 m+ gap between controls.
            Assert.AreEqual(10, WorldRiverCourseSampler.ResolveSegments(600f, 60f));
        }

        [Test]
        public void ResolveSegments_ClampsBothEnds()
        {
            // A short course cannot drop below the floor, which exists because a CLOSED course samples one point per
            // segment and three distinct vertices are the minimum a lake ring can be.
            Assert.AreEqual(WorldRiverCourseSampler.MinSegments, WorldRiverCourseSampler.ResolveSegments(5f, 60f));
            // A pathological spline cannot exceed the ceiling and stall a solve.
            Assert.AreEqual(WorldRiverCourseSampler.MaxSegments, WorldRiverCourseSampler.ResolveSegments(1e7f, 1f));
        }

        [Test]
        public void ResolvePointCount_ClosedCourseDropsTheRepeatedClosingSample()
        {
            // A closed course samples ONE POINT PER SEGMENT. The sample at t = 1 would land exactly on the sample at
            // t = 0, and a ring is implicitly closed - so emitting it would hand the renderer a zero-area triangle.
            var segments = 8;
            Assert.AreEqual(segments, WorldRiverCourseSampler.ResolvePointCount(segments, closed: true));

            var lastT = WorldRiverCourseSampler.ResolveT(segments - 1, segments);
            Assert.Less(lastT, 1f, "no closed-course sample may sit at t = 1, which is the first sample again");
        }

        [Test]
        public void ResolvePointCount_OpenCourseIncludesBothEnds()
        {
            Assert.AreEqual(9, WorldRiverCourseSampler.ResolvePointCount(8, closed: false));
            Assert.AreEqual(0f, WorldRiverCourseSampler.ResolveT(0, 8), 1e-6f);
            Assert.AreEqual(1f, WorldRiverCourseSampler.ResolveT(8, 8), 1e-6f, "an open course must reach its far end");
        }

        [Test]
        public void TryBuildCourse_CarriesWorldPositionsAsXZAndHeightAsTheAuthoredLevel()
        {
            var samples = new[]
            {
                new Vector3(100f, 42f, 200f),
                new Vector3(160f, 38f, 200f),
                new Vector3(220f, 35f, 200f)
            };

            var built = TryBuild(samples, closed: false, out var course);

            Assert.IsTrue(built, course == null ? "build failed" : null);
            CollectionAssert.AreEqual(
                new[] { new Vector2(100f, 200f), new Vector2(160f, 200f), new Vector2(220f, 200f) },
                course.PointsXZ,
                "the course is authored in world XZ");
            CollectionAssert.AreEqual(
                new[] { 42f, 38f, 35f },
                course.SurfaceWorldYMeters,
                "a knot's own height IS the authored water level");
        }

        [Test]
        public void TryBuildCourse_MarksAClosedCourseAsALake()
        {
            var samples = new[]
            {
                new Vector3(0f, 20f, 0f), new Vector3(100f, 20f, 0f), new Vector3(100f, 20f, 100f)
            };

            Assert.IsTrue(TryBuild(samples, closed: true, out var course));
            Assert.IsTrue(course.Closed, "a closed spline is a lake, not a river reach");
        }

        [Test]
        public void TryBuildCourse_ReversesAMouthFirstCourse()
        {
            var samples = new[]
            {
                new Vector3(0f, 10f, 0f),
                new Vector3(50f, 9f, 0f),
                new Vector3(100f, 8f, 0f)
            };

            Assert.IsTrue(
                WorldRiverCourseSampler.TryBuildCourse(
                    samples, false, "src", 0, 40f, 4f, pointsAreMouthFirst: true,
                    out var course, out _));

            // Upstream is the high end; a mouth-first course must come back ordered the other way, or the flow runs
            // backwards and the router starts tracing from the sea.
            Assert.AreEqual(100f, course.PointsXZ[0].x, 0.01f, "the first control must be the downstream end it was given last");
            Assert.AreEqual(8f, course.SurfaceWorldYMeters[0], 0.01f);
        }

        [Test]
        public void TryBuildCourse_WritesTheFallbackWidthAndDepthPerPoint()
        {
            var samples = new[] { new Vector3(0f, 0f, 0f), new Vector3(100f, 0f, 0f) };

            Assert.IsTrue(TryBuild(samples, closed: false, out var course));

            // Written per point rather than left absent: a short array reads downstream as "the source authored
            // nothing here", which is a different statement that resolves to a different default.
            Assert.AreEqual(2, course.WidthMeters.Length);
            Assert.AreEqual(2, course.DepthMeters.Length);
            CollectionAssert.AreEqual(new[] { 40f, 40f }, course.WidthMeters);
        }

        [Test]
        public void TryBuildCourse_FloorsTheDepthAtTheCarveFloor()
        {
            var samples = new[] { new Vector3(0f, 0f, 0f), new Vector3(100f, 0f, 0f) };

            Assert.IsTrue(
                WorldRiverCourseSampler.TryBuildCourse(
                    samples, false, "src", 0, 40f, 0.01f, false, out var course, out _));

            // A course cannot ask for a bed shallower than the raster can resolve, whichever branch produced the
            // number - so the FALLBACK is floored too, not just an authored value.
            Assert.GreaterOrEqual(course.DepthMeters[0], AuthoredWaterPoint.MinDepthMeters);
        }

        [Test]
        public void TryBuildCourse_DeclaresNoWaterfall()
        {
            var samples = new[] { new Vector3(0f, 0f, 0f), new Vector3(100f, 0f, 0f) };

            Assert.IsTrue(TryBuild(samples, closed: false, out var course));

            // Empty means "this reach declares none", which is distinct from an all-false array the fit would scan.
            Assert.AreEqual(0, course.Waterfall.Length);
        }

        [Test]
        public void TryBuildCourse_RejectsTooFewPoints()
        {
            var closed = new[] { new Vector3(0f, 0f, 0f), new Vector3(10f, 0f, 0f) };

            Assert.IsFalse(
                WorldRiverCourseSampler.TryBuildCourse(
                    closed, true, "src", 0, 40f, 4f, false, out var course, out var error),
                "a two-vertex ring is not a lake");
            Assert.IsNull(course);
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void TryBuildCourse_RejectsAMissingIdentity()
        {
            var samples = new[] { new Vector3(0f, 0f, 0f), new Vector3(100f, 0f, 0f) };

            // Without a GUID the generated water root could not be reconciled across a rebuild, so this is an
            // authoring fault worth naming rather than a course to hash.
            Assert.IsFalse(
                WorldRiverCourseSampler.TryBuildCourse(
                    samples, false, string.Empty, 0, 40f, 4f, false, out _, out var error));
            Assert.IsNotEmpty(error);
        }

        private static bool TryBuild(
            Vector3[] samples, bool closed, out AuthoredWaterCourse course) =>
            WorldRiverCourseSampler.TryBuildCourse(
                samples, closed, "src", 0, 40f, 4f, pointsAreMouthFirst: false,
                out course, out _);
    }
}
#endif
