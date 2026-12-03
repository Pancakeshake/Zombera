// GodotTerrainFastBuild.cs — Pure-C# thread-safe O(1) road-clearance spatial index +
// Parallel.For terrain tile CPU mesh builder & parallel shore blur (EXP-039).
// ZERO Godot Engine native calls run on worker threads; ArrayMesh & Image upload stays on main thread.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public readonly record struct TerrainTileCpu(Vector3[] Verts, Vector3[] Normals, int[] Indices);

    public readonly record struct TerrainFastBuildSelfTestReport(bool Ok, int Tiles, int RoadChecks, bool ShoreMatch, string Error)
    {
        public string FormatSmokeLine() =>
            $"[TerrainFastBuild] SelfTest={(Ok ? "PASS" : "FAIL")} Tiles={Tiles} RoadChecks={RoadChecks} ShoreMatch={ShoreMatch}" +
            (Ok ? "" : $" Error={Error}");
    }

    // Zero-allocation, 100% thread-safe spatial segment index matching FindNearestRoad.Dist < HalfWidth + clearMargin.
    public sealed class GodotRoadClearanceIndex
    {
        private const float CellM = 16f;
        private readonly struct Seg { public readonly float Ax, Az, Ex, Ez, Len2, ClearSq; public Seg(float ax, float az, float bx, float bz, float clearR) { Ax = ax; Az = az; Ex = bx - ax; Ez = bz - az; Len2 = MathF.Max(1e-4f, Ex * Ex + Ez * Ez); ClearSq = clearR * clearR; } }
        private readonly Dictionary<long, Seg[]> _cells;

        public GodotRoadClearanceIndex(IReadOnlyList<RoadPolyline> polylines, float clearMarginM)
        {
            if (polylines == null || polylines.Count == 0) { _cells = new Dictionary<long, Seg[]>(0); return; }
            var temp = new Dictionary<long, List<Seg>>(4096);
            foreach (var road in polylines)
            {
                var pts = road?.pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                var hw = road.widthMeters > 0 ? road.widthMeters * 0.5f : 3.5f;
                var clearR = hw + clearMarginM;
                for (var i = 0; i + 1 < pts.Count; i++)
                {
                    float ax = pts[i].x, az = pts[i].y, bx = pts[i + 1].x, bz = pts[i + 1].y;
                    var seg = new Seg(ax, az, bx, bz, clearR);
                    var x0 = (int)MathF.Floor((MathF.Min(ax, bx) - clearR) / CellM);
                    var x1 = (int)MathF.Floor((MathF.Max(ax, bx) + clearR) / CellM);
                    var z0 = (int)MathF.Floor((MathF.Min(az, bz) - clearR) / CellM);
                    var z1 = (int)MathF.Floor((MathF.Max(az, bz) + clearR) / CellM);
                    for (var gz = z0; gz <= z1; gz++)
                    for (var gx = x0; gx <= x1; gx++)
                    {
                        var k = Key(gx, gz);
                        if (!temp.TryGetValue(k, out var list)) temp[k] = list = new List<Seg>(4);
                        list.Add(seg);
                    }
                }
            }
            _cells = new Dictionary<long, Seg[]>(temp.Count);
            foreach (var kv in temp) _cells[kv.Key] = kv.Value.ToArray();
        }

        public bool IsOnRoad(float x, float z)
        {
            if (_cells.Count == 0) return false;
            var k = Key((int)MathF.Floor(x / CellM), (int)MathF.Floor(z / CellM));
            if (!_cells.TryGetValue(k, out var segs)) return false;
            for (var i = 0; i < segs.Length; i++)
            {
                ref readonly var s = ref segs[i];
                var px = x - s.Ax;
                var pz = z - s.Az;
                var t = Math.Clamp((px * s.Ex + pz * s.Ez) / s.Len2, 0f, 1f);
                var dx = px - s.Ex * t;
                var dz = pz - s.Ez * t;
                if (dx * dx + dz * dz < s.ClearSq) return true;
            }
            return false;
        }

        private static long Key(int gx, int gz) => ((long)gx << 32) | (uint)gz;
    }

    public static class GodotTerrainFastBuild
    {
        public static TerrainTileCpu BuildTerrainTileCpu(WorldTerrainSampler t, float x0, float z0,
            float size, float step, float yOffset, Func<float, float, float, float> gradeFn) =>
            BuildTerrainTileCpu(t, x0, z0, size, step, yOffset, gradeFn, null);

        internal static TerrainTileCpu BuildTerrainTileCpu(WorldTerrainSampler terrain, float x0, float z0,
            float size, float step, float yOffset, Func<float, float, float, float> grade,
            Func<float, float, bool> protectRoad)
        {
            var side = (int)MathF.Round(size / step) + 1;
            var (vertices, normals) = SampleNearSurface(terrain, x0, z0, side, step, yOffset, grade, protectRoad);
            UpdateInteriorNormals(vertices, normals, side, step);
            return AppendPerimeterSkirts(vertices, normals, side, side, 24f);
        }

        internal static (Vector3[] Vertices, Vector3[] Normals) SampleNearSurface(WorldTerrainSampler terrain,
            float x0, float z0, int side, float step, float yOffset, Func<float, float, float, float> grade,
            Func<float, float, bool> protectRoad)
        {
            var surface = SampleTerrainSurface(terrain, x0, z0, side, side, step, yOffset, grade);
            SmoothShelves(surface.Item1, side, protectRoad);
            return surface;
        }

        internal static TerrainTileCpu BuildFarPatch(WorldTerrainSampler terrain, float x0, float z0,
            int width, int depth, float step, GodotCoastalBluffs bluffs = null)
        {
            float CliffHorizon(float x,float z,float y) => HorizonGrade(x,z,bluffs.Horizon(x,z,y));
            var (vertices, normals) = SampleTerrainSurface(terrain, x0, z0, width, depth, step, 0f, bluffs == null ? HorizonGrade : CliffHorizon);
            return AppendPerimeterSkirts(vertices, normals, width, depth, 24f);
        }

        // Keep the distant mesh below the near mesh in their overlap without moving the intertidal contour.
        internal static float HorizonGrade(float x, float z, float height)
        {
            float distance = MathF.Abs(height);
            float contactOffset = MathF.Min(0.008f, distance*0.04f);
            return height - Mathf.Lerp(contactOffset, 0.35f, Mathf.SmoothStep(1.5f, 4f, distance));
        }

        private static (Vector3[], Vector3[]) SampleTerrainSurface(WorldTerrainSampler terrain, float x0, float z0,
            int width, int depth, float step, float yOffset, Func<float, float, float, float> grade)
        {
            var vertices = new Vector3[width * depth];
            var normals = new Vector3[vertices.Length];
            var stride = width + 2;
            var heights = ArrayPool<float>.Shared.Rent(stride * (depth + 2));
            try
            {
                // The outside ring gives adjoining patches identical base normals along shared edges.
                for (var z = 0; z < depth + 2; z++)
                for (var x = 0; x < stride; x++)
                {
                    float wx = x0 + (x - 1) * step, wz = z0 + (z - 1) * step;
                    var h = terrain.Sample(wx, wz);
                    heights[z * stride + x] = grade == null ? h : grade(wx, wz, h);
                }
                for (var z = 0; z < depth; z++)
                for (var x = 0; x < width; x++)
                {
                    var i = z * width + x;
                    var p = (z + 1) * stride + x + 1;
                    vertices[i] = new Vector3(x0 + x * step, heights[p] + yOffset, z0 + z * step);
                    normals[i] = SurfaceNormal(heights[p + 1] - heights[p - 1], heights[p + stride] - heights[p - stride], step);
                }
            }
            finally { ArrayPool<float>.Shared.Return(heights); }
            return (vertices, normals);
        }

        private static Vector3 SurfaceNormal(float dx, float dz, float step) =>
            new Vector3(-dx, 2f * step, -dz).Normalized();

        private static void UpdateInteriorNormals(Vector3[] vertices, Vector3[] normals, int side, float step)
        {
            for (var z = 1; z < side - 1; z++)
            for (var x = 1; x < side - 1; x++)
            {
                var i = z * side + x;
                normals[i] = SurfaceNormal(vertices[i + 1].Y - vertices[i - 1].Y,
                    vertices[i + side].Y - vertices[i - side].Y, step);
            }
        }

        private static void SmoothShelves(Vector3[] vertices, int side, Func<float, float, bool> protectRoad)
        {
            var roadLock = protectRoad == null ? null : new sbyte[vertices.Length];
            var source = ArrayPool<float>.Shared.Rent(vertices.Length);
            try
            {
                for (var pass = 0; pass < 3; pass++)
                {
                    for (var i = 0; i < vertices.Length; i++) source[i] = vertices[i].Y;
                    // Both border rings retain their base heights so adjacent chunks line up.
                    for (var z = 2; z < side - 2; z++)
                        SmoothShelfRow(vertices, source, roadLock, side, z, protectRoad);
                }
            }
            finally { ArrayPool<float>.Shared.Return(source); }
        }

        private static void SmoothShelfRow(Vector3[] vertices, float[] source, sbyte[] roadLock,
            int side, int z, Func<float, float, bool> protectRoad)
        {
            for (var x = 2; x < side - 2; x++)
            {
                var i = z * side + x;
                var blurred = ShelfHeight(source, side, i);
                if (roadLock != null && blurred > source[i])
                {
                    if (roadLock[i] == 0)
                        roadLock[i] = protectRoad(vertices[i].X, vertices[i].Z) ? (sbyte)1 : (sbyte)-1;
                    if (roadLock[i] == 1) continue;
                }
                vertices[i].Y = blurred;
            }
        }

        private static float ShelfHeight(float[] source, int side, int center)
        {
            float lo = source[center], hi = lo;
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
            {
                var sample = source[center + dz * side + dx];
                lo = MathF.Min(lo, sample);
                hi = MathF.Max(hi, sample);
            }
            if (hi - lo < 1.2f || (lo < 0f && hi > 0f)) return source[center];
            float sum = 0f;
            for (var dz = -2; dz <= 2; dz++)
            for (var dx = -2; dx <= 2; dx++)
                sum += source[center + dz * side + dx];
            float blurred = sum / 25f;
            // A narrow grounded islet or tidal cut can sit wholly inside this five-sample kernel.
            return (source[center] < 0f && blurred >= 0f) || (source[center] > 0f && blurred <= 0f)
                ? source[center] : blurred;
        }

        // EXP-053: Mirror Track A's 24m double-sided downward perimeter skirts so prebaked Gate 3 near tiles
        // never bypass skirt seam closure against FarGround (fixes 07-storm-rain dark horizon slits).
        private static TerrainTileCpu AppendPerimeterSkirts(Vector3[] verts, Vector3[] normals, int width, int depth, float dropM)
        {
            var edgeSegs = 2 * (width + depth - 2);
            var gridIdxCount = (width - 1) * (depth - 1) * 6;
            var outVerts = new Vector3[verts.Length + edgeSegs * 2];
            var outNorms = new Vector3[normals.Length + edgeSegs * 2];
            var outIdx = new int[gridIdxCount + edgeSegs * 12];
            Array.Copy(verts, outVerts, verts.Length);
            Array.Copy(normals, outNorms, normals.Length);
            var ip = 0;
            for (var gz = 0; gz < depth - 1; gz++)
            for (var gx = 0; gx < width - 1; gx++)
            {
                var i0 = gz * width + gx;
                outIdx[ip++] = i0; outIdx[ip++] = i0 + 1; outIdx[ip++] = i0 + width;
                outIdx[ip++] = i0 + 1; outIdx[ip++] = i0 + width + 1; outIdx[ip++] = i0 + width;
            }
            var vp = verts.Length;
            var down = new Vector3(0f, dropM, 0f);
            void AddSkirt(int a, int b)
            {
                var aa = vp++; outVerts[aa] = verts[a] - down; outNorms[aa] = normals[a];
                var bb = vp++; outVerts[bb] = verts[b] - down; outNorms[bb] = normals[b];
                outIdx[ip++] = a; outIdx[ip++] = b; outIdx[ip++] = bb; outIdx[ip++] = a; outIdx[ip++] = bb; outIdx[ip++] = aa;
                outIdx[ip++] = a; outIdx[ip++] = bb; outIdx[ip++] = b; outIdx[ip++] = a; outIdx[ip++] = aa; outIdx[ip++] = bb;
            }
            for (var gx = 0; gx < width - 1; gx++) { AddSkirt(gx, gx + 1); AddSkirt((depth - 1) * width + gx + 1, (depth - 1) * width + gx); }
            for (var gz = 0; gz < depth - 1; gz++) { AddSkirt((gz + 1) * width, gz * width); AddSkirt(gz * width + (width - 1), (gz + 1) * width + (width - 1)); }
            return new TerrainTileCpu(outVerts, outNorms, outIdx);
        }

        public static Dictionary<long, TerrainTileCpu> BuildTerrainBatchParallel(
            IReadOnlyList<(int Gx, int Gz)> coords, WorldTerrainSampler terrain, float tileM, float stepM,
            Func<float, float, float, float> gradeFn) =>
            BuildTerrainBatchParallel(coords, terrain, tileM, stepM, gradeFn, null);

        internal static Dictionary<long, TerrainTileCpu> BuildTerrainBatchParallel(
            IReadOnlyList<(int Gx, int Gz)> coords, WorldTerrainSampler terrain, float tileM, float stepM,
            Func<float, float, float, float> gradeFn, Func<float, float, bool> protectRoad)
        {
            var results = new TerrainTileCpu[coords.Count];
            Parallel.For(0, coords.Count, i =>
            {
                var (gx, gz) = coords[i];
                results[i] = BuildTerrainTileCpu(terrain, gx * tileM, gz * tileM, tileM, stepM, 0f, gradeFn, protectRoad);
            });
            var map = new Dictionary<long, TerrainTileCpu>(coords.Count);
            for (var i = 0; i < coords.Count; i++)
                map[((long)coords[i].Gx << 32) | (uint)coords[i].Gz] = results[i];
            return map;
        }

        public static byte[] BlurShoreMaskParallel(byte[] waterMask, int w, int h)
        {
            var len = w * h;
            var f = ArrayPool<float>.Shared.Rent(len);
            var tmp = ArrayPool<float>.Shared.Rent(len);
            try
            {
                for (var i = 0; i < len; i++) f[i] = waterMask[i] != 0 ? 1f : 0f;
                for (var pass = 0; pass < 6; pass++)
                {
                    var src = f; var dst = tmp;
                    Parallel.For(0, h, z =>
                    {
                        for (var x = 0; x < w; x++)
                        {
                            float sum = 0f; int n = 0;
                            for (var dz = -1; dz <= 1; dz++)
                            {
                                var nz = z + dz;
                                if (nz < 0 || nz >= h) continue;
                                for (var dx = -1; dx <= 1; dx++)
                                {
                                    var nx = x + dx;
                                    if (nx < 0 || nx >= w) continue;
                                    sum += src[nz * w + nx]; n++;
                                }
                            }
                            dst[z * w + x] = sum / n;
                        }
                    });
                    (f, tmp) = (tmp, f);
                }
                var bytes = new byte[len];
                for (var i = 0; i < len; i++) bytes[i] = (byte)Math.Clamp((int)(f[i] * 255f), 0, 255);
                return bytes;
            }
            finally
            {
                ArrayPool<float>.Shared.Return(f);
                ArrayPool<float>.Shared.Return(tmp);
            }
        }

        public static TerrainFastBuildSelfTestReport RunHeadlessSelfTest()
        {
            var hArr = new float[32 * 32];
            for (var i = 0; i < hArr.Length; i++) hArr[i] = (i % 32 > 14 ? 4.5f : 1.0f) + (i / 32) * 0.1f;
            var sampler = new WorldTerrainSampler(hArr, 32, 32, 8f, 0f, 0f);
            var coords = new (int, int)[] { (0, 0), (1, 0), (0, 1), (1, 1) };
            var par = BuildTerrainBatchParallel(coords, sampler, 64f, 8f, null);
            foreach (var (gx, gz) in coords)
            {
                var ser = BuildTerrainTileCpu(sampler, gx * 64f, gz * 64f, 64f, 8f, 0f, null);
                var got = par[((long)gx << 32) | (uint)gz];
                if (got.Verts.Length != ser.Verts.Length) return new TerrainFastBuildSelfTestReport(false, 0, 0, false, "Vert len mismatch");
                for (var k = 0; k < ser.Verts.Length; k++)
                    if (got.Verts[k] != ser.Verts[k] || got.Normals[k] != ser.Normals[k])
                        return new TerrainFastBuildSelfTestReport(false, 0, 0, false, "Parallel tile parity mismatch");
            }
            var road = new RoadPolyline { widthMeters = 8f, pointsXZ = new List<UnityEngine.Vector2> { new(10f, 10f), new(90f, 40f) } };
            var idx = new GodotRoadClearanceIndex(new[] { road }, 0.5f);
            var checks = 0;
            for (var z = 0; z <= 100; z += 5)
            for (var x = 0; x <= 100; x += 5)
            {
                float ex = 80f, ez = 30f, t = Math.Clamp(((x - 10f) * ex + (z - 10f) * ez) / (ex * ex + ez * ez), 0f, 1f);
                float dx = x - (10f + ex * t), dz = z - (10f + ez * t);
                var expected = MathF.Sqrt(dx * dx + dz * dz) < 4.5f;
                if (idx.IsOnRoad(x, z) != expected) return new TerrainFastBuildSelfTestReport(false, coords.Length, checks, false, $"Road mismatch at ({x},{z})");
                checks++;
            }
            var wm = new byte[16 * 16]; wm[8 * 16 + 8] = 1; wm[8 * 16 + 9] = 1;
            var sh = BlurShoreMaskParallel(wm, 16, 16);
            var shoreOk = sh[8 * 16 + 8] > 0 && sh[0] == 0;
            return new TerrainFastBuildSelfTestReport(shoreOk, coords.Length, checks, shoreOk, shoreOk ? "" : "Shore blur check failed");
        }
    }
}
