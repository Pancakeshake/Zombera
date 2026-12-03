// Bridge girders, bank seats and barrel-vault tunnel linings share a graded road-local frame.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotCrossingMesh : IDisposable
    {
        private readonly SurfaceTool _shell = new(), _road = new();
        private SurfaceTool _boreLining, _boreDeck;
        private SurfaceTool _guardSteel;
        internal Material Steel { private get; set; }
        private bool _hasRampSurface;
        internal Material BoreConcrete { private get; set; }
        internal Material BoreAsphalt { private get; set; }
        private readonly RoadCrossing _span;
        private readonly Vector3 _forward, _right;
        private readonly float _length, _half, _slope;
        internal const float Spring = 3.4f, Vault = 2.6f;
        internal const float GirderDepth = 1.88f;
        internal const float CutEdge = 0.42f, WallOuterEdge = 0.82f;
        internal const float HeadwallFront = 0.12f, HeadwallBack = 0.72f;
        private readonly Func<float, float, float> _wallGround;

        public GodotCrossingMesh(RoadCrossing span, Func<float, float, float> wallGround = null)
        {
            _span = span;
            _wallGround = wallGround;
            var flat = span.End - span.Start;
            _length = flat.Length();
            _half = span.Width * 0.5f;
            _slope = (span.B.Y - span.A.Y) / _length;
            _forward = new Vector3(flat.X, 0f, flat.Y) / _length;
            _right = Vector3.Up.Cross(_forward);
            _shell.Begin(Mesh.PrimitiveType.Triangles);
            _road.Begin(Mesh.PrimitiveType.Triangles);
        }

        private Vector3 Local(float offset, float height, float station) =>
            _right * offset + Vector3.Up * (height + _slope * station) + _forward * station;

        public ArrayMesh Build(bool tunnel, WorldTerrainSampler terrain, Material concrete, Material asphalt,
            Dictionary<Vector2, List<Vector3>> bankRamps)
        {
            if (tunnel)
            {
                _boreLining = BeginSurface();
                _boreDeck = BeginSurface();
                BuildBarrel();
                BuildHeadwall(0f, 1, terrain);
                BuildHeadwall(_length, -1, terrain);
            }
            else
            {
                BuildBridge(terrain);
                BuildBankRails(bankRamps, terrain);
            }
            // Split at the crown to interpolate both edge distances correctly.
            RoadHalf(-_half, 0);
            RoadHalf(0, _half);
            AddRamps(bankRamps, terrain, tunnel);
            var mesh = new ArrayMesh();
            Commit(_shell, concrete, mesh);
            if (_guardSteel != null) Commit(_guardSteel, Steel ?? concrete, mesh);
            if (!tunnel || _hasRampSurface) Commit(_road, asphalt, mesh);
            if (tunnel)
            {
                Commit(_boreLining, BoreConcrete ?? concrete, mesh);
                Commit(_boreDeck, BoreAsphalt ?? asphalt, mesh);
            }
            return mesh;
        }

        private static SurfaceTool BeginSurface()
        {
            var surface = new SurfaceTool();
            surface.Begin(Mesh.PrimitiveType.Triangles);
            return surface;
        }

        private static void Commit(SurfaceTool surface, Material material, ArrayMesh mesh)
        {
            surface.SetMaterial(material);
            surface.GenerateTangents();
            surface.Commit(mesh);
        }

        private void AddRamps(Dictionary<Vector2, List<Vector3>> ramps, WorldTerrainSampler terrain, bool cut)
        {
            if (ramps.TryGetValue(_span.Start, out var a)) AddRamp(a, terrain, cut);
            if (ramps.TryGetValue(_span.End, out var b)) AddRamp(b, terrain, cut);
        }

        private void AddRamp(List<Vector3> path, WorldTerrainSampler terrain, bool cut)
        {
            if (cut)
            {
                BuildOpenCut(path, terrain);
                return;
            }
            float station = 0;
            var previousSide = RampSide(path, 0);
            for (int i = 1; i < path.Count; i++)
            {
                var a = path[i - 1] - _span.A; var b = path[i] - _span.A;
                float nextStation = station + a.DistanceTo(b);
                var nextSide = RampSide(path, i);
                SurfaceHalf(a, b, previousSide, nextSide, station, nextStation, -_half, 0);
                SurfaceHalf(a, b, previousSide, nextSide, station, nextStation, 0, _half);
                for (int side = -1; side <= 1; side += 2)
                {
                    var topA = a + side * _half * previousSide; var topB = b + side * _half * nextSide;
                    var lowA = topA + side * previousSide; var lowB = topB + side * nextSide;
                    float bedA = terrain.Sample(lowA.X + _span.A.X, lowA.Z + _span.A.Z) - _span.A.Y;
                    float bedB = terrain.Sample(lowB.X + _span.A.X, lowB.Z + _span.A.Z) - _span.A.Y;
                    lowA.Y = MathF.Min(topA.Y - 0.12f, bedA);
                    lowB.Y = MathF.Min(topB.Y - 0.12f, bedB);
                    Quad(topA, topB, lowB, lowA, side > 0);
                }
                previousSide = nextSide; station = nextStation;
            }
        }

        private Vector3 RampSide(List<Vector3> p, int i)
        {
            var dir = p[Math.Min(i + 1, p.Count - 1)] - p[Math.Max(i - 1, 0)];
            return Vector3.Up.Cross(dir).Normalized();
        }

        private void SurfaceHalf(Vector3 a, Vector3 b, Vector3 sideA, Vector3 sideB, float s, float end, float l, float r)
        {
            _hasRampSurface = true;
            var normal = (b - a).Cross(sideA).Normalized();
            Vertex(a, sideA, s, l); Vertex(a, sideA, s, r); Vertex(b, sideB, end, r);
            Vertex(a, sideA, s, l); Vertex(b, sideB, end, r); Vertex(b, sideB, end, l);
            void Vertex(Vector3 center, Vector3 side, float station, float x)
            {
                _road.SetNormal(normal);
                _road.SetColor(_span.DoubleYellow ? Colors.White : Colors.Black);
                _road.SetUV(new Vector2(x, station) / 4f);
                _road.SetUV2(new Vector2(x, _half - MathF.Abs(x)));
                _road.AddVertex(center + side * x);
            }
        }

        private void RoadHalf(float left, float right)
        {
            float entry = _boreDeck == null ? 0 : Mathf.Min(WalkRamp, _length * 0.5f);
            if (entry > 0) Strip(0, entry);
            if (_length - entry > entry) Strip(entry, _length - entry);
            if (entry > 0) Strip(_length - entry, _length);
            void Strip(float a, float b)
            {
                RoadVertex(left, a); RoadVertex(right, a); RoadVertex(right, b);
                RoadVertex(left, a); RoadVertex(right, b); RoadVertex(left, b);
            }
        }

        private void RoadVertex(float x, float station)
        {
            var surface = _boreDeck ?? _road;
            surface.SetNormal((Vector3.Up - _forward * _slope).Normalized());
            surface.SetColor(_span.DoubleYellow ? Colors.White : Colors.Black);
            surface.SetUV(new Vector2(x, station) / 4f);
            float shoulder = _boreDeck == null ? 0 : WalkWidth(_span.Width) * WalkTaper(station, _length);
            surface.SetUV2(new Vector2(x, _half - shoulder - MathF.Abs(x)));
            surface.AddVertex(Local(x, 0, station));
        }

        private void BuildBridge(WorldTerrainSampler terrain)
        {
            Box(0, -0.42f, _length * 0.5f, _span.Width + 1.6f, 0.80f, _length);
            for (int side = -1; side <= 1; side += 2)
            {
                Box(side * _half * 0.69f, -GirderDepth + 0.60f, _length * 0.5f, 0.68f, 1.20f, _length);
                Box(side * (_half + 0.31f), 0.16f, _length * 0.5f, 0.70f, 0.36f, _length);
                Box(side * (_half + 0.42f), 0.63f, _length * 0.5f, 0.32f, 0.62f, _length);
            }
            int spans = Math.Max(1, Mathf.CeilToInt(_length / 27f));
            for (int i = 0; i <= spans; i++)
            {
                float s = Mathf.Lerp(0.55f, _length - 0.55f, i / (float)spans);
                var head = _span.A + Local(0, -1.62f, s);
                float drop = MathF.Max(1.6f, head.Y - terrain.Sample(head.X, head.Z) + 0.65f);
                bool bank = i == 0 || i == spans;
                Box(0, -1.66f - drop * 0.5f, s, bank ? _span.Width + 1f : _span.Width * 0.48f, drop, bank ? 1.5f : 1.25f);
                Box(0, -1.68f, s, _span.Width * 0.88f, 0.52f, 1.8f);
            }
        }

        private void BuildBarrel()
        {
            Arch(0, _length, 0.45f, false);
            Arch(0, 1.45f, 0.85f, true);
            Arch(_length - 1.45f, _length, 0.85f, true);
            BuildWalks();
        }

        private void BuildOpenCut(List<Vector3> path, WorldTerrainSampler terrain)
        {
            var a = path[0] - _span.A;
            var b = path[^1] - _span.A;
            var side = RampSide(path, 0);
            float length = a.DistanceTo(b);
            SurfaceHalf(a, b, side, side, 0f, length, -_half, 0f);
            SurfaceHalf(a, b, side, side, 0f, length, 0f, _half);
            int steps = Math.Max(1, Mathf.CeilToInt(length / 1.5f));
            for (int k = -1; k <= 1; k += 2)
                CutWall(a, b, side * k, steps, k > 0, terrain);
        }

        private void CutWall(Vector3 a, Vector3 b, Vector3 outward, int steps, bool reverse, WorldTerrainSampler terrain)
        {
            var prev = CutWallSection(a, outward, terrain);
            for (int i = 1; i <= steps; i++)
            {
                var next = CutWallSection(a.Lerp(b, i / (float)steps), outward, terrain);
                Quad(prev.Foot, next.Foot, next.Lip, prev.Lip, reverse);
                Quad(prev.Lip, next.Lip, next.Cap, prev.Cap, reverse);
                Quad(prev.Cap, next.Cap, next.Back, prev.Back, reverse);
                prev = next;
            }
            Quad(prev.Foot, prev.Lip, prev.Cap, prev.Back, !reverse);
        }

        private (Vector3 Foot, Vector3 Lip, Vector3 Cap, Vector3 Back) CutWallSection(
            Vector3 center, Vector3 outward, WorldTerrainSampler terrain)
        {
            var foot = center + outward * (_half - 0.025f);
            var cap = center + outward * (_half + WallOuterEdge);
            var seam = center + outward * (_half + CutEdge);
            float soil = MathF.Max(GroundLocal(cap, terrain), GroundLocal(seam, terrain));
            cap.Y = MathF.Max(center.Y + 0.10f, soil + 0.13f);
            var lip = new Vector3(foot.X, cap.Y + 0.04f, foot.Z);
            var back = new Vector3(cap.X, MathF.Min(center.Y, soil) - 0.35f, cap.Z);
            foot.Y -= 0.15f;
            return (foot, lip, cap, back);
        }

        private float GroundLocal(Vector3 local, WorldTerrainSampler terrain)
        {
            var p = _span.A + local;
            return (_wallGround?.Invoke(p.X, p.Z) ?? terrain.Sample(p.X, p.Z)) - _span.A.Y;
        }

        private void BuildHeadwall(float station, int inward, WorldTerrainSampler terrain)
        {
            // Backfill terminates against the spandrel behind the projecting concrete arch ring.
            const int slices = 14;
            var prev = HeadSection(Mathf.Pi, station, inward, terrain);
            for (int i = 1; i <= slices; i++)
            {
                var next = HeadSection(Mathf.Pi * (1f - i / (float)slices), station, inward, terrain);
                Quad(prev.Base, next.Base, next.Crest, prev.Crest, inward < 0);
                Quad(prev.Crest, next.Crest, next.Back, prev.Back, inward < 0);
                prev = next;
            }
        }

        private (Vector3 Base, Vector3 Crest, Vector3 Back) HeadSection(
            float angle, float station, int inward, WorldTerrainSampler terrain)
        {
            float x = (_half + WallOuterEdge) * Mathf.Cos(angle);
            float y = Spring + (Vault + 0.66f) * Mathf.Sin(angle);
            var foot = Local(x, y, station + inward * HeadwallFront);
            var back = Local(x, y, station + inward * HeadwallBack);
            float top = MathF.Max(foot.Y + 0.12f, MathF.Max(GroundLocal(foot, terrain), GroundLocal(back, terrain)) + 0.14f);
            return (foot, new Vector3(foot.X, top, foot.Z), new Vector3(back.X, top - 0.03f, back.Z));
        }

        private Vector3 Point(Vector2 p, float s) => Local(p.X, p.Y, s);

        private void Arch(float start, float end, float thickness, bool collar)
        {
            Vector2 prev = new(-_half, -0.22f), outer = prev - Vector2.Right * thickness;
            const int steps = 14;
            for (int i = 0; i <= steps + 1; i++)
            {
                float angle = Mathf.Pi * (1f - Math.Min(i, steps) / (float)steps);
                Vector2 cur = new(_half * Mathf.Cos(angle), Spring + Vault * Mathf.Sin(angle));
                Vector2 nextOuter = cur + thickness * new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                if (i > steps) { cur.Y = -0.22f; nextOuter.Y = cur.Y; }
                if (!collar) Quad(Point(prev, start), Point(cur, start), Point(cur, end), Point(prev, end), true, _boreLining);
                Quad(Point(outer, start), Point(nextOuter, start), Point(nextOuter, end), Point(outer, end));
                if (collar)
                {
                    Quad(Point(outer, start), Point(nextOuter, start), Point(cur, start), Point(prev, start), true);
                    Quad(Point(outer, end), Point(nextOuter, end), Point(cur, end), Point(prev, end));
                }
                prev = cur; outer = nextOuter;
            }
        }

        private void Box(float x, float y, float s, float width, float height, float depth)
        {
            float l = x - width / 2, r = x + width / 2, lo = y - height / 2, hi = y + height / 2, a = s - depth / 2, b = s + depth / 2;
            var p = Local(l, lo, a); var q = Local(r, lo, a); var u = Local(l, hi, a); var v = Local(r, hi, a);
            var p2 = Local(l, lo, b); var q2 = Local(r, lo, b); var u2 = Local(l, hi, b); var v2 = Local(r, hi, b);
            Quad(u, v, v2, u2); Quad(p, p2, q2, q); Quad(p, q, v, u); Quad(q2, p2, u2, v2);
            Quad(p, u, u2, p2); Quad(q, q2, v2, v);
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool reverse = false, SurfaceTool surface = null)
        {
            surface ??= _shell;
            if (reverse) (b, d) = (d, b);
            var u = (b - a).Normalized();
            var n = (d - a).Cross(b - a).Normalized();
            var v = u.Cross(n);
            Emit(a); Emit(b); Emit(c); Emit(a); Emit(c); Emit(d);
            void Emit(Vector3 point)
            {
                surface.SetNormal(n);
                surface.SetUV(new Vector2(point.Dot(u), point.Dot(v)) / 2f);
                surface.AddVertex(point);
            }
        }

        public void Dispose() { _shell.Dispose(); _road.Dispose(); _guardSteel?.Dispose(); _boreLining?.Dispose(); _boreDeck?.Dispose(); }
    }
}
