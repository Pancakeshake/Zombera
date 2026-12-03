// The rendered inland mesh and water-height queries share the same triangles at every camera distance.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotInlandWater
    {
        internal readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C, bool IsLake);
        internal readonly List<Triangle> Triangles = new();
        private readonly Dictionary<Vector2I, List<int>> _buckets = new();
        private readonly List<Body> _bodies = new();
        private readonly GodotWorldSceneData _data;
        private readonly HashSet<int> _coveredCells = new();
        private readonly HashSet<Vector2I> _bedVertices = new();
        private const float BucketSize = 64f;

        private sealed class Body(bool lake)
        {
            internal readonly bool Lake = lake;
            internal readonly List<Vector3> Vertices = new();
            internal readonly List<Vector2> Flows = new();
            internal readonly List<int> Indices = new();
            internal void Vertex(Vector2 p, float level, Vector2 flow)
            {
                Vertices.Add(new(p.X, level, p.Y));
                Flows.Add(flow);
            }
        }

        private GodotInlandWater(GodotWorldSceneData data) => _data = data;

        internal static GodotInlandWater Build(GodotWorldSceneData data, WorldTerrainSampler terrain, GodotLotGrader grader)
        {
            var water = new GodotInlandWater(data);
            float Bed(Vector2 p)
            {
                float y = terrain.Sample(p.X, p.Y);
                return grader?.Grade(p.X, p.Y, y) ?? y;
            }
            foreach (var lake in data.Lakes) water.AddLake(lake, Bed);
            foreach (var river in data.Rivers) water.AddRiver(river, Bed);
            return water;
        }

        private void AddLake(GodotWorldSceneData.LakeOutline lake, Func<Vector2,float> bed)
        {
            var shore = lake.Shore;
            if (shore.Length > 2 && shore[0].DistanceSquaredTo(shore[^1]) < 0.001f) shore = shore[..^1];
            if (shore.Length < 3) return;
            // The old pixel surface also covered parts of the authored footprint that now drain.
            var indices = Geometry2D.TriangulatePolygon(shore);
            for (int i = 0; i < indices.Length; i += 3)
            {
                var a = shore[indices[i]]; var b = shore[indices[i+1]]; var c = shore[indices[i+2]];
                CoverLegacyCells(a, b, c);
            }
            Register(new LakeBasin(shore, bed).Fill(shore, lake.Level));
        }

        internal void AddMeshes(Node3D parent, Material material)
        {
            for (var i = 0; i < _bodies.Count; i++)
            {
                var body = _bodies[i];
                var normals = new Vector3[body.Vertices.Count];
                Array.Fill(normals, Vector3.Up);
                var kinds = new Vector2[normals.Length];
                Array.Fill(kinds, body.Lake ? Vector2.Down : Vector2.Right);
                using var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = body.Vertices.ToArray();
                arrays[(int)Mesh.ArrayType.Normal] = normals;
                arrays[(int)Mesh.ArrayType.TexUV] = body.Flows.ToArray();
                arrays[(int)Mesh.ArrayType.TexUV2] = kinds;
                arrays[(int)Mesh.ArrayType.Index] = body.Indices.ToArray();
                var mesh = new ArrayMesh();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                parent.AddChild(new MeshInstance3D { Name = (body.Lake ? "Lake_" : "River_") + i, Mesh = mesh,
                    MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            }
        }

        private void Register(Body body)
        {
            if (body.Indices.Count == 0) return;
            _bodies.Add(body);
            for (var i = 0; i < body.Indices.Count; i += 3)
            {
                var tri = new Triangle(body.Vertices[body.Indices[i]], body.Vertices[body.Indices[i + 1]],
                    body.Vertices[body.Indices[i + 2]], body.Lake);
                int index = Triangles.Count;
                Triangles.Add(tri);
                var lo = Xz(tri.A).Min(Xz(tri.B)).Min(Xz(tri.C));
                var hi = Xz(tri.A).Max(Xz(tri.B)).Max(Xz(tri.C));
                IndexTriangle(index, lo, hi);
                CoverLegacyCells(Xz(tri.A), Xz(tri.B), Xz(tri.C));
                ProtectBedVertices(Xz(tri.A), Xz(tri.B), Xz(tri.C), lo, hi);
            }
        }

        private void IndexTriangle(int index, Vector2 lo, Vector2 hi)
        {
            var min = Bucket(lo); var max = Bucket(hi);
            for (int z = min.Y; z <= max.Y; z++)
            for (int x = min.X; x <= max.X; x++)
            {
                var key = new Vector2I(x, z);
                if (!_buckets.TryGetValue(key, out var list)) _buckets.Add(key, list = new());
                list.Add(index);
            }
        }

        private void CoverLegacyCells(Vector2 a, Vector2 b, Vector2 c)
        {
            if (!_data.HasWater) return;
            var cell = _data.Cell;
            var origin = new Vector2(_data.OriginX, _data.OriginZ);
            var lo = a.Min(b).Min(c); var hi = a.Max(b).Max(c);
            var min = ((Vector2I)((lo - origin) / cell).Floor() - Vector2I.One * 2).Max(Vector2I.Zero);
            var max = ((Vector2I)((hi - origin) / cell).Floor() + Vector2I.One * 2).Min(new Vector2I(_data.GridW-1, _data.GridH-1));
            for (int z = min.Y; z <= max.Y; z++)
            for (int x = min.X; x <= max.X; x++)
            {
                var p = origin + new Vector2(x + 0.5f, z + 0.5f) * cell;
                if (InsideOrNear(p, a, b, c, cell * 1.8f)) _coveredCells.Add(z * _data.GridW + x);
            }
        }

        internal bool CoversRasterCell(int x, int z) => _coveredCells.Contains(z * _data.GridW + x);

        private const float GroundStep = GodotTerrainAndWaterBuilder.StepM;

        private void ProtectBedVertices(Vector2 a, Vector2 b, Vector2 c, Vector2 lo, Vector2 hi)
        {
            var fringe = Vector2.One * GroundStep;
            var min = (Vector2I)((lo-fringe)/GroundStep).Floor();
            var max = (Vector2I)((hi+fringe)/GroundStep).Ceil();
            for (int z = min.Y; z <= max.Y; z++)
            for (int x = min.X; x <= max.X; x++)
            {
                var key = new Vector2I(x, z);
                if (InsideOrNear((Vector2)key * GroundStep, a, b, c, GroundStep)) _bedVertices.Add(key);
            }
        }

        internal bool ProtectsBed(float x, float z) =>
            _bedVertices.Contains(new Vector2I(Mathf.RoundToInt(x/GroundStep), Mathf.RoundToInt(z/GroundStep)));

        internal bool TrySample(Vector2 p, out float y)
        {
            y = float.NegativeInfinity;
            if (!_buckets.TryGetValue(Bucket(p), out var indices)) return false;
            foreach (var index in indices)
            {
                var t = Triangles[index];
                var a = Xz(t.A); var ab = Xz(t.B) - a; var ac = Xz(t.C) - a;
                var area = ab.Cross(ac);
                if (MathF.Abs(area) < 0.0001f) continue;
                var q = p - a;
                var u = q.Cross(ac) / area; var v = ab.Cross(q) / area;
                if (u < -0.00001f || v < -0.00001f || u + v > 1.00001f) continue;
                y = MathF.Max(y, t.A.Y + u * (t.B.Y - t.A.Y) + v * (t.C.Y - t.A.Y));
            }
            return float.IsFinite(y);
        }

        private static bool InsideOrNear(Vector2 p, Vector2 a, Vector2 b, Vector2 c, float distance)
        {
            float ab = (b-a).Cross(p-a), bc = (c-b).Cross(p-b), ca = (a-c).Cross(p-c);
            if ((ab >= 0 && bc >= 0 && ca >= 0) || (ab <= 0 && bc <= 0 && ca <= 0)) return true;
            return DistanceToEdge(p,a,b) < distance || DistanceToEdge(p,b,c) < distance || DistanceToEdge(p,c,a) < distance;
        }

        private static float DistanceToEdge(Vector2 p, Vector2 a, Vector2 b)
        {
            var edge = b - a;
            return p.DistanceTo(a + edge * Math.Clamp((p-a).Dot(edge) / MathF.Max(0.0001f, edge.LengthSquared()), 0f, 1f));
        }

        private static Vector2 Xz(Vector3 p) => new(p.X, p.Z);
        private static Vector2I Bucket(Vector2 p) => (Vector2I)(p / BucketSize).Floor();
    }
}
