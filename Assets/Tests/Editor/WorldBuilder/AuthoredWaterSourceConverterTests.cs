#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Authored water courses: identity that survives a reload, and data carried through verbatim.
    /// </summary>
    /// <remarks>
    ///     The identity half matters most. Generated root names and the reconciliation fingerprint are derived
    ///     from the stable id, so an id that changes when the author moves a point would make every cosmetic
    ///     edit look like a rename - and the reconciler answers a rename by deleting and rebuilding the water.
    /// </remarks>
    public sealed class AuthoredWaterSourceConverterTests
    {
        private const int Side = 24;
        private const float Cell = 16f;

        [Test]
        public void DeriveStableId_IsStableAndDistinctPerSpline()
        {
            var first = AuthoredWaterSourceConverter.DeriveStableId("river-a", 0);

            Assert.AreNotEqual(0UL, first, "zero means 'no id' everywhere in this system");
            Assert.AreEqual(
                first, AuthoredWaterSourceConverter.DeriveStableId("river-a", 0),
                "the same source and spline must produce the same id");
            Assert.AreNotEqual(
                first, AuthoredWaterSourceConverter.DeriveStableId("river-a", 1),
                "a second spline on the same object is a second river");
            Assert.AreNotEqual(
                first, AuthoredWaterSourceConverter.DeriveStableId("river-b", 0),
                "a different source is a different river");
        }

        [Test]
        public void BuildRivers_CarriesWidthsDepthsAndWaterfalls()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(Side, Side, Cell, 0f);
            var course = Course(
                "river-a", 0,
                new[] { 20f, 40f, 60f, 60f, 60f },
                new[] { 2f, 4f, 6f, 6f, 6f },
                null);
            course.Waterfall = new[] { false, true, false, false, false };

            var rivers = AuthoredWaterSourceConverter.BuildRivers(
                new[] { course }, field, new bool[Side * Side], null);

            Assert.AreEqual(1, rivers.Length);
            CollectionAssert.AreEqual(new[] { 20f, 40f, 60f, 60f, 60f }, rivers[0].WidthMeters);
            CollectionAssert.AreEqual(new[] { 2f, 4f, 6f, 6f, 6f }, rivers[0].DepthMeters);
            CollectionAssert.AreEqual(
                new[] { false, true, false, false, false }, rivers[0].WaterfallAtPoint,
                "an explicit waterfall must survive conversion");
        }

        [Test]
        public void BuildRivers_LeavesWaterfallsEmptyWhenNoneAreDeclared()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(Side, Side, Cell, 0f);
            var course = Course("river-a", 0, null, null, null);

            var rivers = AuthoredWaterSourceConverter.BuildRivers(
                new[] { course }, field, new bool[Side * Side], null);

            // Empty means "this course declares none", which is different from an all-false array the fit would
            // have to scan. The distinction is the point of the assertion.
            Assert.AreEqual(0, rivers[0].WaterfallAtPoint.Length);
        }

        [Test]
        public void BuildRivers_UsesNaNWhenNoAuthoredLevelIsSupplied()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(Side, Side, Cell, 0f);
            var course = Course("river-a", 0, null, null, null);

            var rivers = AuthoredWaterSourceConverter.BuildRivers(
                new[] { course }, field, new bool[Side * Side], null);

            Assert.IsTrue(
                float.IsNaN(rivers[0].SurfaceWorldYMeters[0]),
                "absent authored level must read as 'derive one', not as level zero");
        }

        [Test]
        public void BuildRivers_MarksAnOceanMouthOnlyFromTheMask()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(Side, Side, Cell, 0f);
            var mask = new bool[Side * Side];

            // The course runs along z = 5 and finishes at cell (8, 5).
            var onLand = AuthoredWaterSourceConverter.BuildRivers(
                new[] { Course("river-a", 0, null, null, null) }, field, mask, null);
            Assert.IsFalse(onLand[0].HasOceanMouth, "a course ending on land has no ocean mouth");

            mask[field.Index(8, 5)] = true;
            var atSea = AuthoredWaterSourceConverter.BuildRivers(
                new[] { Course("river-a", 0, null, null, null) }, field, mask, null);
            Assert.IsTrue(atSea[0].HasOceanMouth, "a course ending in the ocean mask does have one");
        }

        [Test]
        public void BuildRivers_RejectsCoursesWithoutAStableIdentity()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(Side, Side, Cell, 0f);
            var mask = new bool[Side * Side];
            var nameless = Course(string.Empty, 0, null, null, null);
            var duplicate = Course("river-a", 0, null, null, null);
            var rejected = new List<string>();

            var rivers = AuthoredWaterSourceConverter.BuildRivers(
                new[] { nameless, duplicate, Course("river-a", 0, null, null, null) }, field, mask, rejected);

            Assert.AreEqual(1, rivers.Length, "only one of the three courses has a usable identity");
            Assert.AreEqual(2, rejected.Count);
        }

        [Test]
        public void BuildRivers_RejectsCoursesTooShortToBeWater()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(Side, Side, Cell, 0f);
            var single = Course("river-a", 0, null, null, null);
            single.PointsXZ = new[] { single.PointsXZ[0] };
            var rejected = new List<string>();

            var rivers = AuthoredWaterSourceConverter.BuildRivers(
                new[] { single }, field, new bool[Side * Side], rejected);

            Assert.AreEqual(0, rivers.Length);
            Assert.AreEqual(1, rejected.Count);
        }

        [Test]
        public void BuildRivers_ClonesTheAuthoredPoints()
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(Side, Side, Cell, 0f);
            var course = Course("river-a", 0, null, null, null);
            var original = course.PointsXZ[0];

            var rivers = AuthoredWaterSourceConverter.BuildRivers(
                new[] { course }, field, new bool[Side * Side], null);

            // Authored splines are read-only: a later pass must not be able to edit the author's data by writing
            // through the shared array.
            course.PointsXZ[0] = new Vector2(9999f, 9999f);
            Assert.AreEqual(original, rivers[0].PointsXZ[0]);
        }

        /// <summary>
        ///     A five-point course along the z = 5 row, ending at cell (8, 5). Null arrays mean "the source did not
        ///     author that field", which is distinct from authoring zeros.
        /// </summary>
        private static AuthoredWaterCourse Course(
            string sourceGuid, int splineIndex, float[] widths, float[] depths, float[] levels)
        {
            var points = new List<Vector2>();
            for (var x = 4; x <= 8; x++)
                points.Add(new Vector2((x + 0.5f) * Cell, 5.5f * Cell));

            var count = points.Count;
            return new AuthoredWaterCourse
            {
                SourceGuid = sourceGuid,
                SplineIndex = splineIndex,
                PointsXZ = points.ToArray(),
                SurfaceWorldYMeters = levels ?? System.Array.Empty<float>(),
                WidthMeters = widths ?? System.Array.Empty<float>(),
                DepthMeters = depths ?? System.Array.Empty<float>()
            };
        }
    }
}
#endif
