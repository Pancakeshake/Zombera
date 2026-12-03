// GodotTerrainAndWaterBuilder.Meshes.cs — mesh generation for terrain grid tiles and water-cell quads.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainAndWaterBuilder
    {
        private static readonly Dictionary<int, int[]> GridIndexCache = new();

        // Square grid of n x n vertices; normals from central differences that read past the tile edge so seams match.
        public static ArrayMesh BuildTerrainGrid(WorldTerrainSampler t, float x0, float z0, float size, float step, float yOffset = 0f, GodotLotGrader grader = null)
        {
            var n = (int)MathF.Round(size / step) + 1;
            var verts = new Vector3[n * n];
            var normals = new Vector3[n * n];
            static float H(WorldTerrainSampler tt, GodotLotGrader g, float sx, float sz) {
                var y = tt.Sample(sx, sz);
                return g == null ? y : g.Grade(sx, sz, y);
            }
            // EXP-024: sample H() once per vertex into an (n+2)x(n+2) padded grid (1-ring border gives
            // seam-exact edge normals) instead of 5x per vertex -> ~5x fewer Grade()/road scans per build.
            var m = n + 2;
            var pad = new float[m * m];
            for (var pz = 0; pz < m; pz++)
            for (var px = 0; px < m; px++)
                pad[pz * m + px] = H(t, grader, x0 + (px - 1) * step, z0 + (pz - 1) * step);
            for (var gz = 0; gz < n; gz++)
            for (var gx = 0; gx < n; gx++)
            {
                int pc = (gz + 1) * m + (gx + 1);
                verts[gz * n + gx] = new Vector3(x0 + gx * step, pad[pc] + yOffset, z0 + gz * step);
                var dx = pad[pc + 1] - pad[pc - 1];
                var dz = pad[pc + m] - pad[pc - m];
                normals[gz * n + gx] = new Vector3(-dx, 2f * step, -dz).Normalized();
            }
            // gate3-r10 #2: soften abrupt rectangular bank shelves. Blur interior heights only; the
            // outer two rings stay at raw sampled height so adjacent chunk edges remain identical.
            // Never allow shelf blur to lift road-corridor vertices upward through sloped asphalt lanes.
            var roadLock = grader != null ? new sbyte[verts.Length] : null;
            for (var bpass = 0; bpass < 3; bpass++)
            {
                var src = new float[verts.Length];
                for (var k = 0; k < verts.Length; k++) src[k] = verts[k].Y;
                for (var gz = 2; gz < n - 2; gz++)
                for (var gx = 2; gx < n - 2; gx++)
                {
                    int c = gz * n + gx;
                    float lo = src[c], hi = src[c];
                    for (var dz = -1; dz <= 1; dz++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        float v = src[(gz + dz) * n + gx + dx];
                        if (v < lo) lo = v;
                        if (v > hi) hi = v;
                    }
                    if (hi - lo < 1.2f) continue; // only real shelves, leave gentle slopes untouched
                    float sum = 0f; int cnt = 0;
                    for (var dz = -2; dz <= 2; dz++)
                    for (var dx = -2; dx <= 2; dx++) { sum += src[(gz + dz) * n + gx + dx]; cnt++; }
                    var blurred = sum / cnt;
                    if (roadLock != null && blurred > src[c])
                    {
                        if (roadLock[c] == 0)
                            roadLock[c] = grader.IsNearRoad(verts[c].X, verts[c].Z, 1.8f) ? (sbyte)1 : (sbyte)-1;
                        if (roadLock[c] == 1) continue;
                    }
                    verts[c].Y = blurred;
                }
            }
            // R25-C1: far-ground tiles are smooth parabolic domes that read as flat paper cutouts; carve real
            // ridged-multifractal alpine crests into high (>155 m) interior verts so distant peaks get 3D aretes.
            // Done after the shelf blur so the sharp crests survive, before the normal recompute so they get lit.
            if (grader == null && step >= 16f)
            {
                for (var cz = 1; cz < n - 1; cz++)
                for (var cx = 1; cx < n - 1; cx++)
                {
                    int ci = cz * n + cx;
                    float h = verts[ci].Y - yOffset;
                    if (h <= 155f) continue;
                    verts[ci].Y = AlpineCarve(verts[ci].X, verts[ci].Z, h) + yOffset;
                }
            }
            for (var gz = 1; gz < n - 1; gz++)
            for (var gx = 1; gx < n - 1; gx++)
            {
                int c = gz * n + gx;
                float hdx = verts[c + 1].Y - verts[c - 1].Y;
                float hdz = verts[c + n].Y - verts[c - n].Y;
                normals[c] = new Vector3(-hdx, 2f * step, -hdz).Normalized();
            }
            // 8m downward perimeter skirts on all 4 tile borders close LOD horizon gaps (07 P0) and hillside steps (01).
            var vList = new List<Vector3>(verts);
            var nList = new List<Vector3>(normals);
            var iList = new List<int>(GridIndices(n));
            var down = new Vector3(0f, 24f, 0f);
            void Skirt(int a, int b) // top edge a->b; double-sided wall down to -8m, reusing border normals for seamless shading
            {
                int aa = vList.Count; vList.Add(verts[a] - down); nList.Add(normals[a]);
                int bb = vList.Count; vList.Add(verts[b] - down); nList.Add(normals[b]);
                iList.Add(a); iList.Add(b); iList.Add(bb); iList.Add(a); iList.Add(bb); iList.Add(aa);
                iList.Add(a); iList.Add(bb); iList.Add(b); iList.Add(a); iList.Add(aa); iList.Add(bb);
            }
            for (var gx = 0; gx < n - 1; gx++) { Skirt(gx, gx + 1); Skirt((n - 1) * n + gx + 1, (n - 1) * n + gx); }
            for (var gz = 0; gz < n - 1; gz++) { Skirt((gz + 1) * n, gz * n); Skirt(gz * n + (n - 1), (gz + 1) * n + (n - 1)); }
            return MakeMesh(vList.ToArray(), nList.ToArray(), iList.ToArray());
        }

        // Ridged-multifractal alpine relief for distant far-ground peaks: compresses bulbous >300 m domes and
        // carves serrated crests/saddles along angled world-space ridge axes, blended in smoothly over 155..240 m.
        private static float AlpineCarve(float x, float z, float h)
        {
            float t = Math.Clamp((h - 155f) / 85f, 0f, 1f);
            t = t * t * (3f - 2f * t);
            float baseH = h > 300f ? 300f + (h - 300f) * 0.62f : h;
            // R26-C1: two BROAD diagonal ridge axes only (720 m + 360 m wavelengths) — zero vertex-to-vertex
            // zig-zag, so distant faces read as smooth monumental slopes, not bright TV-static stippling.
            float ax = x * 0.80f + z * 0.60f, az = -x * 0.60f + z * 0.80f;
            float r0 = 1f - MathF.Abs(Noise2(ax * (1f / 720f), az * (1f / 720f)) * 2f - 1f);
            float r1 = 1f - MathF.Abs(Noise2(ax * (1f / 360f), az * (1f / 360f)) * 2f - 1f);
            float ridge = r0 * r0 * 0.70f + r1 * r1 * 0.30f;
            // R36-C1: one BOLD diagonal buttress spur + an adjacent incised shadow gully per far face,
            // ~750 m period at high amplitude so they read through golden-hour haze (720/360 m ridges washed out).
            float spur = MathF.Sin(az * (1f / 120f));
            float bold = spur >= 0f ? spur * spur : -(spur * spur) * 1.5f; // gully carved deeper than the spur rises
            // R37-C1: taller spur + deeper gully so the sunlit buttress and shadowed valley normals diverge sharply pre-fog.
            return baseH + (ridge - 0.5f) * 70f * t + bold * 58f * t;
        }

        private static float Noise2(float x, float z)
        {
            float ix = MathF.Floor(x), iz = MathF.Floor(z);
            float fx = x - ix, fz = z - iz;
            fx = fx * fx * (3f - 2f * fx); fz = fz * fz * (3f - 2f * fz);
            float a = Hash(ix, iz), b = Hash(ix + 1f, iz);
            float c = Hash(ix, iz + 1f), d = Hash(ix + 1f, iz + 1f);
            return (a * (1f - fx) + b * fx) * (1f - fz) + (c * (1f - fx) + d * fx) * fz;
        }

        private static float Hash(float x, float z)
        {
            float p = MathF.Sin(x * 127.1f + z * 311.7f) * 43758.5453f;
            return p - MathF.Floor(p);
        }

        private static int[] GridIndices(int n)
        {
            if (GridIndexCache.TryGetValue(n, out var cached)) return cached;
            var idx = new int[(n - 1) * (n - 1) * 6];
            var p = 0;
            for (var gz = 0; gz < n - 1; gz++)
            for (var gx = 0; gx < n - 1; gx++)
            {
                var i0 = gz * n + gx;
                idx[p++] = i0; idx[p++] = i0 + 1; idx[p++] = i0 + n;
                idx[p++] = i0 + 1; idx[p++] = i0 + n + 1; idx[p++] = i0 + n;
            }
            return GridIndexCache[n] = idx;
        }

        private static ArrayMesh MakeMesh(Vector3[] verts, Vector3[] normals, int[] indices)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.Index] = indices;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }

        // One quad per water cell plus a one-cell shore apron (terrain hides the part above ground).
        private ArrayMesh BuildWaterQuads(float x0, float z0, float size)
        {
            var d = _data;
            int gx0 = Math.Max(0, (int)MathF.Floor((x0 - d.OriginX) / d.Cell)), gz0 = Math.Max(0, (int)MathF.Floor((z0 - d.OriginZ) / d.Cell));
            int gx1 = Math.Min(d.GridW - 1, (int)MathF.Ceiling((x0 + size - d.OriginX) / d.Cell) - 1);
            int gz1 = Math.Min(d.GridH - 1, (int)MathF.Ceiling((z0 + size - d.OriginZ) / d.Cell) - 1);
            var verts = new List<Vector3>();
            for (var gz = gz0; gz <= gz1; gz++)
            for (var gx = gx0; gx <= gx1; gx++)
            {
                var y = WaterLevelAt(gx, gz);
                if (float.IsNaN(y)) continue;
                float ax = d.OriginX + gx * d.Cell, az = d.OriginZ + gz * d.Cell, bx = ax + d.Cell, bz = az + d.Cell;
                if (y > 2.5f)
                {
                    // Skip isolated inland drainage speckles & steep hillside cells that fragment across dry meadows (01-day eastern field).
                    if (CountWetNeighbors8(gx, gz) < 4) continue;
                    float t00 = _scene.Terrain.Sample(ax, az), t10 = _scene.Terrain.Sample(bx, az);
                    float t01 = _scene.Terrain.Sample(ax, bz), t11 = _scene.Terrain.Sample(bx, bz);
                    float minC = MathF.Min(MathF.Min(t00, t10), MathF.Min(t01, t11));
                    float maxC = MathF.Max(MathF.Max(t00, t10), MathF.Max(t01, t11));
                    if (maxC - minC > 0.70f) continue;
                    Vector3 aa = new(ax, MathF.Min(y, t00 + 0.10f), az), ba = new(bx, MathF.Min(y, t10 + 0.10f), az);
                    Vector3 ab = new(ax, MathF.Min(y, t01 + 0.10f), bz), bb = new(bx, MathF.Min(y, t11 + 0.10f), bz);
                    verts.Add(aa); verts.Add(ba); verts.Add(ab);
                    verts.Add(ba); verts.Add(bb); verts.Add(ab);
                }
                else
                {
                    Vector3 aa = new(ax, y, az), ba = new(bx, y, az), ab = new(ax, y, bz), bb = new(bx, y, bz);
                    verts.Add(aa); verts.Add(ba); verts.Add(ab);
                    verts.Add(ba); verts.Add(bb); verts.Add(ab);
                }
            }
            if (verts.Count == 0) return null;
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
            var normals = new Vector3[verts.Count];
            Array.Fill(normals, Vector3.Up);
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }

        // Coarse water for beyond the streamed tiles: one quad per block x block cells holding any water.
        private ArrayMesh BuildFarWater(int block)
        {
            var d = _data;
            var verts = new List<Vector3>();
            for (var bz = 0; bz < d.GridH; bz += block)
            for (var bx = 0; bx < d.GridW; bx += block)
            {
                var y = BlockWaterY(bx, bz, block);
                if (float.IsNaN(y)) continue;
                float ax = d.OriginX + bx * d.Cell, az = d.OriginZ + bz * d.Cell, s = block * d.Cell;
                verts.Add(new Vector3(ax, y, az)); verts.Add(new Vector3(ax + s, y, az)); verts.Add(new Vector3(ax, y, az + s));
                verts.Add(new Vector3(ax + s, y, az)); verts.Add(new Vector3(ax + s, y, az + s)); verts.Add(new Vector3(ax, y, az + s));
            }
            if (verts.Count == 0) return null;
            var normals = new Vector3[verts.Count];
            Array.Fill(normals, Vector3.Up);
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }

        private float BlockWaterY(int bx, int bz, int block)
        {
            var d = _data;
            float maxY = float.NaN, minY = float.NaN;
            for (var gz = bz; gz < Math.Min(bz + block, d.GridH); gz++)
            for (var gx = bx; gx < Math.Min(bx + block, d.GridW); gx++)
            {
                if (d.WaterMask[gz * d.GridW + gx] == 0) continue;
                var y = SurfaceY(gx, gz);
                if (float.IsNaN(maxY) || y > maxY) maxY = y;
                if (float.IsNaN(minY) || y < minY) minY = y;
            }
            // Skip blocks straddling a steep mountain stream or any elevated highland creek (EXP-053: prevents dark slits on distant hills).
            if (maxY - minY > 0.8f || maxY > 2.5f) return float.NaN;
            return maxY;
        }

        private int CountWetNeighbors8(int gx, int gz)
        {
            var d = _data;
            int count = 0;
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0) continue;
                int nx = gx + dx, nz = gz + dz;
                if (nx >= 0 && nz >= 0 && nx < d.GridW && nz < d.GridH && d.WaterMask[nz * d.GridW + nx] > 0) count++;
            }
            return count;
        }

        // Surface Y of a water cell, or of its wettest 8-neighbour for the shore apron; NaN when dry.
        private float WaterLevelAt(int gx, int gz)
        {
            var d = _data;
            var i = gz * d.GridW + gx;
            if (d.WaterMask[i] > 0) return SurfaceY(gx, gz);
            var best = float.NaN;
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
            {
                int nx = gx + dx, nz = gz + dz;
                if (nx < 0 || nz < 0 || nx >= d.GridW || nz >= d.GridH || d.WaterMask[nz * d.GridW + nx] == 0) continue;
                var y = SurfaceY(nx, nz);
                if (float.IsNaN(best) || y > best) best = y;
            }
            // Drop dry downhill apron cells whose borrowed neighbour water level overhangs
            // this cell's terrain by > 0.6 m, else they render as flat stepped bands (01-day).
            if (!float.IsNaN(best) && best - SurfaceY(gx, gz) > 0.6f) return float.NaN;
            return best;
        }

        private float SurfaceY(int gx, int gz)
        {
            var d = _data;
            var y = d.WaterSurface != null ? d.WaterSurface[gz * d.GridW + gx] : float.NaN;
            if (float.IsFinite(y) && y > -1000f) return y;
            return _scene.Terrain.Sample(d.OriginX + (gx + 0.5f) * d.Cell, d.OriginZ + (gz + 0.5f) * d.Cell) + 0.15f;
        }
    }
}
