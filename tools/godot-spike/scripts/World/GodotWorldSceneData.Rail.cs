// Reads the railway's exported horizontal alignment and vertical design profile in world metres.
using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorldSceneData
    {
        internal List<Vector3[]> RailLines { get; private set; }

        partial void ReadRail(JsonElement root)
        {
            if (!root.TryGetProperty("rail", out var rail) || rail.ValueKind != JsonValueKind.Array) return;
            RailLines = new List<Vector3[]>(rail.GetArrayLength());
            foreach (var line in rail.EnumerateArray())
            {
                if (line.ValueKind != JsonValueKind.Object || !line.TryGetProperty("points", out var points)
                    || points.ValueKind != JsonValueKind.Array) continue;
                var run = new List<Vector3>(points.GetArrayLength());
                foreach (var point in points.EnumerateArray())
                {
                    if (!TryRailPoint(point, out var p)) { FinishRailRun(run); continue; }
                    if (run.Count == 0 || (new Vector2(p.X - run[^1].X, p.Z - run[^1].Z)).LengthSquared() > 0.0001f)
                        run.Add(p);
                }
                FinishRailRun(run);
            }
        }

        private void FinishRailRun(List<Vector3> points)
        {
            if (points.Count >= 2) RailLines.Add(points.ToArray());
            points.Clear();
        }

        private static bool TryRailPoint(JsonElement point, out Vector3 value)
        {
            value = default;
            if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() < 3) return false;
            for (var i = 0; i < 3; i++)
            {
                if (point[i].ValueKind != JsonValueKind.Number || !point[i].TryGetSingle(out var coordinate)
                    || !float.IsFinite(coordinate)) return false;
                value[i] = coordinate;
            }
            return true;
        }
    }
}
