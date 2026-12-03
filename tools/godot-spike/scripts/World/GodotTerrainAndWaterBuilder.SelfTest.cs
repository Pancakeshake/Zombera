// Exercises the distant terrain mesh against the same heightfield used by the simulation.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainAndWaterBuilder
    {
        internal static (bool Ok, string Detail) RunFarTerrainSelfTest()
        {
            const float size = 2048f;
            var terrain = BuildTestMountainRange();
            using var mesh = BuildFarTerrainMesh(terrain, 0f, 0f, (int)(size / FarStepM), (int)(size / FarStepM));
            if (mesh.GetSurfaceCount() != 1) return (false, "Expected one terrain surface");
            using var surface = RenderingServer.MeshGetSurface(mesh.GetRid(), 0);
            if (!surface.TryGetValue("lods", out var lodBuffers) || lodBuffers.AsGodotArray().Count == 0)
                return (false, "No distant terrain index buffer reached the rendering server");
            using var arrays = mesh.SurfaceGetArrays(0);
            if (arrays.Count < (int)Mesh.ArrayType.Max) return (false, "Missing terrain mesh arrays");
            var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var side = (int)(size / FarStepM) + 1;
            if (vertices.Length < side * side || normals.Length != vertices.Length)
                return (false, "Missing terrain vertices or normals");

            if (!FarPatchSeamsMatch(terrain))
                return (false, "Rectangular horizon patches disagree at their shared edge");
            if (!FarLodPreservesTopology())
                return (false, "Distant terrain LOD lost a crest, skirt or grid edge");
            if (!CoastSurvivesLod(1f) || !CoastSurvivesLod(-1f))
                return (false, "Streaming or horizon LOD moved an island crest or tidal cut across sea level");
            if (!RoadShelfIsProtected(terrain))
                return (false, "Startup terrain smoothing raised the road cut");

            float maxHeightError = 0f, minNormalDot = 1f;
            for (var z = 1; z < side - 1; z++)
            for (var x = 1; x < side - 1; x++)
            {
                var wx = x * FarStepM;
                var wz = z * FarStepM;
                var index = z * side + x;
                var v = vertices[index];
                var n = normals[index];
                if (!v.IsFinite() || !n.IsFinite() || n.Y <= 0f || v.X != wx || v.Z != wz)
                    return (false, $"Invalid vertex or normal at ({wx},{wz})");
                var dx = terrain.Sample(wx + FarStepM, wz) - terrain.Sample(wx - FarStepM, wz);
                var dz = terrain.Sample(wx, wz + FarStepM) - terrain.Sample(wx, wz - FarStepM);
                var expectedNormal = new Vector3(-dx, 2f * FarStepM, -dz).Normalized();
                // The far surface sits 35 cm below the sampled world to avoid coplanar overlap.
                maxHeightError = MathF.Max(maxHeightError, MathF.Abs(v.Y - (terrain.Sample(wx, wz) - 0.35f)));
                minNormalDot = MathF.Min(minNormalDot, expectedNormal.Dot(n.Normalized()));
            }
            return (maxHeightError < 0.02f && minNormalDot > 0.999f,
                $"Samples={(side - 2) * (side - 2)} MaxHeightErrorM={maxHeightError:F4} MinNormalDot={minNormalDot:F5} PatchSeams=True LodTopology=True SeaContour=True RoadShelf=True");
        }

        private static bool CoastSurvivesLod(float sign)
        {
            const int side = 17;
            var heights = new float[side*side];
            Array.Fill(heights,-2f*sign);
            heights[6*side+6] = 0.75f*sign;
            var terrain = new WorldTerrainSampler(heights,side,side,4,-2,-2);
            var near = GodotTerrainFastBuild.BuildTerrainTileCpu(terrain,0,0,64,4,0,null);
            if (near.Verts[6*side+6].Y*sign <= 0f) return false;
            var tile = GodotTerrainFastBuild.BuildFarPatch(terrain,0,0,5,5,16);
            var coast = GodotFarTerrainCoast.Build(terrain,tile,4,4,16);
            if (coast == null) return false;
            int peak = Array.FindIndex(coast.Vertices,v => v.X == 24f && v.Z == 24f && v.Y*sign > 0f);
            if (peak < 0) return false;
            var lod = new GodotFarTerrainLod(tile,4,4,coast);
            foreach (float tolerance in GodotFarTerrainLod.ErrorLimitsM)
            {
                int[] indices = coast.RefineIndices(lod.BuildIndices(tolerance));
                if (Array.IndexOf(indices,peak) < 0 || !CoastFacesCoverPatch(coast.Vertices,indices)) return false;
            }
            return true;
        }

        private static bool CoastFacesCoverPatch(Vector3[] points, int[] indices)
        {
            float area = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                var a = points[indices[i]]; var ab = points[indices[i+1]]-a; var ac = points[indices[i+2]]-a;
                float signed = ab.X*ac.Z-ab.Z*ac.X;
                if (signed < 0f) return false;
                area += signed*0.5f;
            }
            return MathF.Abs(area-64f*64f) < 0.001f;
        }

        private static bool FarLodPreservesTopology()
        {
            const int width = 24, depth = 18;
            var heights = new float[width * depth];
            for (var i = 0; i < heights.Length; i++)
                heights[i] = (i % width) * 2f + (i / width) * 0.5f;
            var crest = 7 * width + 9;
            heights[crest] += 30f;
            var terrain = new WorldTerrainSampler(heights, width, depth, FarStepM, 0f, 0f);
            var tile = GodotTerrainFastBuild.BuildFarPatch(terrain, FarStepM / 2, FarStepM / 2, width, depth, FarStepM);
            var lod = new GodotFarTerrainLod(tile, width - 1, depth - 1);
            foreach (var tolerance in GodotFarTerrainLod.ErrorLimitsM)
            {
                var indices = lod.BuildIndices(tolerance);
                if (indices.Length >= tile.Indices.Length || Array.IndexOf(indices, crest) < 0) return false;
                var skirtStart = (width - 1) * (depth - 1) * 6;
                var surfaceEnd = indices.Length - (tile.Indices.Length - skirtStart);
                if (!indices.AsSpan(surfaceEnd).SequenceEqual(tile.Indices.AsSpan(skirtStart))) return false;
                if (!LodEdgesMatch(indices, surfaceEnd, width, depth)) return false;
            }
            // The center of this 2x2 block already matches both candidate centerlines, but
            // flipping the northeast cell's diagonal would move its midpoint by nearly 20 m.
            var saddle = new WorldTerrainSampler([0f, 0f, 40f, 0f, 0f, 0f, 0f, 0f, 0f], 3, 3, FarStepM, 0f, 0f);
            var corner = GodotTerrainFastBuild.BuildFarPatch(saddle, FarStepM / 2, FarStepM / 2, 3, 3, FarStepM);
            return new GodotFarTerrainLod(corner, 2, 2).BuildIndices(4f).AsSpan().SequenceEqual(corner.Indices);
        }

        private static bool LodEdgesMatch(int[] indices, int end, int width, int depth)
        {
            var used = new Dictionary<(int, int), int>();
            var twiceArea = 0;
            for (int i = 0; i < end; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                int area = (b % width - a % width) * (c / width - a / width) - (b / width - a / width) * (c % width - a % width);
                if (area <= 0) return false;
                twiceArea += area;
                Count(a, b); Count(b, c); Count(c, a);
            }
            // Pair each exterior unit edge explicitly, then every edge must have exactly two uses.
            for (int x = 0; x < width - 1; x++)
            {
                Count(x, x + 1);
                int bottom = (depth - 1) * width + x;
                Count(bottom, bottom + 1);
            }
            for (int z = 0; z < depth - 1; z++)
            {
                int left = z * width, right = left + width - 1;
                Count(left, left + width); Count(right, right + width);
            }
            foreach (var uses in used.Values)
                if (uses != 2) return false;
            return twiceArea == 2 * (width - 1) * (depth - 1);

            void Count(int a, int b)
            {
                var edge = (Math.Min(a, b), Math.Max(a, b));
                used[edge] = used.GetValueOrDefault(edge) + 1;
            }
        }

        private static bool FarPatchSeamsMatch(WorldTerrainSampler terrain)
        {
            // The cropped world edge produces a rectangular final patch.
            var left = GodotTerrainFastBuild.BuildFarPatch(terrain, 0f, 384f, 65, 37, FarStepM);
            var right = GodotTerrainFastBuild.BuildFarPatch(terrain, 1024f, 384f, 23, 37, FarStepM);
            for (var z = 0; z < 37; z++)
            {
                int a = z * 65 + 64, b = z * 23;
                if (left.Verts[a] != right.Verts[b] || left.Normals[a] != right.Normals[b]) return false;
            }
            return Array.TrueForAll(right.Indices, index => (uint)index < right.Verts.Length);
        }

        private static bool RoadShelfIsProtected(WorldTerrainSampler terrain)
        {
            static float Grade(float x, float z, float y) => x == 32f ? 0f : 6f;
            var coords = new (int Gx, int Gz)[] { (0, 0), (1, 0) };
            var startup = GodotTerrainFastBuild.BuildTerrainBatchParallel(coords, terrain, 64f, 4f, Grade, (x, z) => x == 32f);
            var unprotected = GodotTerrainFastBuild.BuildTerrainTileCpu(terrain, 0f, 0f, 64f, 4f, 0f, Grade);
            const int center = 8 * 17 + 8;
            return startup[0].Verts[center].Y == 0f && unprotected.Verts[center].Y > 1f;
        }

        private static WorldTerrainSampler BuildTestMountainRange()
        {
            // A 15 m source raster against the 16 m far mesh exercises bilinear sampling between cells.
            const int side = 139;
            const float cell = 15f;
            var heights = new float[side * side];
            for (var z = 0; z < side; z++)
            for (var x = 0; x < side; x++)
            {
                var wx = (x + 0.5f) * cell;
                var wz = (z + 0.5f) * cell;
                var west = (wx - 480f) / 350f;
                var east = (wx - 1440f) / 450f;
                var across = (wz - 1024f) / 500f;
                heights[z * side + x] = 25f + MathF.Exp(-across * across)
                    * (390f * MathF.Exp(-west * west) + 540f * MathF.Exp(-east * east));
            }
            return new WorldTerrainSampler(heights, side, side, cell, 0f, 0f);
        }
    }
}
