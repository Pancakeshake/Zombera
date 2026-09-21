#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Closed authored courses to <see cref="LakeRecord" />: the lake half of the authored-water contract.
    /// </summary>
    /// <remarks>
    ///     These pin the two things that make a lake work at all, and neither is visible from the record's shape.
    ///     <see cref="LakeRecord.OutlineXZ" /> is what the RENDERER needs - without it the body is an invalid skip
    ///     and no mesh is built. <see cref="LakeRecord.BasinCellCentersXZ" /> is what the SOLVER's lake rasterizer
    ///     stamps <c>WaterClass.Lake</c> from, and every pre-carve pass reads that classification. A record with
    ///     only one of the two carves or renders, but never both.
    /// </remarks>
    public sealed class AuthoredLakeSourceConverterTests
    {
        private const int Side = 24;
        private const float Cell = 16f;

        [Test]
        public void BuildLakes_BuildsOneLakePerClosedCourseOnly()
        {
            var field = Flat(0f);
            var closed = ClosedCourse("lake-a", 0);
            var open = OpenCourse("river-a", 1);

            var lakes = AuthoredWaterSourceConverter.BuildLakes(new[] { closed, open }, field, null);

            Assert.AreEqual(1, lakes.Length, "an open course is a river and must not become a lake");
            Assert.AreEqual(4, lakes[0].OutlineXZ.Length);
        }

        [Test]
        public void BuildLakes_CarriesTheRingAsTheOutline()
        {
            var field = Flat(0f);

            var lakes = AuthoredWaterSourceConverter.BuildLakes(new[] { ClosedCourse("lake-a", 0) }, field, null);

            CollectionAssert.AreEqual(
                new[]
                {
                    new Vector2(64f, 64f), new Vector2(256f, 64f),
                    new Vector2(256f, 256f), new Vector2(64f, 256f)
                },
                lakes[0].OutlineXZ,
                "the authored ring IS the waterline the renderer meshes");
        }

        [Test]
        public void BuildLakes_ComputesBoundsAndAreaFromTheRing()
        {
            var field = Flat(0f);

            var lakes = AuthoredWaterSourceConverter.BuildLakes(new[] { ClosedCourse("lake-a", 0) }, field, null);

            Assert.AreEqual(192f, lakes[0].BoundsXZ.width, 0.5f);
            Assert.AreEqual(192f, lakes[0].BoundsXZ.height, 0.5f);
            Assert.AreEqual(192f * 192f, lakes[0].AreaMetersSq, 1f);
        }

        [Test]
        public void BuildLakes_StampsBasinCellsInsideTheRing()
        {
            var field = Flat(0f);

            var lakes = AuthoredWaterSourceConverter.BuildLakes(new[] { ClosedCourse("lake-a", 0) }, field, null);

            // Without these the solver's lake rasterizer stamps nothing, so every pre-carve pass - biome, city
            // pad, heightmap overlay - sees dry ground where the lake is about to be dug.
            Assert.Greater(lakes[0].BasinCellCentersXZ.Length, 0, "a lake with no basin cells is never classified");
            foreach (var cell in lakes[0].BasinCellCentersXZ)
            {
                Assert.IsTrue(
                    cell.x > 64f && cell.x < 256f && cell.y > 64f && cell.y < 256f,
                    $"basin cell {cell} escaped the authored ring");
            }
        }

        [Test]
        public void BuildLakes_DropsAClosingDuplicateVertex()
        {
            var field = Flat(0f);
            var course = ClosedCourse("lake-a", 0);
            var ring = course.PointsXZ;
            course.PointsXZ = new[] { ring[0], ring[1], ring[2], ring[3], ring[0] };

            var lakes = AuthoredWaterSourceConverter.BuildLakes(new[] { course }, field, null);

            // A repeated closing vertex skews the footprint's principal-axis fit and adds a zero-area triangle
            // to the mesh, so it is removed rather than tolerated.
            Assert.AreEqual(4, lakes[0].OutlineXZ.Length);
        }

        [Test]
        public void BuildLakes_UsesTheLowestAuthoredLevel()
        {
            var field = Flat(0f);
            var course = ClosedCourse("lake-a", 0);
            course.SurfaceWorldYMeters = new[] { 30f, 10f, 20f, 25f };

            var lakes = AuthoredWaterSourceConverter.BuildLakes(new[] { course }, field, null);

            // Nothing downstream derives or clamps a lake's level - a lake is deliberately level rather than
            // terrain-following - so the level must be at or below the lowest point of the edge the author drew.
            Assert.AreEqual(10f, lakes[0].SurfaceWorldY, 0.01f);
        }

        [Test]
        public void BuildLakes_DerivesTheLevelFromTheTerrainWhenNoneIsAuthored()
        {
            var field = Flat(50f);
            var course = ClosedCourse("lake-a", 0);

            var lakes = AuthoredWaterSourceConverter.BuildLakes(new[] { course }, field, null);

            Assert.AreEqual(50f, lakes[0].SurfaceWorldY, 0.01f);
        }

        [Test]
        public void BuildLakes_FloorsTheDepthAtTheCarveLakeFloor()
        {
            var field = Flat(0f);
            var course = ClosedCourse("lake-a", 0);

            var lakes = AuthoredWaterSourceConverter.BuildLakes(new[] { course }, field, null);

            // The record's depth drives both the rendered mesh and the depth the solver stamps, so a zero here
            // would render a lake with no depth at all rather than failing.
            Assert.GreaterOrEqual(lakes[0].MaxDepthMeters, 0.5f);
        }

        [Test]
        public void BuildLakes_RejectsARingWithTooFewDistinctVertices()
        {
            var field = Flat(0f);
            var course = ClosedCourse("lake-a", 0);
            course.PointsXZ = new[] { new Vector2(64f, 64f), new Vector2(64f, 64f), new Vector2(64f, 64f) };
            var rejected = new List<string>();

            var lakes = AuthoredWaterSourceConverter.BuildLakes(new[] { course }, field, rejected);

            Assert.AreEqual(0, lakes.Length);
            Assert.AreEqual(1, rejected.Count);
        }

        [Test]
        public void BuildLakes_RejectsADuplicateStableIdentity()
        {
            var field = Flat(0f);
            var rejected = new List<string>();

            // Duplicate ids collide in the footprint plan's id-keyed lookup, which throws - so this has to be a
            // rejection at conversion rather than a failure deep inside the carve.
            var lakes = AuthoredWaterSourceConverter.BuildLakes(
                new[] { ClosedCourse("lake-a", 0), ClosedCourse("lake-a", 0) }, field, rejected);

            Assert.AreEqual(1, lakes.Length);
            Assert.AreEqual(1, rejected.Count);
        }

        [Test]
        public void BuildLakes_ReturnsEmptyWhenNothingIsAuthored()
        {
            var field = Flat(0f);

            Assert.AreEqual(
                0,
                AuthoredWaterSourceConverter.BuildLakes(
                    new AuthoredWaterCourse[0], field, null).Length);
        }

        /// <summary>A 192 m square lake ring at (64,64)-(256,256), centred well inside the 384 m fixture.</summary>
        private static AuthoredWaterCourse ClosedCourse(string sourceGuid, int splineIndex) => new()
        {
            SourceGuid = sourceGuid,
            SplineIndex = splineIndex,
            Closed = true,
            PointsXZ = new[]
            {
                new Vector2(64f, 64f), new Vector2(256f, 64f),
                new Vector2(256f, 256f), new Vector2(64f, 256f)
            }
        };

        private static AuthoredWaterCourse OpenCourse(string sourceGuid, int splineIndex) => new()
        {
            SourceGuid = sourceGuid,
            SplineIndex = splineIndex,
            Closed = false,
            PointsXZ = new[] { new Vector2(64f, 64f), new Vector2(256f, 256f) }
        };

        private static LandformField Flat(float heightMeters) =>
            WorldBuilderTestFixtures.CreateFlatLandforms(Side, Side, Cell, heightMeters);
    }
}
#endif
