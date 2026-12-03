// Rebuild dried blood on a stable subset of streamed landings using their actual top face.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class EntranceBloodStains
    {
        private readonly List<Transform3D> _stains = new();
        private readonly MultiMesh _mesh;
        private static readonly Color DryTint = new Color(0.14f, 0.07f, 0.04f, 0.91f).SrgbToLinear();

        public int VisibleCount => _mesh.InstanceCount;

        public EntranceBloodStains(Node3D parent)
        {
            _mesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = GD.Load<PlaneMesh>(GodotBloodSplatter.MeshPath)
            };
            parent.AddChild(new MultiMeshInstance3D
            {
                Name = "DriedEntranceBlood", Multimesh = _mesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        public void Add(BuildingEntryAccess plan, Vector2 focus)
        {
            var sill = plan.Threshold;
            if (plan.Vehicle || plan.Landing < 0.36f ||
                focus.DistanceSquaredTo(new Vector2(sill.X, sill.Z)) > 260f * 260f) return;
            uint hash = BuildingKitMatcher.SpatialHash(sill.X, sill.Z);
            if (hash % 9u != 0) return;

            float variation = ((hash >> 8) & 255u) / 255f;
            float width = MathF.Min(plan.Width * 0.86f, 0.95f + variation * 0.40f);
            float depth = MathF.Min(plan.Landing * 0.93f, 0.95f);
            float lateral = (variation - 0.5f) * (plan.Width - width) * 0.72f;
            var center = sill + plan.Right * lateral + plan.Out * (plan.Landing * 0.5f) + Vector3.Up * 0.008f;
            float flip = (hash & 0x10000u) == 0 ? 1f : -1f;
            var basis = new Basis(plan.Right * (flip * width), Vector3.Up, plan.Out * (flip * depth));
            _stains.Add(new Transform3D(basis, center));
        }

        public void Flush()
        {
            _mesh.InstanceCount = _stains.Count;
            if (_stains.Count == 0) return;
            var bounds = new Aabb(_stains[0].Origin, Vector3.Zero);
            for (int i = 0; i < _stains.Count; i++)
            {
                var stain = _stains[i];
                var extent = (stain.Basis.X.Abs() + stain.Basis.Z.Abs()) * 0.5f;
                bounds = bounds.Expand(stain.Origin - extent).Expand(stain.Origin + extent);
                _mesh.SetInstanceTransform(i, stain);
                _mesh.SetInstanceColor(i, DryTint); // DryTint stores the linear dried-blood palette colour.
            }
            // A single landing or several level thresholds otherwise give this flat mesh no culling volume.
            _mesh.CustomAabb = bounds.Grow(0.03f);
            _stains.Clear();
        }
    }
}
