// Raise a fitted foundation when the rendered terrain would bury one of its ground-floor openings.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private bool[] _entryFit;

        private void FitEntryFoundations()
        {
            foreach (var group in _perKit)
                foreach (int record in group) FitEntryPlot(record);
            foreach (var group in _perKit)
                foreach (int record in group) FitEntryFoundation(record);
            if (_cutIndex >= 0) FitEntryFoundation(_cutIndex);
        }

        private void FitEntryFoundation(int record)
        {
            if (_entryFit[record] || _ground == null || _assign[record].Kit < 0) return;
            FitEntryPlot(record);
            _entryFit[record] = true;
            var name = _lib.Entries[_assign[record].Kit].Name;
            if (!_lib.GroundFloors.TryGetValue(name, out var floor) || floor.Doors == null) return;
            var xf = KitTransform(record);
            float lift = 0f;
            foreach (var d in floor.Thresholds)
            {
                var localOut = new Vector3(d.Nx, 0f, d.Nz);
                var sill = xf * new Vector3(d.X, d.Y, d.Z);
                var outDir = (xf.Basis * localOut).Normalized();
                var flank = xf.Basis * Vector3.Up.Cross(localOut) * (d.Width * 0.5f);
                var end = sill + outDir * (d.Profile == "sectional" ? 0.48f : 0.76f);
                float highest = MathF.Max(SampleEntryCrossfall(sill, flank), SampleEntryCrossfall(end, flank));
                lift = MathF.Max(lift, highest - sill.Y + 0.025f);
            }
            _assign[record].FloorY += lift;
        }

        private float SampleEntryCrossfall(Vector3 center, Vector3 flank) =>
            MathF.Max(_entryGround(center.X, center.Z),
                MathF.Max(_entryGround(center.X + flank.X, center.Z + flank.Z), _entryGround(center.X - flank.X, center.Z - flank.Z)));
    }
}
