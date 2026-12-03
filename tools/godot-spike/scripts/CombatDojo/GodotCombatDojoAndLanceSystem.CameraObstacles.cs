// Adds street geometry from the loaded battle stage to the spectator camera's static sight checks.
using System.Collections.Generic;
using Godot;
using CameraBound = (Godot.Transform3D ToLocal, Godot.Aabb Bounds);

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private readonly List<(Rect2 Footprint, CameraBound Local)> _stageStreetBounds = new();
        private readonly List<CameraBound> _cameraStreetBounds = new();

        private void ClearCameraStreetObstacles()
        {
            _stageStreetBounds.Clear();
            _cameraStreetBounds.Clear();
        }

        private void CacheCameraStreetObstacles()
        {
            ClearCameraStreetObstacles();
            if (_host?.Subsystems?.WorldBuilder is not ZomberaSceneBuilder world) return;
            world.CollectStreetCameraBounds(_duelArena.GlobalPosition, 65f, _cameraStreetBounds);
            foreach (var local in _cameraStreetBounds)
            {
                var box = local.ToLocal.AffineInverse() * local.Bounds;
                var footprint = new Rect2(box.Position.X, box.Position.Z, box.Size.X, box.Size.Z);
                _stageStreetBounds.Add((footprint, local));
            }
            _cameraStreetBounds.Clear();
        }

        private void RefreshCameraStreetObstacles(Vector3 target, float radius)
        {
            var area = new Rect2(target.X - radius, target.Z - radius, 2f * radius, 2f * radius);
            var eye = _duelCamera.GlobalPosition;
            area = area.Expand(new Vector2(eye.X, eye.Z));
            _cameraStreetBounds.Clear();
            foreach (var bound in _stageStreetBounds)
                if (bound.Footprint.Intersects(area, includeBorders: true)) _cameraStreetBounds.Add(bound.Local);
        }
    }
}
