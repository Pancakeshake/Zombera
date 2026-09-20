#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Ocean;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// The owned river-course authoring component: identity stability, control-point reading, mouth-first reversal and
    /// degenerate-course rejection.
    /// </summary>
    /// <remarks>
    ///     Replaces the removed backend's spline-source tests. The authored DATA contract is unchanged - a course is an
    ///     ordered list of controls with a width, a depth, a waterfall flag and a water level - but it is now authored
    ///     directly on the component instead of being read out of a third-party spline hierarchy, so the tests drive
    ///     <see cref="WorldRiverCourseSource"/> itself.
    /// </remarks>
    public sealed class WorldRiverCourseSourceTests
    {
        private GameObject _host;

        [TearDown]
        public void TearDown()
        {
            if (_host != null)
                Object.DestroyImmediate(_host);
            _host = null;
        }

        private WorldRiverCourseSource CreateSource()
        {
            _host = new GameObject("WaterAuthoringSet");
            return _host.AddComponent<WorldRiverCourseSource>();
        }

        [Test]
        public void SourceGuid_IsAssignedOnceAndNeverReassigned()
        {
            var source = CreateSource();
            source.EnsureGuid();
            var first = source.SourceGuid;

            Assert.IsFalse(string.IsNullOrEmpty(first));
            source.EnsureGuid();
            Assert.AreEqual(first, source.SourceGuid, "Re-ensuring must never re-identify a source.");
        }

        [Test]
        public void BuildRiverCourses_ReadsOneCoursePerAuthoredCourse()
        {
            var source = CreateSource();
            var course = source.AddCourse("Main stem", closed: false);
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(0f, 5f, 0f), 40f, 2f));
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(200f, 4f, 0f), 40f, 2f));

            var courses = source.BuildRiverCourses();

            Assert.AreEqual(1, courses.Count);
            Assert.AreEqual(2, courses[0].PointsXZ.Length);
            Assert.AreEqual(5f, courses[0].SurfaceWorldYMeters[0], 1e-3f, "Position Y is the authored water level.");
            Assert.AreEqual(40f, courses[0].WidthMeters[0], 1e-3f);
            Assert.AreEqual(2f, courses[0].DepthMeters[0], 1e-3f);
            Assert.AreEqual(source.SourceGuid, courses[0].SourceGuid);
            Assert.AreEqual(0, courses[0].SplineIndex);
        }

        [Test]
        public void BuildRiverCourses_ReversesAMouthFirstCourse()
        {
            var source = CreateSource();
            var course = source.AddCourse("Mouth first", closed: false);
            course.PointsAreMouthFirst = true;
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(0f, 5f, 0f), 40f, 2f));
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(200f, 4f, 0f), 40f, 2f));

            var courses = source.BuildRiverCourses();

            // Reversed so the result runs upstream to downstream, which is what the router and renderer expect.
            Assert.AreEqual(200f, courses[0].PointsXZ[0].x, 1e-3f, "The mouth is last in the authored list.");
            Assert.AreEqual(0f, courses[0].PointsXZ[1].x, 1e-3f);
            Assert.AreEqual(4f, courses[0].SurfaceWorldYMeters[0], 1e-3f, "Levels reverse with the points.");
        }

        [Test]
        public void BuildRiverCourses_LeavesWaterfallsEmptyWhenNoneIsMarked()
        {
            var source = CreateSource();
            var course = source.AddCourse("Flat", closed: false);
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(0f, 5f, 0f), 40f, 2f));
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(100f, 5f, 0f), 40f, 2f));

            Assert.IsEmpty(
                source.BuildRiverCourses()[0].Waterfall,
                "No marked waterfall must read as 'declares none', not as 'every point is one'.");
        }

        [Test]
        public void BuildRiverCourses_CarriesAMarkedWaterfall()
        {
            var source = CreateSource();
            var course = source.AddCourse("Cascade", closed: false);
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(0f, 5f, 0f), 40f, 2f));
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(100f, 1f, 0f), 40f, 2f, waterfall: true));

            var waterfall = source.BuildRiverCourses()[0].Waterfall;
            Assert.AreEqual(2, waterfall.Length);
            Assert.IsFalse(waterfall[0]);
            Assert.IsTrue(waterfall[1]);
        }

        [Test]
        public void BuildRiverCourses_SkipsAnInvalidCourseWithoutDroppingTheRest()
        {
            var source = CreateSource();
            var tooShort = source.AddCourse("Too short", closed: false);
            tooShort.MutablePoints.Add(new AuthoredWaterPoint(Vector3.zero, 40f, 2f));

            var valid = source.AddCourse("Valid", closed: false);
            valid.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(0f, 5f, 0f), 40f, 2f));
            valid.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(50f, 5f, 0f), 40f, 2f));

            var courses = source.BuildRiverCourses();

            Assert.AreEqual(1, courses.Count, "One bad course must not remove the others.");
            Assert.AreEqual(1, courses[0].SplineIndex, "The survivor keeps its authored index as its identity.");
        }

        [Test]
        public void BuildRiverCourses_ReturnsEmptyWhenNothingIsAuthored()
        {
            var source = CreateSource();
            Assert.IsEmpty(
                source.BuildRiverCourses(),
                "An empty source authors no rivers, which is different from 'no source configured'.");
        }

        [Test]
        public void BuildRiverCourses_UsesFallbackWidthAndDepthWhenUnauthored()
        {
            var source = CreateSource();
            source.FallbackWidthMeters = 33f;
            source.FallbackDepthMeters = 3.5f;
            var course = source.AddCourse("Fallbacks", closed: false);
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(0f, 0f, 0f), 0f, 0f));
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(80f, 0f, 0f), 0f, 0f));

            var built = source.BuildRiverCourses()[0];
            Assert.AreEqual(33f, built.WidthMeters[0], 1e-3f);
            Assert.AreEqual(3.5f, built.DepthMeters[0], 1e-3f);
        }

        [Test]
        public void BuildRiverCourses_ClonesTheAuthoredPoints()
        {
            var source = CreateSource();
            var course = source.AddCourse("Cloned", closed: false);
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(0f, 0f, 0f), 10f, 2f));
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(60f, 0f, 0f), 10f, 2f));

            var built = source.BuildRiverCourses()[0];
            var originalX = built.PointsXZ[0].x;
            built.PointsXZ[0] = new Vector2(999f, 999f);

            Assert.AreEqual(originalX, source.BuildRiverCourses()[0].PointsXZ[0].x, 1e-3f,
                "Reading must not let a caller mutate the authored data.");
        }

        [Test]
        public void Validate_RejectsAClosedCourseWithTooFewControls()
        {
            var course = new AuthoredWaterCourseData { Closed = true };
            course.MutablePoints.Add(new AuthoredWaterPoint(Vector3.zero, 10f, 2f));
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(10f, 0f, 0f), 10f, 2f));

            var reasons = new List<string>();
            Assert.IsFalse(course.Validate(reasons), "A closed course needs at least three controls.");
            Assert.IsNotEmpty(reasons);
        }

        [Test]
        public void Validate_RejectsACourseWithNoHorizontalExtent()
        {
            var course = new AuthoredWaterCourseData();
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(5f, 0f, 5f), 10f, 2f));
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(5f, 0f, 5f), 10f, 2f));

            Assert.IsFalse(course.Validate(new List<string>()));
        }

        [Test]
        public void Validate_RejectsANonFinitePosition()
        {
            var course = new AuthoredWaterCourseData();
            course.MutablePoints.Add(new AuthoredWaterPoint(Vector3.zero, 10f, 2f));
            course.MutablePoints.Add(new AuthoredWaterPoint(new Vector3(float.NaN, 0f, 0f), 10f, 2f));

            Assert.IsFalse(course.Validate(new List<string>()));
        }

        [Test]
        public void AuthoredPoint_FallsBackWhenWidthOrDepthIsUnauthored()
        {
            var point = new AuthoredWaterPoint(new Vector3(1f, 2f, 3f), widthMeters: 0f, depthMeters: 0f);

            Assert.AreEqual(40f, point.ResolveWidth(40f), 1e-3f);
            Assert.AreEqual(4f, point.ResolveDepth(4f), 1e-3f);
            // A depth below the minimum a river bed may be is clamped rather than honoured.
            Assert.AreEqual(0.25f, point.ResolveDepth(0.05f), 1e-3f);
        }
    }
}
#endif
