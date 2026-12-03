// Supplies the spectator camera with the rendered bounds of nearby parked and moving vehicles.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWalkableSurfaceSampler
    {
        private readonly List<(Vector3 Center, float Radius, Transform3D ToLocal, Aabb Bounds)> _parkedCameraBounds = new();
        private readonly List<MultiMeshInstance3D> _trafficCameraBatches = new();
        private ulong _cameraVehicleSignature;

        internal void CollectCameraVehicles(Vector3 focus, float range, List<(Transform3D ToLocal, Aabb Bounds)> nearby)
        {
            if (_cameraVehicleSignature != _cachedVehSig)
            {
                _cameraVehicleSignature = _cachedVehSig;
                _parkedCameraBounds.Clear();
                _trafficCameraBatches.Clear();
                foreach (var batch in _vehicleNodes)
                {
                    if (!GodotObject.IsInstanceValid(batch) || !batch.IsVisibleInTree()) continue;
                    if (batch.Name.ToString().StartsWith("VehPool_", System.StringComparison.Ordinal))
                        _trafficCameraBatches.Add(batch);
                    else IndexCameraVehicles(batch, focus, range, null);
                }
            }
            nearby.Clear();
            foreach (var (center, radius, toLocal, bounds) in _parkedCameraBounds)
                if (center.DistanceSquaredTo(focus) <= (range + radius) * (range + radius)) nearby.Add((toLocal, bounds));
            foreach (var batch in _trafficCameraBatches)
                if (GodotObject.IsInstanceValid(batch) && batch.IsVisibleInTree()) IndexCameraVehicles(batch, focus, range, nearby);
        }

        private void IndexCameraVehicles(MultiMeshInstance3D batch, Vector3 focus, float range,
            List<(Transform3D ToLocal, Aabb Bounds)> moving)
        {
            var mesh = batch.Multimesh;
            if (mesh?.Mesh == null) return;
            var bounds = mesh.Mesh.GetAabb().Grow(0.18f);
            var batchTransform = batch.GlobalTransform;
            int count = mesh.VisibleInstanceCount < 0 ? mesh.InstanceCount : mesh.VisibleInstanceCount;
            for (int i = 0; i < count; i++)
            {
                var pose = batchTransform * mesh.GetInstanceTransform(i);
                var center = pose * bounds.GetCenter();
                var scale = pose.Basis.Scale.Abs();
                var radius = bounds.Size.Length() * 0.5f * Mathf.Max(scale.X, Mathf.Max(scale.Y, scale.Z));
                if (moving != null && center.DistanceSquaredTo(focus) > (range + radius) * (range + radius)) continue;
                if (Mathf.IsZeroApprox(pose.Basis.Determinant())) continue;
                var toLocal = pose.AffineInverse();
                if (moving == null) _parkedCameraBounds.Add((center, radius, toLocal, bounds));
                else moving.Add((toLocal, bounds));
            }
        }
    }
}
