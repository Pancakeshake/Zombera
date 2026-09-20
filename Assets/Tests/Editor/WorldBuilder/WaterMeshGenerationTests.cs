#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Ocean;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Owned water mesh generation: river ribbon topology, lake triangulation, ocean rings, per-vertex data and
    /// degenerate-input rejection.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Every test here drives the builders directly with plain data, so it runs in EditMode with no scene, no
    ///     graphics device and no hydrology. That is deliberate: the builders are the part of the system whose geometry
    ///     can be asserted exactly, and hiding them behind a pipeline run would make a topology bug only detectable by
    ///     looking at the water.
    ///     </para>
    ///     <para>
    ///     Lives in this folder and namespace on purpose. The WorldBuilder tests compile into the predefined
    ///     <c>Assembly-CSharp-Editor</c>, and <c>RiverWaterVerificationJob</c> discovers them by scanning these source
    ///     files for <c>[Test]</c> plus a <c>*Tests</c> class name - so moving this file would silently drop it from that
    ///     harness.
    ///     </para>
    /// </remarks>
    public sealed class WaterMeshGenerationTests
    {
        // --------------------------------------------------------------------------------- river ribbons

        /// <summary>
        ///     Three vertices per sample - left bank, surface centre, right bank - so the ribbon is a closed volume.
        /// </summary>
        [Test]
        public void RiverRibbon_EmitsThreeVerticesPerSampleInBankOrder()
        {
            var result = WaterRiverRibbonMeshBuilder.TryBuild(
                StraightControls(4, length: 200f),
                splineRadius: 20f,
                controlDepths: Filled(4, 3f),
                controlFlowSpeeds: Filled(4, 2f),
                subdivisions: 0,
                closed: false);

            Assert.IsNotNull(result);
            Assert.AreEqual(result.Centers.Count * 3, result.Mesh.VertexCount);

            // For each sample the bank pair must straddle the centre in the direction the sampler's normal points, and both
            // banks must sit at the BED rather than the surface. The reach runs along +X, so the local normal is along Z;
            // asserting on X would be asserting the wrong axis.
            for (var i = 0; i < result.Centers.Count; i++)
            {
                var left = result.Mesh.Vertices[(i * 3) + 0];
                var centre = result.Mesh.Vertices[(i * 3) + 1];
                var right = result.Mesh.Vertices[(i * 3) + 2];

                Assert.AreEqual(centre.x, result.Centers[i].x, 1e-3f);
                Assert.AreEqual(centre.z, result.Centers[i].z, 1e-3f);
                // The sampler places "left" at centre - offset along its local normal, which for a +X reach is -Z.
                Assert.Less(right.z, left.z, $"Sample {i}: the right bank must lie at lower Z than the left.");
                Assert.AreEqual(result.Depths[i], centre.y - left.y, 1e-3f, "Bank vertices belong at the bed.");
                Assert.AreEqual(centre.y, right.y + result.Depths[i], 1e-3f);
            }
        }

        /// <summary>
        ///     The builder's returned half-widths are exactly half the radius it was handed, because the sampler's
        ///     <c>HalfWidthMeters</c> reports half of what it calls the spline radius. This is the contract the carve's bed
        ///     clearance is measured against, so it is pinned as a ratio rather than as a literal.
        /// </summary>
        [Test]
        public void RiverRibbon_RendersTheAuthoredHalfWidthEverywhere()
        {
            const float radius = 20f;
            var result = WaterRiverRibbonMeshBuilder.TryBuild(
                StraightControls(3, length: 160f), radius, Filled(3, 2f), Filled(3, 1f), 1, closed: false);

            Assert.IsNotNull(result);
            for (var i = 0; i < result.HalfWidths.Count; i++)
                Assert.AreEqual(radius * 0.5f, result.HalfWidths[i], 0.5f);
        }

        /// <summary>
        ///     An identical rebuild produces identical geometry. The reconciler's fingerprint gate depends on this: if the
        ///     builder were not deterministic, an unchanged body would still need regenerating.
        /// </summary>
        [Test]
        public void RiverRibbon_IsDeterministicAcrossRebuilds()
        {
            var first = WaterRiverRibbonMeshBuilder.TryBuild(
                StraightControls(5, length: 240f), 18f, Filled(5, 2.5f), Filled(5, 1.5f), 1, closed: false);
            var second = WaterRiverRibbonMeshBuilder.TryBuild(
                StraightControls(5, length: 240f), 18f, Filled(5, 2.5f), Filled(5, 1.5f), 1, closed: false);

            Assert.IsNotNull(first);
            Assert.IsNotNull(second);
            Assert.AreEqual(first.Mesh.VertexCount, second.Mesh.VertexCount);
            Assert.AreEqual(first.Mesh.TriangleCount, second.Mesh.TriangleCount);
            for (var i = 0; i < first.Mesh.VertexCount; i++)
            {
                Assert.AreEqual(first.Mesh.Vertices[i].x, second.Mesh.Vertices[i].x, 1e-5f);
                Assert.AreEqual(first.Mesh.Vertices[i].y, second.Mesh.Vertices[i].y, 1e-5f);
                Assert.AreEqual(first.Mesh.Vertices[i].z, second.Mesh.Vertices[i].z, 1e-5f);
            }
        }

        /// <summary>Flow points downstream along the reach, not back up it.</summary>
        [Test]
        public void RiverRibbon_FlowPointsDownstream()
        {
            var result = WaterRiverRibbonMeshBuilder.TryBuild(
                StraightControls(4, length: 180f), 15f, Filled(4, 2f), Filled(4, 3f), 1, closed: false);

            Assert.IsNotNull(result);
            for (var i = 0; i < result.Flow.Count; i++)
            {
                // Controls run along +x from the origin, so downstream is +x at every sample.
                Assert.Greater(result.Flow[i].x, 0f, $"Sample {i} flow must have a positive downstream component.");
                Assert.AreEqual(0f, result.Flow[i].y, 1e-5f, "Flow is horizontal.");
            }
        }

        /// <summary>
        ///     Per-vertex data is parallel to the vertices, which is what lets a query answer from the mesh it was built
        ///     beside.
        /// </summary>
        [Test]
        public void RiverRibbon_ParallelVertexDataStaysInStep()
        {
            var result = WaterRiverRibbonMeshBuilder.TryBuild(
                StraightControls(4, length: 150f), 12f, Filled(4, 2f), Filled(4, 2f), 0, closed: false);

            Assert.IsNotNull(result);
            var mesh = result.Mesh;
            Assert.AreEqual(mesh.VertexCount, mesh.Normals.Count);
            Assert.AreEqual(mesh.VertexCount, mesh.Uvs.Count);
            Assert.AreEqual(mesh.VertexCount, mesh.BaseSurfaceY.Count);
            Assert.AreEqual(mesh.VertexCount, mesh.FlowVelocity.Count);
            Assert.AreEqual(mesh.VertexCount, mesh.Depth.Count);

            // The bed is 2 m down, so every vertex reports a positive depth and the banks sit below the surface.
            for (var i = 0; i < mesh.VertexCount; i++)
                Assert.Greater(mesh.Depth[i], 0f);
        }

        [Test]
        public void RiverRibbon_RejectsDegenerateInput()
        {
            var twoPointMesh = new WaterMeshData();
            Assert.IsNull(
                WaterRiverRibbonMeshBuilder.TryBuild(
                    new List<Vector3> { Vector3.zero }, 10f, new[] { 1f }, new[] { 1f }, 0, closed: false),
                "A one-control reach cannot form a ribbon.");
            Assert.IsNull(
                WaterRiverRibbonMeshBuilder.TryBuild(
                    null, 10f, new[] { 1f }, new[] { 1f }, 0, closed: false),
                "Null controls must be refused, not throw.");
            _ = twoPointMesh;
        }

        /// <summary>
        ///     A reach whose controls all share one XZ has no length, so the sampler refuses it and no sliver mesh is
        ///     produced.
        /// </summary>
        [Test]
        public void RiverRibbon_RejectsZeroLengthReach()
        {
            var stacked = new List<Vector3>
            {
                new(50f, 0f, 50f), new(50f, 0f, 50f), new(50f, 0f, 50f)
            };
            var result = WaterRiverRibbonMeshBuilder.TryBuild(
                stacked, 20f, Filled(3, 2f), Filled(3, 2f), 1, closed: false);
            Assert.IsNull(result, "A reach with no horizontal extent is not water.");
        }

        // ---------------------------------------------------------------------------------------- lakes

        [Test]
        public void LakeMesh_LevelSurfacePlusBedAndSkirt()
        {
            var outline = Square(120f);
            var mesh = new WaterMeshData();

            Assert.IsTrue(WaterLakeMeshBuilder.TryBuild(outline, surfaceWorldY: 12f, maxDepthMeters: 5f, mesh));

            var surface = 0;
            var bed = 0;
            for (var i = 0; i < mesh.VertexCount; i++)
            {
                var y = mesh.Vertices[i].y;
                if (Mathf.Abs(y - 12f) < 1e-3f) surface++;
                else if (Mathf.Abs(y - 7f) < 1e-3f) bed++;
                else Assert.Fail($"Unexpected vertex height {y}; a lake has only a surface and a bed.");
            }

            Assert.Greater(surface, 0);
            Assert.Greater(bed, 0);
        }

        /// <summary>
        ///     A concave outline must not be filled across its notch. This is the difference between ear clipping and a
        ///     fan, and it is measurable as triangulated surface area.
        /// </summary>
        [Test]
        public void LakeMesh_DoesNotFillAConcaveNotch()
        {
            // An L: a 200x60 arm plus a 100x80 leg, so 20000 m^2 total. A fan would report roughly 48000.
            var outline = new[]
            {
                new Vector2(0f, 0f), new Vector2(200f, 0f), new Vector2(200f, 60f),
                new Vector2(100f, 60f), new Vector2(100f, 140f), new Vector2(0f, 140f)
            };
            var mesh = new WaterMeshData();
            Assert.IsTrue(WaterLakeMeshBuilder.TryBuild(outline, 10f, 5f, mesh));

            Assert.AreEqual(20000f, SurfaceArea(mesh, 10f), 50f);
        }

        [Test]
        public void LakeMesh_AcceptsEitherWinding()
        {
            var clockwise = Square(80f);
            System.Array.Reverse(clockwise);
            var mesh = new WaterMeshData();

            Assert.IsTrue(WaterLakeMeshBuilder.TryBuild(clockwise, 4f, 3f, mesh));
            Assert.AreEqual(6400f, SurfaceArea(mesh, 4f), 40f, "Winding must not change the lake's area.");
        }

        [Test]
        public void LakeMesh_RejectsDegenerateOutline()
        {
            var mesh = new WaterMeshData();
            Assert.IsFalse(WaterLakeMeshBuilder.TryBuild(new[] { Vector2.zero, Vector2.right }, 0f, 1f, mesh));
            Assert.IsFalse(WaterLakeMeshBuilder.TryBuild(null, 0f, 1f, mesh));
            Assert.IsTrue(mesh.IsEmpty);

            var collinear = new[] { new Vector2(0f, 0f), new Vector2(10f, 0f), new Vector2(20f, 0f) };
            Assert.IsFalse(
                WaterLakeMeshBuilder.TryBuild(collinear, 0f, 1f, new WaterMeshData()),
                "Three collinear points enclose no area and must be refused.");
        }

        [Test]
        public void LakeMesh_DepthIsShallowAtTheShoreAndDeepestInside()
        {
            Assert.Less(
                WaterLakeMeshBuilder.DepthAtShoreDistance(0f, 50f, 8f),
                WaterLakeMeshBuilder.DepthAtShoreDistance(50f, 50f, 8f),
                "A lake is shallow at its rim and deepest in the middle.");
            Assert.AreEqual(8f, WaterLakeMeshBuilder.DepthAtShoreDistance(50f, 50f, 8f), 1e-3f);
        }

        // --------------------------------------------------------------------------------------- ocean

        [Test]
        public void OceanRing_SpansBetweenCoreAndOuterBounds()
        {
            var core = new Rect(0f, 0f, 1000f, 1000f);
            var outer = new Rect(-3000f, -3000f, 7000f, 7000f);
            var chunks = new List<WaterMeshData>();

            var count = WaterOceanRingMeshBuilder.Build(core, outer, 5f, null, chunks, chunkCount: 8, radialSamples: 6);

            Assert.Greater(count, 0);
            Assert.AreEqual(count, chunks.Count);

            var totalVertices = 0;
            for (var i = 0; i < chunks.Count; i++)
            {
                totalVertices += chunks[i].VertexCount;
                var bounds = chunks[i].BoundsXZ();
                // Every chunk's geometry lies inside the outer bounds (allowing for the ring's own padding).
                Assert.GreaterOrEqual(bounds.xMin, outer.xMin - 1f);
                Assert.LessOrEqual(bounds.xMax, outer.xMax + 1f);
                Assert.GreaterOrEqual(bounds.yMin, outer.yMin - 1f);
                Assert.LessOrEqual(bounds.yMax, outer.yMax + 1f);
            }

            Assert.Greater(totalVertices, 0);
            // All ocean geometry sits on the flat sea surface.
            for (var c = 0; c < chunks.Count; c++)
            {
                for (var v = 0; v < chunks[c].VertexCount; v++)
                    Assert.AreEqual(5f, chunks[c].Vertices[v].y, 1e-3f);
            }
        }

        /// <summary>
        ///     The ring must fill the band from the playable core out to the map edge, not hug either boundary.
        /// </summary>
        /// <remarks>
        ///     REGRESSION, AND THE REASON THIS TEST EXISTS. The inner and outer rectangles were originally padded with
        ///     <c>Mathf.Min(inner.xMin, outer.xMin + gap)</c> on the low sides, which takes the SMALLER coordinate and
        ///     therefore inflated the INNER rectangle out to within the gap of the map edge instead of growing the outer
        ///     one. The band collapsed to that 0.5 m gap: the built Large-tier world emitted sixteen
        ///     <c>OceanRing_*</c> meshes measuring 3097 m by 0.50 m, so the map had a hairline of water round its border
        ///     and no sea at all - and every other assertion in this file passed, because a sliver still lies inside the
        ///     outer bounds and still reaches the outer edge. Only the band's DEPTH tells the two apart.
        /// </remarks>
        [Test]
        public void OceanRing_FillsTheBandFromTheCoreOutToTheMapEdge()
        {
            var core = new Rect(0f, 0f, 1000f, 1000f);
            var outer = new Rect(-3000f, -3000f, 7000f, 7000f);
            var chunks = new List<WaterMeshData>();
            WaterOceanRingMeshBuilder.Build(core, outer, 0f, null, chunks, chunkCount: 8, radialSamples: 6);

            // Read the SOUTH band only - everything at or below the core's south edge - so the measurement is one
            // radial run rather than a mixture of all four sides.
            var innerEdgeZ = float.NegativeInfinity;
            var outerEdgeZ = float.PositiveInfinity;
            for (var i = 0; i < chunks.Count; i++)
            {
                for (var v = 0; v < chunks[i].VertexCount; v++)
                {
                    var z = chunks[i].Vertices[v].z;
                    if (z > core.yMin + 0.5f)
                        continue;
                    innerEdgeZ = Mathf.Max(innerEdgeZ, z);
                    outerEdgeZ = Mathf.Min(outerEdgeZ, z);
                }
            }

            Assert.AreEqual(
                core.yMin, innerEdgeZ, 1f,
                "The ring's inner edge must sit on the playable core boundary, not out at the map edge.");
            Assert.AreEqual(
                outer.yMin, outerEdgeZ, 1f,
                "The ring's outer edge must reach the map edge.");
        }

        /// <summary>
        ///     Every ring triangle must face UP, or the shader culls the ocean away from above.
        /// </summary>
        /// <remarks>
        ///     REGRESSION. The water shader culls back faces, and the ring's quads were wound the opposite way to the
        ///     flat path's, so every triangle's face normal pointed at -Y - on all four sides. The per-vertex normals
        ///     still said <c>up</c> and the indices are all present, so nothing about the mesh data looked wrong; the
        ///     only symptom was an ocean that could not be seen from above.
        /// </remarks>
        [Test]
        public void OceanRing_TrianglesAllFaceUp()
        {
            var core = new Rect(0f, 0f, 1000f, 1000f);
            var outer = new Rect(-3000f, -3000f, 7000f, 7000f);
            var chunks = new List<WaterMeshData>();
            WaterOceanRingMeshBuilder.Build(core, outer, 0f, null, chunks, chunkCount: 8, radialSamples: 6);

            var checkedTriangles = 0;
            for (var i = 0; i < chunks.Count; i++)
            {
                var data = chunks[i];
                for (var t = 0; t + 2 < data.Triangles.Count; t += 3)
                {
                    var a = data.Vertices[data.Triangles[t]];
                    var b = data.Vertices[data.Triangles[t + 1]];
                    var c = data.Vertices[data.Triangles[t + 2]];
                    Assert.Greater(
                        Vector3.Cross(b - a, c - a).y, 0f,
                        $"Chunk {i} triangle {t / 3} faces down and would be culled when seen from above.");
                    checkedTriangles++;
                }
            }

            Assert.Greater(checkedTriangles, 0, "The ring must actually emit triangles.");
        }

        [Test]
        public void OceanRing_ChunksAreDisjointSectors()
        {
            // With the ring split N ways, no chunk may contain all of it: that would mean the split did nothing and
            // frustum culling could never drop a piece of ocean.
            var core = new Rect(0f, 0f, 500f, 500f);
            var outer = new Rect(-1500f, -1500f, 3500f, 3500f);
            var chunks = new List<WaterMeshData>();
            WaterOceanRingMeshBuilder.Build(core, outer, 0f, null, chunks, chunkCount: 8, radialSamples: 4);

            Assert.AreEqual(8, chunks.Count);
            var widest = 0f;
            for (var i = 0; i < chunks.Count; i++)
                widest = Mathf.Max(widest, chunks[i].BoundsXZ().width);
            Assert.Less(widest, 3400f, "A single chunk must not span the whole ring.");
        }

        /// <summary>
        ///     The radial density curve must be exact at both ends, or the ring would leave a gap at the shoreline and
        ///     float clear of its outer edge.
        /// </summary>
        [Test]
        public void OceanRing_RadialParameterIsExactAtBothEnds()
        {
            Assert.AreEqual(0f, WaterOceanRingMeshBuilder.RadialParameter(0, 12), 1e-6f);
            Assert.AreEqual(1f, WaterOceanRingMeshBuilder.RadialParameter(11, 12), 1e-6f);
        }

        /// <summary>
        ///     Samples must be biased toward the shore: at least half of the ring's rings land in its first third, which
        ///     is where the breakers and shoreline foam are.
        /// </summary>
        [Test]
        public void OceanRing_SpendsItsSamplesNearTheShore()
        {
            const int samples = 12;
            var nearShore = 0;
            for (var i = 0; i < samples; i++)
            {
                if (WaterOceanRingMeshBuilder.RadialParameter(i, samples) <= 0.34f)
                    nearShore++;
            }

            Assert.GreaterOrEqual(nearShore, samples / 2, "Shore-biased density must front-load its samples.");
        }

        [Test]
        public void OceanRing_NoRingWhenCoreCoversTheOcean()
        {
            var bounds = new Rect(0f, 0f, 1000f, 1000f);
            var chunks = new List<WaterMeshData>();
            var count = WaterOceanRingMeshBuilder.Build(bounds, bounds, 0f, null, chunks);
            Assert.AreEqual(0, count, "A core that covers the ocean leaves no ring to generate.");
            Assert.IsEmpty(chunks);
        }

        /// <summary>
        ///     An all-ocean map has no ring, so the sea must cover the whole surface instead. This is the path the world
        ///     build actually takes on a map with no ocean ring, and it used to produce NO mesh at all - a map with no
        ///     water in it and every query answering "dry", from a build that reported success.
        /// </summary>
        [Test]
        public void OceanFlat_CoversTheWholeSurfaceWhenThereIsNoRing()
        {
            var bounds = new Rect(-3000f, -2000f, 9000f, 7000f);
            var chunks = new List<WaterMeshData>();

            var count = WaterOceanRingMeshBuilder.BuildFlat(bounds, 4f, null, chunks, chunkCount: 8);

            Assert.Greater(count, 0, "An all-ocean map must still produce a surface.");

            // The shattered chunks together must span the requested bounds, not a subset of them.
            var minX = float.PositiveInfinity;
            var minZ = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxZ = float.NegativeInfinity;
            var totalVertices = 0;
            var totalTriangles = 0;
            for (var i = 0; i < chunks.Count; i++)
            {
                var chunkBounds = chunks[i].BoundsXZ();
                minX = Mathf.Min(minX, chunkBounds.xMin);
                minZ = Mathf.Min(minZ, chunkBounds.yMin);
                maxX = Mathf.Max(maxX, chunkBounds.xMax);
                maxZ = Mathf.Max(maxZ, chunkBounds.yMax);
                totalVertices += chunks[i].VertexCount;
                totalTriangles += chunks[i].TriangleCount;

                // Every vertex sits on the flat sea surface.
                for (var v = 0; v < chunks[i].VertexCount; v++)
                    Assert.AreEqual(4f, chunks[i].Vertices[v].y, 1e-3f);
            }

            Assert.AreEqual(bounds.xMin, minX, 1f);
            Assert.AreEqual(bounds.xMax, maxX, 1f);
            Assert.AreEqual(bounds.yMin, minZ, 1f);
            Assert.AreEqual(bounds.yMax, maxZ, 1f);
            Assert.Greater(totalVertices, 0);
            Assert.Greater(totalTriangles, 0);
        }

        [Test]
        public void OceanFlat_RejectsEmptyBounds()
        {
            var chunks = new List<WaterMeshData>();
            Assert.AreEqual(0, WaterOceanRingMeshBuilder.BuildFlat(default, 0f, null, chunks, 4));
            Assert.IsEmpty(chunks);
        }

        // ------------------------------------------------------------------------------------- helpers

        private static List<Vector3> StraightControls(int count, float length)
        {
            var controls = new List<Vector3>(count);
            for (var i = 0; i < count; i++)
            {
                var t = count > 1 ? i / (float)(count - 1) : 0f;
                controls.Add(new Vector3(t * length, 0f, 0f));
            }

            return controls;
        }

        private static float[] Filled(int count, float value)
        {
            var values = new float[count];
            for (var i = 0; i < count; i++)
                values[i] = value;
            return values;
        }

        private static Vector2[] Square(float size) => new[]
        {
            new Vector2(0f, 0f), new Vector2(size, 0f), new Vector2(size, size), new Vector2(0f, size)
        };

        /// <summary>Triangulated area of the mesh's vertices at one height, in square metres.</summary>
        private static float SurfaceArea(WaterMeshData mesh, float surfaceY)
        {
            var area = 0f;
            for (var t = 0; t < mesh.Triangles.Count; t += 3)
            {
                var a = mesh.Vertices[mesh.Triangles[t]];
                var b = mesh.Vertices[mesh.Triangles[t + 1]];
                var c = mesh.Vertices[mesh.Triangles[t + 2]];
                if (Mathf.Abs(a.y - surfaceY) > 1e-3f ||
                    Mathf.Abs(b.y - surfaceY) > 1e-3f ||
                    Mathf.Abs(c.y - surfaceY) > 1e-3f)
                    continue;
                area += Mathf.Abs((b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z)) * 0.5f;
            }

            return area;
        }
    }
}
#endif
