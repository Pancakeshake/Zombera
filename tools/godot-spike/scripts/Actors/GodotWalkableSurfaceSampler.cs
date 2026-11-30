// GodotWalkableSurfaceSampler.cs — Zero-GC 4 m XZ spatial hash grid over the rendered
// RoadNetwork/ZomberaRoads mesh triangles with exact 2D barycentric height sampling.
// Auto-refreshes when road mesh RID, surface count, or AABB changes on streaming updates.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotWalkableSurfaceSampler
    {
        private const float InvCellSize = 0.25f;
        private const float BaryEps = -1e-4f;

        private struct RoadTri { public float Ax, Ay, Az, Bx, By, Bz, Cx, Cy, Cz; }

        private readonly List<RoadTri> _tris = new(4096);
        private readonly Dictionary<long, List<int>> _grid = new(2048);

        private MeshInstance3D _roadNode;
        private Rid _cachedMeshRid;
        private int _cachedSurfaceCount = -1, _scanThrottle;
        private Aabb _cachedAabb;
        private Transform3D _cachedXform;
        private Func<float, float, float> _modifiedTerrainSampler;

        public int IndexedTriangleCount => _tris.Count;

        public void SetModifiedTerrainSampler(Func<float, float, float> sampler) => _modifiedTerrainSampler = sampler;

        public float SampleModifiedHeight(WorldTerrainSampler terrain, float x, float z) =>
            _modifiedTerrainSampler != null ? _modifiedTerrainSampler(x, z) : (terrain != null ? terrain.Sample(x, z) : 0f);

        public void SyncFromRoot(Node3D worldRoot)
        {
            if (worldRoot == null) return;
            if (_roadNode == null || !GodotObject.IsInstanceValid(_roadNode) || _roadNode.Mesh == null)
            {
                if (_scanThrottle++ % 15 != 0 && _roadNode == null && _scanThrottle > 2) return;
                _roadNode = FindRoadMeshNode(worldRoot);
                if (_roadNode == null || _roadNode.Mesh == null) return;
            }

            var mesh = _roadNode.Mesh;
            var rid = mesh.GetRid(); var surfCount = mesh.GetSurfaceCount();
            var aabb = mesh.GetAabb(); var xform = _roadNode.GlobalTransform;
            if (rid == _cachedMeshRid && surfCount == _cachedSurfaceCount && aabb == _cachedAabb && xform == _cachedXform) return;

            _cachedMeshRid = rid; _cachedSurfaceCount = surfCount; _cachedAabb = aabb; _cachedXform = xform;
            RebuildSpatialGrid(mesh, xform, surfCount);
        }

        public float SampleGroundY(WorldTerrainSampler terrain, float x, float z)
        {
            var baseY = SampleModifiedHeight(terrain, x, z);
            if (_tris.Count == 0) return baseY;
            if (!_grid.TryGetValue(PackCell((int)MathF.Floor(x * InvCellSize), (int)MathF.Floor(z * InvCellSize)), out var cell)) return baseY;

            var bestY = baseY;
            for (var i = 0; i < cell.Count; i++)
            {
                var t = _tris[cell[i]];
                if (TryEvalBarycentricY(in t, x, z, out var y) && y > bestY) bestY = y;
            }
            return bestY;
        }

        private void RebuildSpatialGrid(Mesh mesh, Transform3D xform, int surfCount)
        {
            _tris.Clear();
            foreach (var kv in _grid) kv.Value.Clear();
            var isId = xform == Transform3D.Identity;
            for (var s = 0; s < surfCount; s++)
            {
                if (mesh is ArrayMesh am && am.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) continue;
                var arr = mesh.SurfaceGetArrays(s);
                if (arr == null || arr.Count <= (int)Mesh.ArrayType.Vertex) continue;
                var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (verts == null || verts.Length < 3) continue;
                var idx = arr.Count > (int)Mesh.ArrayType.Index ? arr[(int)Mesh.ArrayType.Index].AsInt32Array() : null;
                var hasIdx = idx != null && idx.Length >= 3;
                var triCount = hasIdx ? idx.Length / 3 : verts.Length / 3;
                for (var t = 0; t < triCount; t++)
                {
                    var i0 = hasIdx ? idx[t * 3] : t * 3;
                    var i1 = hasIdx ? idx[t * 3 + 1] : t * 3 + 1;
                    var i2 = hasIdx ? idx[t * 3 + 2] : t * 3 + 2;
                    if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length) continue;
                    IndexTriangle(isId ? verts[i0] : xform * verts[i0], isId ? verts[i1] : xform * verts[i1], isId ? verts[i2] : xform * verts[i2]);
                }
            }
        }

        private void IndexTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            if (MathF.Abs((b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z)) < 1e-4f) return;
            var triIdx = _tris.Count;
            _tris.Add(new RoadTri { Ax = a.X, Ay = a.Y, Az = a.Z, Bx = b.X, By = b.Y, Bz = b.Z, Cx = c.X, Cy = c.Y, Cz = c.Z });

            var minX = (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)) * InvCellSize);
            var maxX = (int)MathF.Floor(MathF.Max(a.X, MathF.Max(b.X, c.X)) * InvCellSize);
            var minZ = (int)MathF.Floor(MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) * InvCellSize);
            var maxZ = (int)MathF.Floor(MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) * InvCellSize);
            for (var cx = minX; cx <= maxX; cx++)
                for (var cz = minZ; cz <= maxZ; cz++)
                {
                    var key = PackCell(cx, cz);
                    if (!_grid.TryGetValue(key, out var list)) { list = new List<int>(8); _grid[key] = list; }
                    list.Add(triIdx);
                }
        }

        private static bool TryEvalBarycentricY(in RoadTri t, float px, float pz, out float y)
        {
            var v0x = t.Cx - t.Ax; var v0z = t.Cz - t.Az;
            var v1x = t.Bx - t.Ax; var v1z = t.Bz - t.Az;
            var v2x = px - t.Ax; var v2z = pz - t.Az;
            var denom = v0x * v1z - v1x * v0z;
            if (MathF.Abs(denom) < 1e-6f) { y = 0f; return false; }
            var inv = 1f / denom;
            var u = (v2x * v1z - v1x * v2z) * inv;
            var v = (v0x * v2z - v2x * v0z) * inv;
            var w = 1f - u - v;
            if (u < BaryEps || v < BaryEps || w < BaryEps) { y = 0f; return false; }
            y = w * t.Ay + v * t.By + u * t.Cy;
            return true;
        }

        private static MeshInstance3D FindRoadMeshNode(Node node)
        {
            if (node is MeshInstance3D mi && mi.Mesh != null)
            {
                var n = mi.Name.ToString();
                if (n.Equals("RoadNetwork", StringComparison.OrdinalIgnoreCase) || n.Equals("ZomberaRoads", StringComparison.OrdinalIgnoreCase)
                    || (n.Contains("Road", StringComparison.OrdinalIgnoreCase) && !n.Contains("Sign", StringComparison.OrdinalIgnoreCase) && !n.Contains("Prop", StringComparison.OrdinalIgnoreCase)))
                    return mi;
            }
            for (var i = 0; i < node.GetChildCount(); i++) { var found = FindRoadMeshNode(node.GetChild(i)); if (found != null) return found; }
            return null;
        }

        private static long PackCell(int cx, int cz) => ((long)cx << 32) | (uint)cz;
    }
}
