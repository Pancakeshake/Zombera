// Physical door leaves share one indexed mesh per construction and cut height, on both sides of a doorway.
using System;
using System.Collections.Generic;
using Godot;
using Finish = Zombera.GodotSpike.GodotKitLibrary.Finish;

namespace Zombera.GodotSpike
{
    public sealed class HouseDoorLeafBatch
    {
        public const float Width = 0.90f, Height = 2.08f, Sill = 0.55f;
        private static readonly ArrayMesh[] Shapes = new ArrayMesh[4];
        private readonly List<MultiMesh> _pools = new();
        private readonly Dictionary<Mesh, int> _runs = new();
        private readonly Transform3D[] _placements;
        private readonly Mesh[] _shape;
        private readonly int[] _counts;
        private readonly Node3D _parent;
        private readonly ShaderMaterial _material;
        private int _visible = -1;
        private bool _dirty;

        public HouseDoorLeafBatch(Node3D parent, int capacity)
        {
            _parent = parent;
            _material = GD.Load<ShaderMaterial>("res://assets/house_surfaces/building.tres");
            _placements = new Transform3D[capacity]; _shape = new Mesh[capacity]; _counts = new int[capacity];
        }

        public static HouseDoorLeafAsset Extract(GodotKitLibrary library, int kitIndex, Vector3 center, Vector3 outward,
            float width, float height, string construction, string axis = null, float? split = null) =>
            HouseDoorLeafAsset.Extract(library.Exterior(kitIndex), center, outward, width, height, construction, axis, split, false);

        public static Transform3D Place(Basis swingBasis, Vector3 hingeWorld, float width, float height = Height) =>
            new(swingBasis.ScaledLocal(new Vector3(width / Width, height / Height, 1f)), hingeWorld);

        public void Opening(ref int cursor, bool residential, bool lowered, Basis basis, Vector3 center,
            float width, float height, float angle, HouseDoorLeafAsset asset = null)
        {
            float split = asset?.SplitFraction ?? (width > 1.44f ? 0.5f : 1f);
            bool reverse = asset?.Reverse ?? false;
            float sign = reverse ? -1f : 1f;
            var left = center + basis.X * (-width * 0.5f * sign);
            var baseRotation = reverse ? basis * new Basis(Vector3.Up, Mathf.Pi) : basis;
            if (asset?.Overhead == true)
            {
                if (lowered && height * (1f - MathF.Cos(angle)) >= Sill) return;
                var lifted = basis * new Basis(Vector3.Right, -MathF.Abs(angle));
                var rotation = reverse ? lifted * new Basis(Vector3.Up, Mathf.Pi) : lifted;
                var basePos = left + basis.Y * height - lifted.Y * height;
                Set(ref cursor, 0, residential, lowered, rotation, basePos, width, height, asset);
                return;
            }
            var nearRotation = baseRotation * new Basis(Vector3.Up, sign * angle);
            Set(ref cursor, 0, residential, lowered, nearRotation, left, width * split, height, asset);
            if (split >= 1f) return;
            var farRotation = baseRotation * new Basis(Vector3.Up, Mathf.Pi - sign * angle);
            Set(ref cursor, 1, residential, lowered, farRotation, left + baseRotation.X * width, width * (1f - split), height, asset);
        }

        private void Set(ref int cursor, int part, bool residential, bool lowered, Basis rotation, Vector3 hinge,
            float width, float height, HouseDoorLeafAsset asset)
        {
            if ((uint)cursor >= _shape.Length) return;
            Mesh mesh = asset == null ? MeshFor(residential, lowered) : (lowered ? asset.Lower[part] : asset.Full[part]);
            if (mesh == null) return;
            _shape[cursor] = mesh;
            // Baked cut pieces are clipped in their source metres. The generic sill already measures 0.55m.
            _placements[cursor++] = Place(rotation, hinge, width, lowered && asset == null ? Height : height);
            _dirty = true;
        }

        public void Show(int count)
        {
            count = Math.Min(count, _placements.Length);
            if (!_dirty && _visible == count) return;
            _runs.Clear(); Array.Clear(_counts);
            for (int i = 0; i < count; i++)
            {
                var mesh = _shape[i];
                if (!_runs.TryGetValue(mesh, out int run))
                {
                    run = _runs.Count;
                    _runs.Add(mesh, run);
                    if (run == _pools.Count) AddPool();
                    if (_pools[run].Mesh != mesh) _pools[run].Mesh = mesh;
                }
                _pools[run].SetInstanceTransform(_counts[run]++, _placements[i]);
            }
            for (int i = 0; i < _pools.Count; i++) _pools[i].VisibleInstanceCount = _counts[i];
            _visible = count; _dirty = false;
        }

        private void AddPool()
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = _placements.Length, VisibleInstanceCount = 0 };
            _parent.AddChild(new MultiMeshInstance3D { Name = "HingedDoors" + _pools.Count, Multimesh = mm, MaterialOverride = _material });
            _pools.Add(mm);
        }

        public static Mesh MeshFor(bool residential, bool lowered)
        {
            int shape = ShapeIndex(residential, lowered);
            return Shapes[shape] ??= new LeafBuilder(lowered).Build(residential);
        }

        private static int ShapeIndex(bool residential, bool lowered) => (residential ? 0 : 2) + (lowered ? 1 : 0);

        private sealed class LeafBuilder
        {
            private readonly SurfaceTool _surface = new();
            private readonly BoxMesh _box = new() { Size = Vector3.One };
            private readonly CylinderMesh _cylinder = new() { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1f, RadialSegments = 12, Rings = 0 };
            private readonly float _top;
            private static readonly Color Oak = new(0.54f, 0.39f, 0.26f), Mould = new(0.48f, 0.33f, 0.21f),
                Steel = new(0.35f, 0.41f, 0.41f), Iron = new(0.24f, 0.25f, 0.25f), Nickel = new(0.64f, 0.62f, 0.55f);

            public LeafBuilder(bool lowered) => _top = lowered ? Sill : Height;

            public ArrayMesh Build(bool residential)
            {
                _surface.Begin(Mesh.PrimitiveType.Triangles);
                if (residential) BuildJoinery(); else BuildServiceLeaf();
                BuildHardware();
                _surface.Index();
                return _surface.Commit();
            }

            private void BuildJoinery()
            {
                // The thin core is visible at the bottom of the panel reveals. Stiles and rails stand proud on both faces.
                Board(0, Width, 0.012f, Height, 0, 0.028f, Finish.Laminate, Oak);
                Board(0, 0.108f, 0.012f, Height, 0, 0.046f, Finish.Laminate, Oak);
                Board(Width - 0.108f, Width, 0.012f, Height, 0, 0.046f, Finish.Laminate, Oak);
                Board(0.108f, Width - 0.108f, 0.012f, 0.18f, 0, 0.046f, Finish.Laminate, Oak);
                Board(0.108f, Width - 0.108f, 0.88f, 1.05f, 0, 0.046f, Finish.Laminate, Oak);
                Board(0.108f, Width - 0.108f, Height - 0.12f, Height, 0, 0.046f, Finish.Laminate, Oak);
                for (int side = -1; side <= 1; side += 2)
                {
                    Bead(0.108f, Width - 0.108f, 0.18f, 0.88f, side * 0.019f, Finish.Laminate, Mould);
                    Bead(0.108f, Width - 0.108f, 1.05f, Height - 0.12f, side * 0.019f, Finish.Laminate, Mould);
                }
            }

            private void BuildServiceLeaf()
            {
                // Four continuous steel pieces leave a real aperture through the leaf, with glazing beads and guard bars.
                const float left = 0.17f, right = 0.36f, low = 1.18f, high = 1.76f;
                Board(0, left, 0.012f, Height, 0, 0.048f, Finish.FlatPaint, Steel);
                Board(right, Width, 0.012f, Height, 0, 0.048f, Finish.FlatPaint, Steel);
                Board(left, right, 0.012f, low, 0, 0.048f, Finish.FlatPaint, Steel);
                Board(left, right, high, Height, 0, 0.048f, Finish.FlatPaint, Steel);
                if (_top > high)
                    Part(_box, new((left + right) * 0.5f, (low + high) * 0.5f, 0f),
                        new(right - left, high - low, 0.004f), Basis.Identity, Finish.Glass, Colors.White, 16);
                for (int side = -1; side <= 1; side += 2)
                {
                    Bead(left - 0.016f, right + 0.016f, low - 0.016f, high + 0.016f, side * 0.027f, Finish.Galvanised, Nickel);
                    Board(0.04f, Width - 0.04f, 0.05f, 0.26f, side * 0.025f, 0.002f, Finish.Galvanised, Nickel);
                }
                Board(0.258f, 0.266f, low, high, 0, 0.009f, Finish.Galvanised, Nickel);
            }

            private void Bead(float x0, float x1, float y0, float y1, float z, Finish finish, Color color)
            {
                const float lip = 0.016f;
                Board(x0, x0 + lip, y0, y1, z, lip, finish, color);
                Board(x1 - lip, x1, y0, y1, z, lip, finish, color);
                Board(x0 + lip, x1 - lip, y0, y0 + lip, z, lip, finish, color);
                Board(x0 + lip, x1 - lip, y1 - lip, y1, z, lip, finish, color);
            }

            private void BuildHardware()
            {
                foreach (float y in new[] { 0.235f, 1.04f, 1.825f })
                    if (y + 0.044f <= _top)
                        Part(_cylinder, new Vector3(0.002f, y, 0.021f), new Vector3(0.014f, 0.088f, 0.014f), Basis.Identity, Finish.Galvanised, Nickel);
                if (_top < 1.1f) return;
                for (int side = -1; side <= 1; side += 2)
                {
                    var facing = new Basis(Vector3.Right, Mathf.Pi * 0.5f);
                    Part(_cylinder, new Vector3(0.829f, 1.00f, side * 0.028f), new Vector3(0.061f, 0.009f, 0.061f), facing, Finish.Galvanised, Nickel);
                    Part(_cylinder, new Vector3(0.829f, 1.00f, side * 0.048f), new Vector3(0.022f, 0.042f, 0.022f), facing, Finish.Galvanised, Nickel);
                    Part(_cylinder, new Vector3(0.777f, 1.00f, side * 0.067f), new Vector3(0.018f, 0.12f, 0.018f),
                        new Basis(Vector3.Back, Mathf.Pi * 0.5f), Finish.Galvanised, Nickel);
                    Part(_cylinder, new Vector3(0.829f, 0.91f, side * 0.027f), new Vector3(0.028f, 0.008f, 0.028f), facing, Finish.PaintedMetal, Iron);
                }
            }

            private void Board(float x0, float x1, float y0, float y1, float z, float depth, Finish finish, Color color)
            {
                y1 = MathF.Min(_top, y1);
                if (y1 <= y0) return;
                var size = new Vector3(x1 - x0, y1 - y0, depth);
                Part(_box, new((x1 + x0) * 0.5f, (y1 + y0) * 0.5f, z), size, Basis.Identity, finish, color);
            }

            private void Part(Mesh primitive, Vector3 center, Vector3 size, Basis rotation, Finish finish, Color paint, int role = 5)
            {
                var array = primitive.SurfaceGetArrays(0);
                var vertices = array[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var normals = array[(int)Mesh.ArrayType.Normal].AsVector3Array();
                var indices = array[(int)Mesh.ArrayType.Index].AsInt32Array();
                var linear = paint.SrgbToLinear();
                _surface.SetColor(new Color(linear.R, linear.G, linear.B, 0f));
                _surface.SetUV(new Vector2(0.65f, 0));
                _surface.SetUV2(new Vector2((int)finish + 1, role));
                foreach (int i in indices)
                {
                    _surface.SetNormal((rotation * (normals[i] / size)).Normalized());
                    _surface.AddVertex(center + rotation * (vertices[i] * size));
                }
            }
        }
    }
}
