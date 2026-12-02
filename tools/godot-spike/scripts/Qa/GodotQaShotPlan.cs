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
            // The sim's city centre can sit in bush; town shots frame the densest building cluster instead,
            // action shots (combat, horde) stay on the centre where the sim spawns them, framed above the canopy.
            var t = DensestCluster(buildings, c);
            var street = FindOpenStreetPoint(host, t);
            // 02 close-up: aim across the carriageway to the NW CAFE/MARKET/CHEMIST promenade, away from the SE backlot.
            var nwDir = (street - t).Normalized();
            var shopTarget = street + nwDir * 7.5f;
            // Camera sits on the near curb and looks obliquely ALONG the storefront row (awnings, glowing doors, crates).
            var shopYaw = Mathf.RadToDeg(Mathf.Atan2(nwDir.X, nwDir.Y)) + 180f + 55f;
            var near = FindNearest(buildings, t);
            var big = FindCommercial(buildings, c, 450f);
            var nearPos = PositionOf(buildings, near, t);
            var bigPos = PositionOf(buildings, big, c);
            return new[]
            {
                new GodotQaShot("03-commercial-carpark", bigPos.X, bigPos.Y, 20f, 38f, 80f, 13f, WeatherPreset.Clear, 0, "", -1),
                new GodotQaShot("01-day-overview", t.X, t.Y, 35f, 42f, 320f, 11f, WeatherPreset.Clear, 0, "", -1),
                new GodotQaShot("02-street-closeup", shopTarget.X, shopTarget.Y, shopYaw, 5.0f, 11.5f, 9.5f, WeatherPreset.Clear, 0, "", -1),
                new GodotQaShot("04-interior-cutaway", nearPos.X, nearPos.Y, 45f, 62f, 24f, 12f, WeatherPreset.Clear, 0, "interior", near),
                new GodotQaShot("05-combat-action", street.X, street.Y, 118f, 24f, 13f, 15f, WeatherPreset.Overcast, 24, "combat", -1),
                new GodotQaShot("06-golden-hour", t.X, t.Y, 250f, 16f, 200f, 17.33f, WeatherPreset.Clear, 0, "", -1),
                new GodotQaShot("07-storm-rain", t.X, t.Y, 300f, 18f, 110f, 14f, WeatherPreset.Storm, 0, "", -1),
                new GodotQaShot("08-night-horde-260", street.X, street.Y, 200f, 32f, 34f, 22.5f, WeatherPreset.Clear, 260, "", -1),
            };
        }

        // Nearest paved road point to the town cluster — a clear urban street, not the CityCenter forest.
        private static Vector2 FindOpenStreetPoint(ZomberaMain host, Vector2 t)
        {
            if (host.WorldScene is null) return t;
            var r = ResidentialPodiumGrader.FindNearestRoad(host.WorldScene, t.X, t.Y);
            return r is { } road ? new Vector2(road.X, road.Z) : t;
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
        public static int FindCommercial(List<WorldSimBuildingMeta> buildings, Vector2 c, float radius)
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

        // Index of shot 04's cutaway building: the one nearest the densest cluster, exactly as Build() picks `near`.
        public static int FindCutaway(List<WorldSimBuildingMeta> buildings, Vector2 focus)
        {
            if (buildings == null || buildings.Count == 0) return -1;
            return FindNearest(buildings, DensestCluster(buildings, focus));
        }

        private static bool IsCommercial(string use) =>
            !string.IsNullOrEmpty(use)
            && (use.Contains("commerc", StringComparison.OrdinalIgnoreCase)
                || use.Contains("retail", StringComparison.OrdinalIgnoreCase)
                || use.Contains("shop", StringComparison.OrdinalIgnoreCase));

        // Building with the most neighbours inside 120 m (O(n²), runs once per QA session).
        private static Vector2 DensestCluster(List<WorldSimBuildingMeta> buildings, Vector2 fallback)
        {
            if (buildings == null || buildings.Count == 0) return fallback;
            int best = 0, bestCount = -1;
            for (var i = 0; i < buildings.Count; i++)
            {
                var p = new Vector2(buildings[i].X, buildings[i].Z);
                var n = 0;
                for (var j = 0; j < buildings.Count; j++) if (DistSq(buildings[j], p) < 120f * 120f) n++;
                if (n > bestCount) { bestCount = n; best = i; }
            }
            return new Vector2(buildings[best].X, buildings[best].Z);
        }

        private static float DistSq(WorldSimBuildingMeta b, Vector2 c)
        {
            var dx = b.X - c.X;
            var dz = b.Z - c.Y;
            return dx * dx + dz * dz;
        }
    }
}
