// GodotQaShotPlan.cs — the fixed 8-shot Track A visual QA matrix, framed from the loaded world scene.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public readonly record struct GodotQaShot(
        string Name, float X, float Z, float YawDeg, float PitchDeg, float Distance,
        float Hour, WeatherPreset Weather, int Horde, string Scenario, int CutawayBuilding);

    public static class GodotQaShotPlan
    {
        public static GodotQaShot[] Build(ZomberaMain host)
        {
            var c = host.CityCenter;
            var buildings = host.WorldScene?.Buildings;
            var near = FindNearest(buildings, c);
            var big = FindCommercial(buildings, c, 450f);
            var nearPos = PositionOf(buildings, near, c);
            var bigPos = PositionOf(buildings, big, c);
            return new[]
            {
                new GodotQaShot("01-day-overview", c.X, c.Y, 35f, 52f, 420f, 11f, WeatherPreset.Clear, 0, "", -1),
                new GodotQaShot("02-street-closeup", nearPos.X + 10f, nearPos.Y, 70f, 9f, 26f, 10f, WeatherPreset.Clear, 0, "", -1),
                new GodotQaShot("03-commercial-carpark", bigPos.X, bigPos.Y, 20f, 38f, 80f, 13f, WeatherPreset.Clear, 0, "", -1),
                new GodotQaShot("04-interior-cutaway", nearPos.X, nearPos.Y, 45f, 62f, 24f, 12f, WeatherPreset.Clear, 0, "interior", near),
                new GodotQaShot("05-combat-action", c.X, c.Y, 120f, 22f, 24f, 15f, WeatherPreset.Overcast, 24, "combat", -1),
                new GodotQaShot("06-golden-hour", c.X, c.Y, 250f, 14f, 170f, 17.33f, WeatherPreset.Clear, 0, "", -1),
                new GodotQaShot("07-storm-rain", c.X, c.Y, 300f, 16f, 90f, 14f, WeatherPreset.Storm, 0, "", -1),
                new GodotQaShot("08-night-horde-260", c.X, c.Y, 200f, 34f, 120f, 22.5f, WeatherPreset.Clear, 260, "", -1),
            };
        }

        private static Vector2 PositionOf(List<WorldSimBuildingMeta> buildings, int index, Vector2 fallback) =>
            index < 0 ? fallback : new Vector2(buildings[index].X, buildings[index].Z);

        private static int FindNearest(List<WorldSimBuildingMeta> buildings, Vector2 c)
        {
            if (buildings == null) return -1;
            var best = -1;
            var bestD = float.MaxValue;
            for (var i = 0; i < buildings.Count; i++)
            {
                var d = DistSq(buildings[i], c);
                if (d >= bestD) continue;
                bestD = d;
                best = i;
            }
            return best;
        }

        // Commercial-tagged use wins; untagged seeds fall back to the largest footprint near the centre.
        private static int FindCommercial(List<WorldSimBuildingMeta> buildings, Vector2 c, float radius)
        {
            if (buildings == null) return -1;
            var best = -1;
            var bestScore = 0f;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                if (DistSq(b, c) > radius * radius) continue;
                var score = b.Width * b.Depth * (IsCommercial(b.Use) ? 100f : 1f);
                if (score <= bestScore) continue;
                bestScore = score;
                best = i;
            }
            return best;
        }

        private static bool IsCommercial(string use) =>
            !string.IsNullOrEmpty(use)
            && (use.Contains("commerc", StringComparison.OrdinalIgnoreCase)
                || use.Contains("retail", StringComparison.OrdinalIgnoreCase)
                || use.Contains("shop", StringComparison.OrdinalIgnoreCase));

        private static float DistSq(WorldSimBuildingMeta b, Vector2 c)
        {
            var dx = b.X - c.X;
            var dz = b.Z - c.Y;
            return dx * dx + dz * dz;
        }
    }
}
