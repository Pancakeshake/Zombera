using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Pave one continuous ribbon with the same centerline the bus follows.
    public static partial class RegionalSiteConstruction
    {
        private static void BuildBusBay(ulong siteId, RegionalAccess access, LandformField field,
            List<RegionalBuiltPart> result)
        {
            var points = access.PointsXZ;
            var stations = new List<Vector2> { points[0] };
            for (var i = 1; i < points.Count; i++)
            {
                var divisions = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(points[i - 1], points[i]) / 2f));
                for (var step = 1; step <= divisions; step++)
                    stations.Add(Vector2.Lerp(points[i - 1], points[i], step / (float)divisions));
            }
            var vertices = new Vector3[stations.Count * 2];
            var triangles = new List<int>((stations.Count - 1) * 6);
            for (var i = 0; i < stations.Count; i++)
                AddBayStation(access.Kind, field, stations, i, vertices, triangles);
            result.Add(new RegionalBuiltPart(siteId, access.Kind, access.Kind, vertices, triangles.ToArray(), true));
        }

        private static void AddBayStation(string kind, LandformField field, List<Vector2> points, int i,
            Vector3[] vertices, List<int> triangles)
        {
            var last = points.Count - 1;
            var direction = (points[Mathf.Min(last, i + 1)] - points[Mathf.Max(0, i - 1)]).normalized;
            var side = new Vector2(-direction.y, direction.x);
            var mouth = kind == "BusBayIn" ? points[0] : points[last];
            var flare = Mathf.Clamp01(1f - Vector2.Distance(points[i], mouth) / 6f);
            var halfWidth = RegionalBusVehicleLayout.BayWidthMeters * 0.5f + flare * 0.45f;
            var berth = kind == "BusBayIn" ? points[last] : points[0];
            var doorDistance = Vector2.Distance(points[i], berth);
            var curb = kind == "BusBayOut" ? Mathf.Clamp01((1.7f - Mathf.Abs(doorDistance -
                RegionalBusVehicleLayout.DoorForwardMeters)) / 1.25f) : 0f;
            var curbWidth = Mathf.Lerp(halfWidth, RegionalBusVehicleLayout.CurbFromBerthMeters, curb);
            var curbVector = GetBayCurbDirection(kind, points, berth);
            var curbSign = Vector2.Dot(curbVector, side);
            vertices[2 * i] = Ground(field, points[i] - side * (curbSign < 0f ? curbWidth : halfWidth), 0.08f);
            vertices[2 * i + 1] = Ground(field, points[i] + side * (curbSign > 0f ? curbWidth : halfWidth), 0.08f);
            if (i < last)
                triangles.AddRange(new[] { 2 * i, 2 * i + 1, 2 * i + 2, 2 * i + 1, 2 * i + 3, 2 * i + 2 });
        }

        private static Vector2 GetBayCurbDirection(string kind, IReadOnlyList<Vector2> points, Vector2 berth)
        {
            var entry = kind == "BusBayIn";
            var berthForward = entry ? berth - points[^2] : points[1] - berth;
            var left = new Vector2(-berthForward.y, berthForward.x);
            var mouth = entry ? points[0] : points[^1];
            return left * (Mathf.Sign(Vector2.Dot(mouth - berth, left)) * (entry ? 1f : -1f));
        }
    }
}
