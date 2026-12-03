// Neighbouring sectionals on the same facade share one vehicle apron, including mixed-width fire-station bays.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private readonly Dictionary<int, List<EntryOpening>> _entryOpenings = new();
        private sealed class EntryOpening
        {
            internal Vector3 Base, Normal;
            internal float Width;
            internal bool Vehicle;
            internal readonly List<KitEntrance> Doors = new();
        }

        private List<EntryOpening> EntryOpenings(int kit, KitGroundFloor floor)
        {
            if (_entryOpenings.TryGetValue(kit, out var entries)) return entries;
            entries = new List<EntryOpening>(floor.Thresholds.Length);
            foreach (var d in floor.Thresholds)
            {
                var opening = new EntryOpening { Base = new(d.X, d.Y, d.Z), Normal = new(d.Nx, 0, d.Nz),
                    Width = d.Width, Vehicle = d.Profile == "sectional" };
                opening.Doors.Add(d);
                for (var i = entries.Count - 1; i >= 0; i--)
                    if (CombineAdjacent(opening, entries[i])) entries.RemoveAt(i);
                entries.Add(opening);
            }
            _entryOpenings[kit] = entries;
            return entries;
        }

        private void AddOpening(int record, Transform3D xf, EntryOpening opening)
        {
            if (AddFittedEntry(record, xf, opening.Base, opening.Normal, opening.Width, opening.Vehicle, opening.Doors.Count)) return;
            foreach (var source in opening.Doors)
                AddFittedEntry(record, xf, new(source.X,source.Y,source.Z), opening.Normal, source.Width, opening.Vehicle);
        }

        private static bool CombineAdjacent(EntryOpening a, EntryOpening b)
        {
            if (a.Vehicle != b.Vehicle || a.Normal.Dot(b.Normal) < 0.999f || MathF.Abs(a.Base.Y-b.Base.Y) > 0.04f) return false;
            var delta = b.Base - a.Base;
            if (MathF.Abs(delta.Dot(a.Normal)) > 0.075f) return false;
            var right = Vector3.Up.Cross(a.Normal);
            float along = delta.Dot(right), gap = MathF.Abs(along) - (a.Width + b.Width) * 0.5f;
            if (gap > (a.Vehicle ? 1.25f : 1.35f)) return false;
            float left = MathF.Min(-a.Width * 0.5f, along - b.Width * 0.5f);
            float far = MathF.Max(a.Width * 0.5f, along + b.Width * 0.5f);
            if (far - left > (a.Vehicle ? 8.5f : 5f)) return false;
            a.Base += right * ((left + far) * 0.5f);
            a.Width = far - left;
            a.Doors.AddRange(b.Doors);
            return true;
        }
    }
}
