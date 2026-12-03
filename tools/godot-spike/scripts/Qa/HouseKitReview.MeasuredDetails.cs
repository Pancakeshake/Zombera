// Reuse one measured camera on successive versions of a kit during art review.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class HouseKitReview
    {
        private Dictionary<string, float[]> _measuredViews;

        private bool FrameMeasuredDetail(string kit)
        {
            var path = OS.GetEnvironment("ZOMBERA_KIT_REVIEW_DETAIL_VIEWS");
            if (string.IsNullOrEmpty(path)) return false;
            _measuredViews ??= JsonSerializer.Deserialize<Dictionary<string, float[]>>(File.ReadAllText(path));
            if (_measuredViews == null || !_measuredViews.TryGetValue(kit, out var row)) return false;
            if (row.Length != 7 || Array.Exists(row, value => !float.IsFinite(value)) || row[6] <= 0)
                throw new InvalidDataException($"Invalid measured detail camera for {kit} in {path}.");
            var target = new Vector3(row[0], row[1], row[2]);
            var offset = new Vector3(row[3], row[4], row[5]);
            if (offset.Cross(Vector3.Up).LengthSquared() < .0001f)
                throw new InvalidDataException($"Detail camera for {kit} must look across the facade.");
            _camera.Projection = Camera3D.ProjectionType.Orthogonal;
            _camera.Size = row[6];
            _camera.Near = .02f;
            _camera.LookAtFromPosition(target + offset, target, Vector3.Up);
            return true;
        }
    }
}
