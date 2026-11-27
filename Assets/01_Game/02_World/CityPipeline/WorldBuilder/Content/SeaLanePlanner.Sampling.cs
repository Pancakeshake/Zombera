using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Site berths, water sampling and timetables.</summary>
    public static partial class SeaLanePlanner
    {
        private static Vector2 BerthXZ(RegionalSite site)
        {
            if (site.Kind == RegionalSiteKind.FerryLanding && site.Access != null)
                for (var i = 0; i < site.Access.Count; i++)
                {
                    var access = site.Access[i];
                    if (access?.Kind == "FerryBoardwalk" && access.PointsXZ != null && access.PointsXZ.Count >= 2)
                        return access.PointsXZ[access.PointsXZ.Count - 1];
                }

            if (site.Kind == RegionalSiteKind.HarborJetty && site.Parts != null)
                for (var i = 0; i < site.Parts.Count; i++)
                {
                    var part = site.Parts[i];
                    if (part?.Kind != "HarborJettyDeck" || part.Outline == null || part.Outline.Count == 0)
                        continue;
                    var centerX = 0f;
                    var centerZ = 0f;
                    for (var p = 0; p < part.Outline.Count; p++)
                    {
                        centerX += part.Outline[p].x;
                        centerZ += part.Outline[p].y;
                    }

                    centerX /= part.Outline.Count;
                    centerZ /= part.Outline.Count;
                    return new Vector2(2f * centerX - site.CenterXZ.x, 2f * centerZ - site.CenterXZ.y);
                }

            return site.CenterXZ;
        }

        private static string DisplayName(RegionalSite site)
        {
            if (!string.IsNullOrEmpty(site.Name))
                return site.Name;
            if (site.Parts != null && site.Parts.Count > 0 && !string.IsNullOrEmpty(site.Parts[0].Name))
                return site.Parts[0].Name;
            return site.Kind.ToString();
        }

        private static bool LineIsOcean(HydrologyPlan water, Vector2 start, Vector2 end)
        {
            var cell = water.CellSizeMeters;
            var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / (cell * 0.5f)));
            for (var step = 0; step <= steps; step++)
            {
                var point = Vector2.Lerp(start, end, (float)step / steps);
                var x = Mathf.FloorToInt((point.x - water.OriginXZ.x) / cell);
                var z = Mathf.FloorToInt((point.y - water.OriginXZ.y) / cell);
                if (x < 0 || z < 0 || x >= water.Width || z >= water.Height ||
                    water.WaterClass[z * water.Width + x] != WorldWaterClass.Ocean)
                    return false;
            }

            return true;
        }

        private static int CellIndex(HydrologyPlan water, Vector2 point)
        {
            var x = Mathf.FloorToInt((point.x - water.OriginXZ.x) / water.CellSizeMeters);
            var z = Mathf.FloorToInt((point.y - water.OriginXZ.y) / water.CellSizeMeters);
            x = Mathf.Clamp(x, 0, water.Width - 1);
            z = Mathf.Clamp(z, 0, water.Height - 1);
            return z * water.Width + x;
        }

        private static void Timetable(float length, string kind, out int duration, out int interval, out int first,
            out int departures)
        {
            var speed = kind == "ferry" ? FerrySpeedMetersPerSecond : CargoSpeedMetersPerSecond;
            duration = Mathf.Max(2, Mathf.CeilToInt(length / speed / 60f));
            interval = kind == "ferry" ? FerryIntervalMinutes : CargoIntervalMinutes;
            first = FirstDepartureMinute;
            departures = (LastDepartureMinute - FirstDepartureMinute) / interval + 1;
        }

        private static void SampleRoute(HydrologyPlan water, Vector2[] path, out int samples, out int land,
            out int shallow)
        {
            samples = 0;
            land = 0;
            shallow = 0;
            for (var i = 1; i < path.Length; i++)
            {
                var start = path[i - 1];
                var end = path[i];
                var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / SampleStepMeters));
                for (var step = 0; step <= steps; step++)
                {
                    var point = Vector2.Lerp(start, end, (float)step / steps);
                    var x = Mathf.FloorToInt((point.x - water.OriginXZ.x) / water.CellSizeMeters);
                    var z = Mathf.FloorToInt((point.y - water.OriginXZ.y) / water.CellSizeMeters);
                    if (x < 0 || z < 0 || x >= water.Width || z >= water.Height)
                    {
                        samples++;
                        land++;
                        continue;
                    }

                    var index = z * water.Width + x;
                    samples++;
                    if (water.WaterClass[index] != WorldWaterClass.Ocean)
                        land++;
                    else if (water.DepthMeters[index] < MinimumDepthMeters)
                        shallow++;
                }
            }
        }
    }
}
