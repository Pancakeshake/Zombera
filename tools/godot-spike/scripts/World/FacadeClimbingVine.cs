// A single rooted creeper in kit-local metres. Both surfaces stream with their owning house.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class FacadeClimbingVine
    {
        private const string Foliage = "res://assets/shared_surface_library/Foliage/foliage_grass_blade/foliage_grass_blade.tres";
        private const string Wood = "res://assets/shared_surface_library/Timber/rough_wood/rough_wood_rail.tres";
        private static ShaderMaterial _leafMaterial;
        private static readonly Color[] LeafColours = {
            Color.Color8(70, 110, 70).SrgbToLinear(), Color.Color8(114, 141, 112).SrgbToLinear(),
            Color.Color8(94, 97, 49).SrgbToLinear(), Color.Color8(112, 118, 92).SrgbToLinear()
        };
        // A shallow stem notch, rounded basal lobes and a tapered, off-centre blade.
        private static readonly Vector2[] LeafRim = {
            new(0.02f, 0.09f), new(-0.20f, -0.09f), new(-0.42f, -0.08f), new(-0.59f, 0.06f),
            new(-0.65f, 0.30f), new(-0.42f, 0.32f), new(-0.38f, 0.53f), new(-0.15f, 0.81f),
            new(0.08f, 1.07f), new(0.31f, 0.70f), new(0.43f, 0.48f), new(0.39f, 0.35f),
            new(0.61f, 0.32f), new(0.56f, 0.10f), new(0.40f, -0.05f), new(0.23f, -0.08f)
        };

        private readonly Vector3 _origin, _along, _out;
        private readonly float _width;
        private readonly List<Rect2> _openings = new();
        private readonly Random _random;
        private readonly SurfaceTool _stems, _leaves;
        private float _top, _maturity;
        private bool _reachesEave, _hasLeaves;

        internal static MeshInstance3D Build(KitGroundFloor floor, KitEntrance facade, int seed,
            Func<Vector3, float> groundY, Mesh exterior = null, float maturity = 1f,
            float maxClimbM = float.PositiveInfinity)
        {
            var ring = facade?.Component >= 0 && facade.Component < (floor?.Outlines?.Length ?? 0)
                ? floor.Outlines[facade.Component] : null;
            if (ring == null || (uint)facade.Segment >= ring.Length || ring.Length < 3) return null;
            var a = ring[facade.Segment];
            var b = ring[(facade.Segment + 1) % ring.Length];
            if (a?.Length != 2 || b?.Length != 2) return null;
            var start = new Vector3(a[0], 0, a[1]);
            var span = new Vector3(b[0], 0, b[1]) - start;
            if (span.LengthSquared() < 1f) return null;
            using var stems = new SurfaceTool();
            using var leaves = new SurfaceTool();
            var vine = new FacadeClimbingVine(start, span, facade, seed, stems, leaves);
            vine.AddOpenings(floor.Thresholds);
            vine.AddOpenings(floor.Windows);
            if (floor.UpperFloors != null)
                foreach (var upper in floor.UpperFloors) { vine.AddOpenings(upper.Windows); vine.AddOpenings(upper.Doors); }
            float threshold = floor.Doors is { Length: > 0 } ? floor.Doors[0].Y : floor.GroundY;
            float column = vine.RootColumn(facade);
            if (!float.IsFinite(column)) return null;
            var foot = vine.Point(new Vector2(column, threshold), 0.11f);
            float soil = groundY?.Invoke(foot) ?? floor.GroundY;
            if (!float.IsFinite(soil)) return null;
            float eave = EaveAt(exterior, foot, threshold + 1.8f, threshold + floor.StoreyHeight) - 0.08f;
            if (eave < soil + 0.5f) return null;
            vine._maturity = Mathf.Clamp(maturity, 0f, 1f);
            vine._top = soil + Mathf.Min(eave - soil, maxClimbM) * Mathf.Lerp(0.19f, 1f, vine._maturity);
            vine._reachesEave = eave - vine._top < 0.18f;
            return vine.Grow(column, soil - 0.045f);
        }

        private FacadeClimbingVine(Vector3 origin, Vector3 span, KitEntrance facade, int seed, SurfaceTool stems, SurfaceTool leaves)
        {
            _origin = origin;
            _width = span.Length();
            _along = span / _width;
            _out = new Vector3(facade.Nx, 0, facade.Nz).Normalized();
            _random = new Random(seed);
            _stems = stems;
            _leaves = leaves;
        }

        private void AddOpenings(KitEntrance[] list)
        {
            if (list == null) return;
            foreach (var slot in list)
            {
                var pos = new Vector3(slot.X, slot.Y, slot.Z) - _origin;
                if (Mathf.Abs(pos.Dot(_out)) > 0.2f || _out.Dot(new Vector3(slot.Nx, 0, slot.Nz)) < 0.9f) continue;
                _openings.Add(new Rect2(pos.Dot(_along) - slot.Width * 0.5f, slot.Y, slot.Width, slot.Height).Grow(0.09f));
            }
        }

        private float RootColumn(KitEntrance facade)
        {
            float anchor = (new Vector3(facade.X, 0, facade.Z) - _origin).Dot(_along);
            float best = float.NegativeInfinity, column = float.NaN;
            for (float u = 0.22f; u < _width - 0.18f; u += 0.12f)
            {
                float gap = Mathf.Min(u, _width - u);
                foreach (var opening in _openings)
                    gap = Mathf.Min(gap, Mathf.Max(opening.Position.X - u, u - opening.End.X));
                if (gap < 0.065f) continue;
                // A strip of solid masonry beside the requested opening is the preferred climbing route.
                float score = Mathf.Min(gap, 0.78f) - 0.028f * Mathf.Abs(u - anchor);
                if (score > best) { best = score; column = u; }
            }
            return column;
        }

        private MeshInstance3D Grow(float column, float rootY)
        {
            _stems.Begin(Mesh.PrimitiveType.Triangles);
            _leaves.Begin(Mesh.PrimitiveType.Triangles);
            if (_leafMaterial == null)
            {
                _leafMaterial = (ShaderMaterial)GD.Load<ShaderMaterial>(Foliage).Duplicate();
                _leafMaterial.SetShaderParameter("wind_strength", 0f);
            }
            _stems.SetMaterial(GD.Load<Material>(Wood));
            _leaves.SetMaterial(_leafMaterial);
            var last = new Vector2(column, rootY);
            int steps = Math.Clamp(Mathf.CeilToInt((_top - rootY) / 0.20f), 5, 110);
            float phase = Range(0, Mathf.Tau);
            int nextFork = 2, side = _random.Next(2) == 0 ? 1 : -1;
            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps;
                var next = new Vector2(column + Mathf.Sin(t * 9f + phase) * 0.13f + Mathf.Sin(t * 21f) * 0.055f,
                    Mathf.Lerp(rootY, _top, t));
                if (!Clear(next, 0.035f)) next.X = column;
                Stem(last, next, Mathf.Lerp(0.031f, 0.007f, t));
                if (i == nextFork)
                {
                    Shoot(next, side, Range(0.52f, 1.73f) * Mathf.Lerp(0.36f, 1f, _maturity), false);
                    if (_random.Next(4) != 0) side = -side;
                    nextFork += _random.Next(2, 5) + Mathf.RoundToInt(2f * (1f - _maturity));
                }
                last = next;
            }
            if (_reachesEave)
            {
                Shoot(last, -1, Range(1.5f, 2.5f), true);
                Shoot(last, 1, Range(1.8f, 2.9f), true);
            }
            else
            {
                Leaf(last, side * 0.7f, 0.10f);
                Leaf(last, -side * 0.96f, 0.088f);
            }
            if (!_hasLeaves) return null;
            _stems.GenerateTangents();
            var mesh = _stems.Commit();
            _leaves.GenerateTangents();
            _leaves.Commit(mesh);
            return new MeshInstance3D { Name = "ClimbingVine", Mesh = mesh };
        }

        private void Shoot(Vector2 start, int side, float reach, bool eave)
        {
            var last = start;
            float phase = Range(0, Mathf.Tau), curve = Range(3.2f, 7.6f), slope = Range(0.018f, 0.14f);
            int steps = Mathf.CeilToInt(reach / 0.135f);
            int nextSprig = _random.Next(1, 4);
            for (int i = 0; i < steps; i++)
            {
                float t = (i + 1f) / steps;
                float bend = Mathf.Sin(t * curve + phase);
                float y = eave ? Mathf.Lerp(last.Y, _top - 0.21f + bend * 0.09f, 0.45f)
                    : Mathf.Min(_top - 0.15f, last.Y + slope + 0.095f * bend);
                var next = new Vector2(last.X + side * Range(0.075f, 0.19f), y);
                if (!Clear(next, 0.055f)) next = last + new Vector2(0, 0.125f);
                if (!Clear(next, 0.055f) || next.Y > _top) break;
                Stem(last, next, Mathf.Lerp(0.012f, 0.0025f, t));
                if (i == nextSprig)
                {
                    Branchlet(next, side, eave);
                    nextSprig += _random.Next(2, 5);
                }
                else if (_random.Next(3) == 0) Leaf(next, Range(-1.7f, 1.7f), Range(0.064f, 0.11f));
                last = next;
            }
        }

        private void Branchlet(Vector2 last, int side, bool trailing)
        {
            int count = trailing ? _random.Next(4, 9) : _random.Next(3, 6);
            float lean = side * Range(-0.09f, 0.12f), phase = Range(0, Mathf.Tau);
            float rise = trailing ? -Range(0.065f, 0.11f) : Range(-0.035f, 0.11f);
            for (int j = 0; j < count; j++)
            {
                float t = (j + 1f) / count;
                var next = last + new Vector2(lean + Mathf.Sin(phase + t * 3.8f) * 0.05f, rise - t * 0.018f);
                if (!Clear(next, 0.085f) || next.Y > _top) break;
                Stem(last, next, Mathf.Lerp(0.008f, 0.002f, t));
                if (trailing && t > 0.76f) break;
                float size = Range(0.068f, 0.128f) * (1.06f - t * 0.22f);
                Leaf(next, Range(-1.45f, 1.45f), size);
                if (_random.Next(4) != 0) Leaf(next.Lerp(last, 0.48f), side * Range(0.9f, 2.4f), size * Range(0.68f, 0.98f));
                last = next;
            }
        }

        private bool Clear(Vector2 p, float edge)
        {
            if (p.X < edge || p.X > _width - edge) return false;
            foreach (var rect in _openings)
                if (rect.Grow(edge).HasPoint(p)) return false;
            return true;
        }

        private Vector3 Point(Vector2 p, float depth) => _origin + _along * p.X + Vector3.Up * p.Y + _out * depth;
        private float Range(float a, float b) => Mathf.Lerp(a, b, (float)_random.NextDouble());

        private void Stem(Vector2 a, Vector2 b, float radius)
        {
            var axis = (b - a).Normalized();
            var lateral = new Vector2(-axis.Y, axis.X) * radius;
            var midA = Point(a, 0.105f + radius);
            var midB = Point(b, 0.105f + radius);
            var rightA = Point(a + lateral, 0.09f);
            var rightB = Point(b + lateral, 0.09f);
            var leftA = Point(a - lateral, 0.09f);
            var leftB = Point(b - lateral, 0.09f);
            Quad(_stems, leftA, leftB, midB, midA, Colors.White);
            Quad(_stems, midA, midB, rightB, rightA, Colors.White);
        }

        private void Leaf(Vector2 at, float angle, float size)
        {
            size *= Mathf.Lerp(0.67f, 1f, _maturity);
            var dir = new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle));
            var across = new Vector2(-dir.Y, dir.X) * Range(0.78f, 1.19f);
            var center = at + dir * (size * 0.41f);
            if (!Clear(center, size * 0.76f)) return;
            _hasLeaves = true;
            float lift = Range(0.018f, 0.039f), roll = Range(-0.037f, 0.037f);
            var ridge = Point(center, 0.12f + lift);
            var tint = LeafColours[0].Lerp(LeafColours[_random.Next(LeafColours.Length)], Range(0.2f, 0.78f));
            var last = LeafRim[^1];
            foreach (var rim in LeafRim)
            {
                var a = Point(at + (across * last.X + dir * last.Y) * size, 0.119f + last.Y * lift * 0.45f + last.X * roll);
                var b = Point(at + (across * rim.X + dir * rim.Y) * size, 0.119f + rim.Y * lift * 0.45f + rim.X * roll);
                Triangle(_leaves, ridge, a, b, tint);
                last = rim;
            }
        }

        private void Quad(SurfaceTool surface, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color tint)
        {
            Triangle(surface, a, b, c, tint);
            Triangle(surface, a, c, d, tint);
        }

        private void Triangle(SurfaceTool surface, Vector3 a, Vector3 b, Vector3 c, Color tint)
        {
            var normal = (b - a).Cross(c - a).Normalized();
            if (normal.Dot(_out) > 0) (b, c) = (c, b);
            else normal = -normal;
            Vertex(surface, a, normal, tint);
            Vertex(surface, b, normal, tint);
            Vertex(surface, c, normal, tint);
        }

        private void Vertex(SurfaceTool surface, Vector3 p, Vector3 normal, Color tint)
        {
            surface.SetNormal(normal);
            surface.SetColor(tint);
            surface.SetUV(new Vector2(0.5f + ((p - _origin).Dot(_along) % 0.25f) * 1.6f, 0.5f + (p.Y % 0.25f) * 1.6f));
            surface.AddVertex(p);
        }

        private static float EaveAt(Mesh exterior, Vector3 foot, float minY, float fallback)
        {
            if (exterior?.GetSurfaceCount() is not > 0) return fallback;
            using var mesh = exterior.SurfaceGetArrays(0);
            var keys = mesh[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
            var vertices = mesh[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var indices = mesh[(int)Mesh.ArrayType.Index].AsInt32Array();
            if (keys.Length != vertices.Length) return fallback;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                int ia = indices[i];
                if (Mathf.RoundToInt(keys[ia].Y) != 3) continue;
                var hit = Geometry3D.SegmentIntersectsTriangle(foot + Vector3.Up * 100f,
                    new Vector3(foot.X, minY, foot.Z), vertices[ia], vertices[indices[i + 1]], vertices[indices[i + 2]]);
                if (hit.VariantType == Variant.Type.Vector3) nearest = Mathf.Min(nearest, hit.AsVector3().Y);
            }
            return float.IsFinite(nearest) ? nearest : fallback;
        }
    }
}
