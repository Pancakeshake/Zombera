// ZnmNavMesh.cs — Pure ZNM2 NavMesh data model, binary reader, triangle adjacency builder, and spatial index
// inside Zombera.Sim (noEngineReferences: true, netstandard2.1, C# 9).

using System;
using System.Collections.Generic;
using System.IO;

namespace Zombera.Sim.Nav
{
    public readonly struct ZnmTriangle
    {
        public readonly int A;
        public readonly int B;
        public readonly int C;
        public readonly byte Area;
        public readonly SimVec3 Centroid;

        public ZnmTriangle(int a, int b, int c, byte area, SimVec3 centroid)
        {
            A = a;
            B = b;
            C = c;
            Area = area;
            Centroid = centroid;
        }
    }

    /// <summary>
    ///     Walkable triangle mesh loaded from a ZNM2 binary export or synthesized from a local city grid.
    ///     Stores triangle-to-triangle portal adjacency so <see cref="ZnmNavQuery"/> runs pure A* + funnel.
    /// </summary>
    public sealed class ZnmNavMesh
    {
        public const uint MagicZnm2 = 0x324D4E5Au;
        public const ushort Version2 = 2;

        private readonly SimVec3[] _vertices;
        private readonly ZnmTriangle[] _triangles;
        private readonly int[] _neighbors; // 3 ints per triangle: edge AB, BC, CA (-1 if boundary)
        private readonly Dictionary<long, List<int>> _grid = new Dictionary<long, List<int>>();
        private readonly float _cellSize;

        public ZnmNavMesh(SimVec3[] vertices, ZnmTriangle[] triangles, float cellSize = 16f)
        {
            _vertices = vertices ?? Array.Empty<SimVec3>();
            _triangles = triangles ?? Array.Empty<ZnmTriangle>();
            _cellSize = cellSize >= 2f ? cellSize : 16f;
            _neighbors = new int[_triangles.Length * 3];
            for (var i = 0; i < _neighbors.Length; i++) _neighbors[i] = -1;
            BuildAdjacency();
            BuildGrid();
        }

        public int VertexCount => _vertices.Length;
        public int TriangleCount => _triangles.Length;
        public SimVec3 GetVertex(int index) => _vertices[index];
        public ZnmTriangle GetTriangle(int index) => _triangles[index];
        public int GetNeighbor(int triIndex, int edge) => _neighbors[triIndex * 3 + edge];

        public void GetEdgeVertices(int triIndex, int edge, out int v0, out int v1)
        {
            var t = _triangles[triIndex];
            if (edge == 0) { v0 = t.A; v1 = t.B; }
            else if (edge == 1) { v0 = t.B; v1 = t.C; }
            else { v0 = t.C; v1 = t.A; }
        }

        public bool FindSharedPortal(int fromTri, int toTri, out SimVec3 left, out SimVec3 right)
        {
            for (var e = 0; e < 3; e++)
            {
                if (_neighbors[fromTri * 3 + e] != toTri) continue;
                GetEdgeVertices(fromTri, e, out var v0, out var v1);
                left = _vertices[v0];
                right = _vertices[v1];
                return true;
            }
            left = _triangles[toTri].Centroid;
            right = left;
            return false;
        }

        public int FindTriangleNear(SimVec3 pos, float maxRadius, int areaMask, out SimVec3 closestPoint)
        {
            closestPoint = pos;
            if (_triangles.Length == 0) return -1;

            var r = SimMath.Max(0.5f, maxRadius);
            var minCx = SimMath.FloorToInt((pos.x - r) / _cellSize);
            var maxCx = SimMath.FloorToInt((pos.x + r) / _cellSize);
            var minCz = SimMath.FloorToInt((pos.z - r) / _cellSize);
            var maxCz = SimMath.FloorToInt((pos.z + r) / _cellSize);

            var bestTri = -1;
            var bestD2 = r * r;
            var bestPt = pos;

            for (var cx = minCx; cx <= maxCx; cx++)
            for (var cz = minCz; cz <= maxCz; cz++)
            {
                if (!_grid.TryGetValue(CellKey(cx, cz), out var list)) continue;
                for (var i = 0; i < list.Count; i++)
                {
                    var ti = list[i];
                    var tri = _triangles[ti];
                    if ((areaMask & (1 << tri.Area)) == 0) continue;

                    var a = _vertices[tri.A];
                    var b = _vertices[tri.B];
                    var c = _vertices[tri.C];
                    if (PointInTriXZ(pos.x, pos.z, a, b, c))
                    {
                        var y = InterpolateY(pos.x, pos.z, a, b, c);
                        closestPoint = new SimVec3(pos.x, y, pos.z);
                        return ti;
                    }

                    var pt = ClosestPointOnTriXZ(pos.x, pos.z, a, b, c);
                    var dx = pt.x - pos.x;
                    var dz = pt.z - pos.z;
                    var d2 = dx * dx + dz * dz;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        bestTri = ti;
                        bestPt = pt;
                    }
                }
            }

            if (bestTri >= 0) closestPoint = bestPt;
            return bestTri;
        }

        public static bool TryReadZnm2(byte[] data, out ZnmNavMesh mesh, out string error)
        {
            mesh = null;
            error = null;
            if (data == null || data.Length < 52) { error = "ZNM2 data too short"; return false; }

            using (var ms = new MemoryStream(data, false))
            using (var br = new BinaryReader(ms))
            {
                var magic = br.ReadUInt32();
                if (magic != MagicZnm2) { error = "invalid ZNM2 magic"; return false; }
                var version = br.ReadUInt16();
                if (version != Version2) { error = "unsupported ZNM2 version " + version; return false; }
                var headerBytes = br.ReadUInt16();
                br.ReadInt32(); // seed
                br.ReadInt32(); // cacheVersion
                br.ReadInt32(); // agentType
                var tileCount = br.ReadUInt32();
                var vertexCount = br.ReadUInt32();
                var triCount = br.ReadUInt32();
                br.ReadUInt32(); // linkCount
                br.ReadUInt32(); // doorCount
                br.ReadUInt32(); // stringCount
                br.ReadUInt32(); // stringsBytes
                br.ReadUInt32(); // flags

                ms.Position = headerBytes + (long)tileCount * 24L;
                if (ms.Position + (long)vertexCount * 12L + (long)triCount * 13L > data.Length)
                {
                    error = "truncated ZNM2 payload";
                    return false;
                }

                var verts = new SimVec3[vertexCount];
                for (var i = 0; i < verts.Length; i++)
                    verts[i] = new SimVec3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

                var tris = new ZnmTriangle[triCount];
                for (var i = 0; i < tris.Length; i++)
                {
                    var a = (int)br.ReadUInt32();
                    var b = (int)br.ReadUInt32();
                    var c = (int)br.ReadUInt32();
                    var area = br.ReadByte();
                    var cent = (verts[a] + verts[b] + verts[c]) * (1f / 3f);
                    tris[i] = new ZnmTriangle(a, b, c, area, cent);
                }

                mesh = new ZnmNavMesh(verts, tris);
                return true;
            }
        }

        /// <summary>Builds a walkable triangulated NavMesh grid with optional blocked rectangular footprints (buildings).</summary>
        public static ZnmNavMesh BuildFromGrid(
            float originX, float originZ, float cellMeters, int cols, int rows,
            Func<float, float, float> sampleY,
            Func<float, float, bool> isBlocked)
        {
            var vx = cols + 1;
            var vz = rows + 1;
            var verts = new SimVec3[vx * vz];
            for (var r = 0; r < vz; r++)
            for (var c = 0; c < vx; c++)
            {
                var wx = originX + c * cellMeters;
                var wz = originZ + r * cellMeters;
                var wy = sampleY != null ? sampleY(wx, wz) : 0f;
                verts[r * vx + c] = new SimVec3(wx, wy, wz);
            }

            var tris = new List<ZnmTriangle>(cols * rows * 2);
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                var cx = originX + (c + 0.5f) * cellMeters;
                var cz = originZ + (r + 0.5f) * cellMeters;
                if (isBlocked != null && isBlocked(cx, cz)) continue;

                var v00 = r * vx + c;
                var v10 = v00 + 1;
                var v01 = v00 + vx;
                var v11 = v01 + 1;

                var c1 = (verts[v00] + verts[v01] + verts[v11]) * (1f / 3f);
                var c2 = (verts[v00] + verts[v11] + verts[v10]) * (1f / 3f);
                tris.Add(new ZnmTriangle(v00, v01, v11, 0, c1));
                tris.Add(new ZnmTriangle(v00, v11, v10, 0, c2));
            }

            return new ZnmNavMesh(verts, tris.ToArray(), SimMath.Max(8f, cellMeters * 2f));
        }

        private void BuildAdjacency()
        {
            var edgeMap = new Dictionary<long, int>(_triangles.Length * 3);
            for (var ti = 0; ti < _triangles.Length; ti++)
            {
                for (var e = 0; e < 3; e++)
                {
                    GetEdgeVertices(ti, e, out var v0, out var v1);
                    var key = EdgeKey(v0, v1);
                    var revKey = EdgeKey(v1, v0);
                    if (edgeMap.TryGetValue(revKey, out var packed))
                    {
                        var otherTri = packed >> 2;
                        var otherEdge = packed & 3;
                        _neighbors[ti * 3 + e] = otherTri;
                        _neighbors[otherTri * 3 + otherEdge] = ti;
                    }
                    else if (!edgeMap.ContainsKey(key))
                    {
                        edgeMap[key] = (ti << 2) | e;
                    }
                }
            }
        }

        private void BuildGrid()
        {
            for (var ti = 0; ti < _triangles.Length; ti++)
            {
                var t = _triangles[ti];
                var a = _vertices[t.A];
                var b = _vertices[t.B];
                var c = _vertices[t.C];
                var minX = SimMath.Min(a.x, SimMath.Min(b.x, c.x));
                var maxX = SimMath.Max(a.x, SimMath.Max(b.x, c.x));
                var minZ = SimMath.Min(a.z, SimMath.Min(b.z, c.z));
                var maxZ = SimMath.Max(a.z, SimMath.Max(b.z, c.z));

                var cx0 = SimMath.FloorToInt(minX / _cellSize);
                var cx1 = SimMath.FloorToInt(maxX / _cellSize);
                var cz0 = SimMath.FloorToInt(minZ / _cellSize);
                var cz1 = SimMath.FloorToInt(maxZ / _cellSize);

                for (var cx = cx0; cx <= cx1; cx++)
                for (var cz = cz0; cz <= cz1; cz++)
                {
                    var key = CellKey(cx, cz);
                    if (!_grid.TryGetValue(key, out var list))
                    {
                        list = new List<int>(8);
                        _grid[key] = list;
                    }
                    list.Add(ti);
                }
            }
        }

        private static long EdgeKey(int a, int b) => ((long)a << 32) | (uint)b;
        private static long CellKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        private static float Cross2D(float ax, float az, float bx, float bz, float px, float pz) =>
            (bx - ax) * (pz - az) - (bz - az) * (px - ax);

        private static bool PointInTriXZ(float px, float pz, SimVec3 a, SimVec3 b, SimVec3 c)
        {
            var d1 = Cross2D(a.x, a.z, b.x, b.z, px, pz);
            var d2 = Cross2D(b.x, b.z, c.x, c.z, px, pz);
            var d3 = Cross2D(c.x, c.z, a.x, a.z, px, pz);
            var hasNeg = (d1 < -1e-5f) || (d2 < -1e-5f) || (d3 < -1e-5f);
            var hasPos = (d1 > 1e-5f) || (d2 > 1e-5f) || (d3 > 1e-5f);
            return !(hasNeg && hasPos);
        }

        private static float InterpolateY(float px, float pz, SimVec3 a, SimVec3 b, SimVec3 c)
        {
            var denom = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
            if (SimMath.Abs(denom) < 1e-6f) return (a.y + b.y + c.y) * (1f / 3f);
            var w1 = ((b.z - c.z) * (px - c.x) + (c.x - b.x) * (pz - c.z)) / denom;
            var w2 = ((c.z - a.z) * (px - c.x) + (a.x - c.x) * (pz - c.z)) / denom;
            var w3 = 1f - w1 - w2;
            return w1 * a.y + w2 * b.y + w3 * c.y;
        }

        private static SimVec3 ClosestPointOnTriXZ(float px, float pz, SimVec3 a, SimVec3 b, SimVec3 c)
        {
            var p1 = ClosestOnSeg(px, pz, a, b);
            var p2 = ClosestOnSeg(px, pz, b, c);
            var p3 = ClosestOnSeg(px, pz, c, a);
            var d1 = (p1.x - px) * (p1.x - px) + (p1.z - pz) * (p1.z - pz);
            var d2 = (p2.x - px) * (p2.x - px) + (p2.z - pz) * (p2.z - pz);
            var d3 = (p3.x - px) * (p3.x - px) + (p3.z - pz) * (p3.z - pz);
            if (d1 <= d2 && d1 <= d3) return p1;
            return d2 <= d3 ? p2 : p3;
        }

        private static SimVec3 ClosestOnSeg(float px, float pz, SimVec3 a, SimVec3 b)
        {
            var abx = b.x - a.x;
            var abz = b.z - a.z;
            var len2 = abx * abx + abz * abz;
            if (len2 < 1e-6f) return a;
            var t = SimMath.Clamp01(((px - a.x) * abx + (pz - a.z) * abz) / len2);
            return new SimVec3(a.x + abx * t, a.y + (b.y - a.y) * t, a.z + abz * t);
        }
    }
}
