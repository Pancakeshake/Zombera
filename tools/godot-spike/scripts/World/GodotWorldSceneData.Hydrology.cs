// Authored inland shore outlines and ordered channel guides from the existing world export.
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorldSceneData
    {
        internal readonly record struct LakeOutline(float Level, Vector2[] Shore);
        internal readonly List<LakeOutline> Lakes = new();
        internal readonly List<Vector2[]> Rivers = new();

        partial void ReadInlandWater(JsonElement root)
        {
            if (root.TryGetProperty("lakes", out var lakes) && lakes.ValueKind == JsonValueKind.Array)
                foreach (var lake in lakes.EnumerateArray())
                {
                    if (lake.ValueKind != JsonValueKind.Object) continue;
                    var level = GetFloat(lake, "surfaceY", float.NaN);
                    var shore = WaterPoints(lake);
                    if (float.IsFinite(level) && shore.Length >= 3) Lakes.Add(new(level, shore));
                }
            if (root.TryGetProperty("rivers", out var rivers) && rivers.ValueKind == JsonValueKind.Array)
                foreach (var river in rivers.EnumerateArray())
                {
                    var path = WaterPoints(river);
                    if (path.Length >= 2) Rivers.Add(path);
                }
        }

        private static Vector2[] WaterPoints(JsonElement shape)
        {
            if (shape.ValueKind != JsonValueKind.Object || !shape.TryGetProperty("points", out var ps)
                || ps.ValueKind != JsonValueKind.Array) return [];
            var result = new List<Vector2>(ps.GetArrayLength());
            foreach (var p in ps.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 2) return [];
                var x = p[0]; var z = p[p.GetArrayLength() >= 3 ? 2 : 1];
                if (x.ValueKind != JsonValueKind.Number || z.ValueKind != JsonValueKind.Number) return [];
                var point = new Vector2(x.GetSingle(), z.GetSingle());
                if (!point.IsFinite()) return [];
                if (result.Count == 0 || point.DistanceSquaredTo(result[^1]) > 0.001f) result.Add(point);
            }
            return result.ToArray();
        }
    }
}
