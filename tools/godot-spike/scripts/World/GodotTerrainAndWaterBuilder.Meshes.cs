// GodotTerrainAndWaterBuilder.Meshes.cs — mesh generation for terrain grid tiles and water-cell quads.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainAndWaterBuilder
    {
        internal static ArrayMesh BuildFarTerrainMesh(WorldTerrainSampler terrain, float x0, float z0, int cellsX, int cellsZ)
            => BuildFarCoastalTerrainMesh(terrain,x0,z0,cellsX,cellsZ,null);

        private static ArrayMesh BuildFarCoastalTerrainMesh(WorldTerrainSampler terrain, float x0, float z0, int cellsX, int cellsZ, GodotCoastalBluffs bluffs)
        {
            if (bluffs != null && !bluffs.Touches(x0-FarStepM,z0-FarStepM,x0+(cellsX+1)*FarStepM,z0+(cellsZ+1)*FarStepM)) bluffs=null;
            var tile = GodotTerrainFastBuild.BuildFarPatch(terrain, x0, z0, cellsX + 1, cellsZ + 1, FarStepM, bluffs);
            var coast = GodotFarTerrainCoast.Build(terrain, tile, cellsX, cellsZ, FarStepM, bluffs);
            var builder = new GodotFarTerrainLod(tile, cellsX, cellsZ, coast);
            using var lods = new Godot.Collections.Dictionary();
            var baseIndices = coast?.RefineIndices(tile.Indices) ?? tile.Indices;
            var previousCount = baseIndices.Length;
            foreach (var errorM in GodotFarTerrainLod.ErrorLimitsM)
            {
                var indices = builder.BuildIndices(errorM);
                if (coast != null) indices = coast.RefineIndices(indices);
                if (indices.Length >= previousCount * 0.9f) continue;
                // Twice the certified error keeps each switch within one pixel at the game's 2 px threshold.
                lods[2f * errorM] = indices;
                previousCount = indices.Length;
            }
            return MakeMesh(coast?.Vertices ?? tile.Verts, coast?.Normals ?? tile.Normals, baseIndices, lods, bluffs);
        }

        public static ArrayMesh BuildTerrainGrid(WorldTerrainSampler t, float x0, float z0, float size, float step, float yOffset = 0f, GodotLotGrader grader = null)
        {
            var tile = GodotTerrainFastBuild.BuildTerrainTileCpu(t, x0, z0, size, step, yOffset,
                grader == null ? null : grader.Grade, grader == null ? null : grader.ProtectGroundShelf);
            return MakeMesh(tile.Verts, tile.Normals, tile.Indices, bluffs: grader?.Bluffs);
        }

        private static ArrayMesh MakeMesh(Vector3[] verts, Vector3[] normals, int[] indices,
            Godot.Collections.Dictionary lods = null, GodotCoastalBluffs bluffs = null)
        {
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.Index] = indices;
            if (bluffs?.RockCoordinates(verts) is { } coverage) arrays[(int)Mesh.ArrayType.TexUV2]=coverage;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, lods: lods);
            return mesh;
        }

        // Refine the breaking zone while retaining the original apron and water-level queries.
        private ArrayMesh BuildWaterQuads(float x0, float z0, float size)
        {
            var d = _data;
            int gx0 = Math.Max(0, (int)MathF.Floor((x0 - d.OriginX) / d.Cell)), gz0 = Math.Max(0, (int)MathF.Floor((z0 - d.OriginZ) / d.Cell));
            int gx1 = Math.Min(d.GridW - 1, (int)MathF.Ceiling((x0 + size - d.OriginX) / d.Cell) - 1);
            int gz1 = Math.Min(d.GridH - 1, (int)MathF.Ceiling((z0 + size - d.OriginZ) / d.Cell) - 1);
            _breakingCells ??= FindBreakingCells();
            var surface = new SurfMesh();
            for (var gz = gz0; gz <= gz1; gz++)
            for (var gx = gx0; gx <= gx1; gx++)
            {
                if (!TryGetWaterCell(gx, gz, out var heights)) continue;
                var key = new Vector2I(gx, gz);
                var origin = new Vector2(d.OriginX + gx * d.Cell, d.OriginZ + gz * d.Cell);
                if (_breakingCells.Contains(key)) surface.AddBreakerCell(origin, d.Cell, key, _breakingCells);
                else surface.AddQuad(origin, d.Cell, heights);
            }
            return surface.Build();
        }

        internal bool TrySampleWaterSurface(float x, float z, out float y, out bool inlandWater)
        {
            inlandWater = _inlandWater.TrySample(new Vector2(x, z), out y);
            if (inlandWater) return true;
            y = 0f;
            if (!_data.HasWater) return false;
            var index = _data.CellIndex(x, z);
            if (index < 0) return false;
            int gx = index % _data.GridW, gz = index / _data.GridW;
            if (!TryGetWaterCell(gx, gz, out var h)) return false;
            var u = (x - (_data.OriginX + gx * _data.Cell)) / _data.Cell;
            var v = (z - (_data.OriginZ + gz * _data.Cell)) / _data.Cell;
            // Same diagonal as the two triangles emitted by BuildWaterQuads.
            y = u + v <= 1f ? h.X + u * (h.Y - h.X) + v * (h.Z - h.X)
                : h.W + (1f - u) * (h.Z - h.W) + (1f - v) * (h.Y - h.W);
            return true;
        }

        private bool TryGetWaterCell(int gx, int gz, out Vector4 heights)
        {
            var y = WaterLevelAt(gx, gz);
            heights = new Vector4(y, y, y, y);
            if (!float.IsFinite(y)) return false;
            if (y != 0f && _inlandWater.CoversRasterCell(gx, gz)) return false;
            if (y <= 2.5f) return true;
            // Omit isolated drainage pixels and steep highland runoff, as in the near water mesh.
            if (CountWetNeighbors8(gx, gz) < 4) return false;
            var d = _data;
            float x = d.OriginX + gx * d.Cell, z = d.OriginZ + gz * d.Cell;
            var t = _scene.Terrain;
            float a = t.Sample(x, z), b = t.Sample(x+d.Cell, z), c = t.Sample(x, z+d.Cell), e = t.Sample(x+d.Cell, z+d.Cell);
            if (MathF.Max(MathF.Max(a,b), MathF.Max(c,e)) - MathF.Min(MathF.Min(a,b), MathF.Min(c,e)) > 0.70f) return false;
            heights = new Vector4(MathF.Min(y, a+0.10f), MathF.Min(y, b+0.10f), MathF.Min(y, c+0.10f), MathF.Min(y, e+0.10f));
            return true;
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
                float ax = d.OriginX + bx * d.Cell, az = d.OriginZ + bz * d.Cell;
                float ex = d.OriginX + Math.Min(bx + block, d.GridW) * d.Cell;
                float ez = d.OriginZ + Math.Min(bz + block, d.GridH) * d.Cell;
                verts.Add(new Vector3(ax, y, az)); verts.Add(new Vector3(ex, y, az)); verts.Add(new Vector3(ax, y, ez));
                verts.Add(new Vector3(ex, y, az)); verts.Add(new Vector3(ex, y, ez)); verts.Add(new Vector3(ax, y, ez));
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
                if (y != 0f && _inlandWater.CoversRasterCell(gx, gz)) continue;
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
