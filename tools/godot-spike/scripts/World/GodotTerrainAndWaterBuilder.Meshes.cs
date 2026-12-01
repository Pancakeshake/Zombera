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
                    verts[c].Y = sum / cnt;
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
                // Above sea level, hug the slope so hillside creeks never cantilever flat quads over steep terrain.
                float CY(float cx, float cz) => y > 2.5f ? MathF.Min(y, _scene.Terrain.Sample(cx, cz) + 0.10f) : y;
                Vector3 aa = new(ax, CY(ax, az), az), ba = new(bx, CY(bx, az), az), ab = new(ax, CY(ax, bz), bz), bb = new(bx, CY(bx, bz), bz);
                verts.Add(aa); verts.Add(ba); verts.Add(ab);
                verts.Add(ba); verts.Add(bb); verts.Add(ab);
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
            // Skip blocks straddling a steep mountain stream: a flat MAX-Y far-water slab
            // there cantilevers a dark slit across distant misty hills (07-storm P0).
            if (maxY - minY > 0.8f) return float.NaN;
            return maxY;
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
