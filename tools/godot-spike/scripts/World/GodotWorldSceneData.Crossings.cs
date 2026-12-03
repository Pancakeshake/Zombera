// Authored road crossings from the same scene export as the road and terrain meshes.
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Runtime.CompilerServices;
using ZomberaOrchHub.WorldSim;
using Godot;

namespace Zombera.GodotSpike
{
    internal readonly record struct RoadCrossing(Vector3 A, Vector3 B, float Width, int RoadId, bool IsApproach = false, bool DoubleYellow = false)
    {
        public Vector2 Start => new(A.X, A.Z);
        public Vector2 End => new(B.X, B.Z);

        public bool TryFloor(Vector2 point, out float floor, float inset = 0f)
        {
            var delta = End - Start;
            float t = (point - Start).Dot(delta) / delta.LengthSquared();
            floor = Mathf.Lerp(A.Y, B.Y, t);
            float halfWidth = Width * 0.5f - inset;
            return t >= 0f && t <= 1f && point.DistanceSquaredTo(Start + t * delta) <= halfWidth * halfWidth;
        }
    }

    public sealed partial class GodotWorldSceneData
    {
        private static readonly ConditionalWeakTable<LoadedWorldSimScene, GodotWorldSceneData> LiveScenes = new();
        internal void BindToScene(LoadedWorldSimScene scene) => LiveScenes.AddOrUpdate(scene, this);
        internal static bool TryGetLiveData(LoadedWorldSimScene scene, out GodotWorldSceneData data) =>
            LiveScenes.TryGetValue(scene, out data);

        internal readonly List<RoadCrossing> RoadBridges = new();
        internal readonly List<RoadCrossing> RoadTunnels = new();

        partial void ReadCrossings(JsonElement root)
        {
            var widths = new Dictionary<int, float>();
            var major = new HashSet<int>();
            if (root.TryGetProperty("roads", out var roads) && roads.ValueKind == JsonValueKind.Array)
                foreach (var road in roads.EnumerateArray())
                {
                    var id = GetInt(road, "id");
                    widths[id] = GetFloat(road, "widthMeters", 8f);
                    if (GetString(road, "roadClass") is "Highway" or "Arterial" or "Collector") major.Add(id);
                }
            ReadSpans(root, "bridges", RoadBridges, widths, major);
            ReadSpans(root, "tunnels", RoadTunnels, widths, major);
            ReadBankRoads(roads);
        }

        private static void ReadSpans(JsonElement root, string field, List<RoadCrossing> result, Dictionary<int, float> widths, HashSet<int> major)
        {
            if (!root.TryGetProperty(field, out var items) || items.ValueKind != JsonValueKind.Array) return;
            foreach (var item in items.EnumerateArray())
            {
                if (field == "bridges" && GetString(item, "type") != "Bridge") continue;
                if (!TryEndpoint(item, "a", out var a) || !TryEndpoint(item, "b", out var b)) continue;
                if (new Vector2(a.X - b.X, a.Z - b.Z).LengthSquared() < 4f) continue;
                int roadId = GetInt(item, "roadId");
                float width = widths.GetValueOrDefault(roadId, 8f);
                result.Add(new(a, b, float.IsFinite(width) && width > 0.5f ? width : 8f, roadId, DoubleYellow: major.Contains(roadId)));
            }
        }

        private static bool TryEndpoint(JsonElement item, string key, out Vector3 endpoint)
        {
            endpoint = default;
            if (!item.TryGetProperty(key, out var p) || p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 3) return false;
            if (!TryCoordinate(p[0], out float x) || !TryCoordinate(p[1], out float y) || !TryCoordinate(p[2], out float z)) return false;
            endpoint = new(x, y, z);
            return true;
        }

        private static bool TryCoordinate(JsonElement e, out float value)
        {
            value = 0f;
            return e.ValueKind == JsonValueKind.Number && e.TryGetSingle(out value) && float.IsFinite(value);
        }
    }
}
