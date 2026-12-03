// Loads road geometry and its authored road surface from the viewer's world export.
using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class WorldSimSceneLoader
    {
        private static List<RoadPolyline> ReadRoadPolylines(JsonElement root)
        {
            var result = new List<RoadPolyline>(1024);
            if (!root.TryGetProperty("roads", out var roads) || roads.ValueKind != JsonValueKind.Array)
                return result;
            var nextId = 1;
            foreach (var record in roads.EnumerateArray())
            {
                if (!record.TryGetProperty("points", out var points) || points.ValueKind != JsonValueKind.Array || points.GetArrayLength() < 2)
                    continue;
                var road = ReadRoad(record, points, nextId++);
                if (road.pointsXZ.Count >= 2) result.Add(road);
            }
            return result;
        }

        private static RoadPolyline ReadRoad(JsonElement record, JsonElement points, int id)
        {
            var name = ReadStr(record, "roadClass");
            var fallbackWidth = name switch { "Highway" => 11f, "Arterial" => 9f, "Collector" => 8f, _ => 6.8f };
            var width = (float)ReadDouble(record, "widthMeters", 0);
            var road = new RoadPolyline
            {
                id = id,
                roadClass = name switch { "Highway" => RoadClass.Highway, "Arterial" or "Collector" => RoadClass.Arterial, _ => RoadClass.Local },
                widthMeters = width > 0.5f ? width : fallbackWidth,
                isDirtTrack = ReadDirtSurface(record, name, width),
                pointsXZ = new List<Vector2>(points.GetArrayLength()),
                profileY = new List<float>(points.GetArrayLength())
            };
            foreach (var point in points.EnumerateArray())
            {
                if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() < 3) continue;
                var xz = new Vector2(point[0].GetSingle(), point[2].GetSingle());
                if (road.pointsXZ.Count > 0 && (road.pointsXZ[^1] - xz).sqrMagnitude < 0.04f) continue;
                road.pointsXZ.Add(xz);
                road.profileY.Add(point[1].GetSingle());
            }
            return road;
        }

        private static bool ReadDirtSurface(JsonElement record, string roadClass, float width)
        {
            if (record.TryGetProperty("isDirtTrack", out var flag) || record.TryGetProperty("dirt", out flag))
                return flag.ValueKind == JsonValueKind.True;
            // Legacy viewer exports dropped the surface flag on the 12 WorldRoadPlanner camp tracks.
            // Match that exporter’s reserved IDs, class and default width to leave ordinary local streets alone.
            var sourceId = ReadDouble(record, "id", -1);
            return roadClass == "Local" && sourceId is >= 40000 and <= 40011 && MathF.Abs(width - 4.5f) < 0.001f;
        }
    }
}
