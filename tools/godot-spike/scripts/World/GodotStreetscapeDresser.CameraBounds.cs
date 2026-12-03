// Uses the street renderer's placed fence panels and vegetation meshes for spectator sight checks.
using System;
using System.Collections.Generic;
using Godot;
using CameraBound = (Godot.Transform3D ToLocal, Godot.Aabb Bounds);

namespace Zombera.GodotSpike
{
    public sealed partial class ZomberaSceneBuilder
    {
        internal void CollectStreetCameraBounds(Vector3 stage, float radius, List<CameraBound> bounds) =>
            _street?.CollectCameraBounds(stage, radius, bounds);
    }

    public sealed partial class GodotStreetscapeDresser
    {
        private readonly Dictionary<int, Aabb[]> _treeSightBands = new();

        internal void CollectCameraBounds(Vector3 stage, float radius, List<CameraBound> bounds)
        {
            // Instances are indexed by their centers, including crowns overhanging the next cell.
            float pad = radius + 16f;
            int x0 = Mathf.FloorToInt((stage.X - pad) / CellM), x1 = Mathf.FloorToInt((stage.X + pad) / CellM);
            int z0 = Mathf.FloorToInt((stage.Z - pad) / CellM), z1 = Mathf.FloorToInt((stage.Z + pad) / CellM);
            var focus = new Vector2(stage.X, stage.Z);
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                    if (_cells.TryGetValue(((long)x << 32) | (uint)z, out var cell))
                        CollectCellCameraBounds(cell, focus, pad * pad, bounds);
        }

        private void CollectCellCameraBounds(Cell cell, Vector2 focus, float rangeSq, List<CameraBound> bounds)
        {
            foreach (var panel in cell.Panels)
            {
                var style = _fenceStyles[panel.Style];
                var mid = (panel.A + panel.B) * 0.5f;
                if (focus.DistanceSquaredTo(new Vector2(mid.X, mid.Z)) > rangeSq || !OpaqueFence(style)) continue;
                bounds.Add((PanelTransform(panel, style).AffineInverse(), style.Panel.GetAabb()));
            }
            foreach (var prop in cell.Props)
            {
                if (focus.DistanceSquaredTo(new Vector2(prop.X, prop.Z)) > rangeSq) continue;
                CollectPropCameraBounds(prop, bounds);
            }
        }

        private void CollectPropCameraBounds(Prop p, List<CameraBound> bounds)
        {
            var proto = _protos[p.Proto];
            if (!proto.IsTree && !IsVegetation(proto.Name) && !proto.Name.StartsWith("FencePost_", StringComparison.Ordinal)) return;
            var basis = new Basis(Vector3.Up, p.Yaw) * Basis.FromScale(new Vector3(p.Sx, p.Sy, p.Sz));
            if (Mathf.IsZeroApprox(basis.Determinant())) return;
            var inverse = new Transform3D(basis, new Vector3(p.X, p.Y, p.Z)).AffineInverse();
            if (!proto.IsTree)
            {
                bounds.Add((inverse, proto.Mesh.GetAabb()));
                return;
            }
            if (!_treeSightBands.TryGetValue(p.Proto, out var bands))
                _treeSightBands.Add(p.Proto, bands = BuildTreeSightBands(proto.Mesh));
            foreach (var band in bands)
                if (band.HasVolume()) bounds.Add((inverse, band));
        }

        private static Aabb[] BuildTreeSightBands(Mesh mesh)
        {
            const int count = 4;
            var whole = mesh.GetAabb();
            var faces = mesh.GetFaces();
            if (faces.Length == 0 || whole.Size.Y < 0.01f) return new[] { whole };
            var bands = new Aabb[count];
            for (int band = 0; band < count; band++)
            {
                float low = whole.Position.Y + whole.Size.Y * band / count;
                float high = whole.Position.Y + whole.Size.Y * (band + 1) / count;
                bands[band] = TreeSlice(faces, low, high);
            }
            return bands;
        }

        private static Aabb TreeSlice(Vector3[] faces, float low, float high)
        {
            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = -min;
            for (int i = 0; i + 2 < faces.Length; i += 3)
            {
                for (int j = 0; j < 3; j++)
                    IncludeClippedEdge(faces[i+j], faces[i+(j+1)%3], low, high, ref min, ref max);
            }
            return min.IsFinite() ? new Aabb(min, max-min) : default;
        }

        private static void IncludeClippedEdge(Vector3 a, Vector3 b, float low, float high, ref Vector3 min, ref Vector3 max)
        {
            if (a.Y > b.Y) (a, b) = (b, a);
            if (b.Y < low || a.Y > high) return;
            float dy = b.Y - a.Y;
            var start = a.Y < low ? a.Lerp(b, (low - a.Y) / dy) : a;
            var end = b.Y > high ? a.Lerp(b, (high - a.Y) / dy) : b;
            min = min.Min(start).Min(end);
            max = max.Max(start).Max(end);
        }
    }
}
