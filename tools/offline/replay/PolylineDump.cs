// Loads the JSON dump written by artifacts/grandplan-live/scripts/RoadDump.cs.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.OfflineReplay
{
    internal sealed class PolylineDump
    {
        public string ActiveScene = "";
        public bool IsPlaying;
        public bool BuilderFound;
        public int JunctionRegistryCount;
        public readonly List<RoadPolyline> Roads = new();

        public static PolylineDump Load(string path)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            var dump = new PolylineDump
            {
                ActiveScene = ReadString(root, "activeScene"),
                IsPlaying = ReadBool(root, "isPlaying"),
                BuilderFound = ReadBool(root, "builderFound"),
                JunctionRegistryCount = ReadInt(root, "junctionRegistryCount")
            };

            if (!root.TryGetProperty("roads", out var roads)) return dump;
            foreach (var entry in roads.EnumerateArray())
            {
                var road = new RoadPolyline
                {
                    id = ReadInt(entry, "id"),
                    roadClass = ParseClass(ReadString(entry, "roadClass")),
                    widthMeters = (float)entry.GetProperty("widthMeters").GetDouble()
                };
                if (entry.TryGetProperty("pointsXZ", out var points))
                {
                    foreach (var point in points.EnumerateArray())
                    {
                        road.pointsXZ.Add(new Vector2(
                            (float)point[0].GetDouble(),
                            (float)point[1].GetDouble()));
                    }
                }

                dump.Roads.Add(road);
            }

            return dump;
        }

        private static string ReadString(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
        }

        private static bool ReadBool(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) && value.GetBoolean();
        }

        private static int ReadInt(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) ? value.GetInt32() : 0;
        }

        private static RoadClass ParseClass(string value)
        {
            return Enum.TryParse<RoadClass>(value, true, out var parsed) ? parsed : RoadClass.Local;
        }
    }
}
