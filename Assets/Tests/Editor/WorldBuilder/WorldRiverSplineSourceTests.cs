#if UNITY_EDITOR
using System.Collections.Generic;
using Crest;
using Crest.Spline;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Crest;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// The authoring reader: a designer's Crest splines must arrive as courses the rest of the pipeline can
    /// reason about, with the width and level they actually authored.
    /// </summary>
    /// <remarks>
    ///     Read-only by contract. A reader that mutated the scene would make every build differ from the one
    ///     before it, and the reconcile fingerprint would never converge.
    /// </remarks>
    public sealed class WorldRiverSplineSourceTests
    {
        private const float Radius = 40f;
        private GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null)
                Object.DestroyImmediate(_root);
            _root = null;
        }

        [Test]
        public void BuildRiverCourses_ReadsOneCoursePerSplineChild()
        {
            var source = CreateSource();
            CreateSpline("RiverA", P(0f, 5f, 0f), P(100f, 4f, 0f));
            CreateSpline("RiverB", P(0f, 5f, 200f), P(100f, 3f, 200f));

            var courses = source.BuildRiverCourses();

            Assert.AreEqual(2, courses.Count);
            Assert.AreEqual(0, courses[0].SplineIndex);
            Assert.AreEqual(1, courses[1].SplineIndex);
            Assert.AreEqual("source-guid", courses[0].SourceGuid);
        }

        [Test]
        public void BuildRiverCourses_ReadsPointOrderPositionsAndAuthoredLevels()
        {
            var source = CreateSource();
            CreateSpline("RiverA", P(10f, 30f, 20f), P(40f, 25f, 50f), P(70f, 20f, 80f));

            var course = source.BuildRiverCourses()[0];

            Assert.AreEqual(3, course.PointCount);
            CollectionAssert.AreEqual(
                new[] { new Vector2(10f, 20f), new Vector2(40f, 50f), new Vector2(70f, 80f) },
                course.PointsXZ);
            // Transform Y is the WATER LEVEL the designer placed, not the ground beneath it.
            CollectionAssert.AreEqual(new[] { 30f, 25f, 20f }, course.SurfaceWorldYMeters);
        }

        [Test]
        public void BuildRiverCourses_DerivesWidthFromTheRadiusMultiplier()
        {
            var source = CreateSource();
            var child = CreateSpline("RiverA", P(0f, 5f, 0f), P(100f, 4f, 0f));
            // radius 40 x 0.5 multiplier = a 20 m wet width, which is what the sampler halves for its half-width.
            Points(child)[1].GetComponent<SplinePointData>().RadiusMultiplier = 0.5f;

            var course = source.BuildRiverCourses()[0];

            CollectionAssert.AreEqual(new[] { Radius, Radius * 0.5f }, course.WidthMeters);
        }

        [Test]
        public void BuildRiverCourses_FallsBackToTheSourceWidthWithoutSplinePointData()
        {
            var source = CreateSource();
            source.FallbackWidthMeters = 12f;
            var child = CreateSpline("RiverA", P(0f, 5f, 0f), P(100f, 4f, 0f));
            Object.DestroyImmediate(Points(child)[0].GetComponent<SplinePointData>());

            var course = source.BuildRiverCourses()[0];

            Assert.AreEqual(12f, course.WidthMeters[0], 0.001f);
        }

        [Test]
        public void BuildRiverCourses_ReadsCarveDepthAndWaterfallsFromPointMetadata()
        {
            var source = CreateSource();
            source.FallbackDepthMeters = 3f;
            var child = CreateSpline("RiverA", P(0f, 30f, 0f), P(100f, 20f, 0f), P(200f, 19f, 0f));
            var points = Points(child);
            var metadata = points[1].gameObject.AddComponent<WorldRiverPointMetadata>();
            metadata.CarveDepthMeters = 7f;
            metadata.IsWaterfall = true;

            var course = source.BuildRiverCourses()[0];

            CollectionAssert.AreEqual(new[] { 3f, 7f, 3f }, course.DepthMeters);
            CollectionAssert.AreEqual(new[] { false, true, false }, course.Waterfall);
        }

        [Test]
        public void BuildRiverCourses_LeavesWaterfallsEmptyWhenNoneIsMarked()
        {
            var source = CreateSource();
            CreateSpline("RiverA", P(0f, 5f, 0f), P(100f, 4f, 0f));

            var course = source.BuildRiverCourses()[0];

            // Empty is "this river declares none", which must stay distinguishable from an all-false array.
            Assert.AreEqual(0, course.Waterfall.Length);
        }

        [Test]
        public void BuildRiverCourses_ReversesWhenTheSplineRunsMouthFirst()
        {
            var source = CreateSource();
            source.PointsAreMouthFirst = true;
            CreateSpline("RiverA", P(0f, 30f, 0f), P(100f, 20f, 0f));

            var course = source.BuildRiverCourses()[0];

            // The author drew it mouth-first; every consumer below expects upstream-first.
            CollectionAssert.AreEqual(
                new[] { new Vector2(100f, 0f), new Vector2(0f, 0f) }, course.PointsXZ);
            CollectionAssert.AreEqual(new[] { 20f, 30f }, course.SurfaceWorldYMeters);
        }

        [Test]
        public void BuildRiverCourses_SkipsShortSplinesWithoutRenumberingTheRest()
        {
            var source = CreateSource();
            CreateSpline("TooShort", P(0f, 5f, 0f));
            CreateSpline("Real", P(0f, 5f, 0f), P(100f, 4f, 0f));

            var courses = source.BuildRiverCourses();

            Assert.AreEqual(1, courses.Count);
            // The surviving spline keeps index 1: renumbering it would rename its generated root whenever a
            // designer parked a stub spline in the container.
            Assert.AreEqual(1, courses[0].SplineIndex);
        }

        [Test]
        public void BuildRiverCourses_ReadsAuthoredClosure()
        {
            var source = CreateSource();
            var child = CreateSpline("Lake", P(0f, 5f, 0f), P(100f, 5f, 0f), P(50f, 5f, 100f));
            child.GetComponent<Spline>()._closed = true;

            Assert.IsTrue(source.BuildRiverCourses()[0].Closed);
        }

        [Test]
        public void BuildRiverCourses_ReturnsEmptyWhenNothingIsAuthored()
        {
            var source = CreateSource();

            Assert.AreEqual(0, source.BuildRiverCourses().Count);
        }

        private WorldRiverSplineSource CreateSource()
        {
            _root = new GameObject("WaterAuthoringSet");
            var source = _root.AddComponent<WorldRiverSplineSource>();
            source.SourceGuid = "source-guid";
            return source;
        }

        private GameObject CreateSpline(string name, params Vector3[] pointPositions)
        {
            var child = new GameObject(name);
            child.transform.SetParent(_root.transform, false);
            // Pinned rather than relying on Crest's default (_radius starts at 20): the width assertions below
            // are about radius x multiplier, so the radius has to be a number this test states.
            child.AddComponent<Spline>().Radius = Radius;
            for (var i = 0; i < pointPositions.Length; i++)
            {
                var point = new GameObject("SplinePoint" + i);
                point.transform.SetParent(child.transform, false);
                point.transform.position = pointPositions[i];
                point.AddComponent<SplinePoint>();
                point.AddComponent<SplinePointData>();
            }

            return child;
        }

        private static List<SplinePoint> Points(GameObject splineChild)
        {
            var points = new List<SplinePoint>();
            for (var i = 0; i < splineChild.transform.childCount; i++)
            {
                var point = splineChild.transform.GetChild(i).GetComponent<SplinePoint>();
                if (point != null)
                    points.Add(point);
            }

            return points;
        }

        private static Vector3 P(float x, float y, float z) => new(x, y, z);
    }
}
#endif
