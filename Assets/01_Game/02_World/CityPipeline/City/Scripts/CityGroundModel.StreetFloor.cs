// CityGroundModel.StreetFloor: the lowest street bed over each carriageway cell, so one street's terrace or bank
// cut never digs a neighbouring street's carriageway below that street's own bed.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        // R27 (P15): NaN off streets. Where two carriageways overlap (a junction) the lower bed wins, so the lower
        // street can still cut its own end down to its bed.
        private static float[] StreetBedFloor(LandformField field, IReadOnlyList<RoadPolyline> roads)
        {
            var floor = new float[field.WorldHeights.Length];
            Array.Fill(floor, float.NaN);
            if (roads == null)
                return floor;
            foreach (var road in roads)
                FloorRoad(field, floor, road);
            return floor;
        }

        private static void FloorRoad(LandformField field, float[] floor, RoadPolyline road)
        {
            var points = road?.pointsXZ;
            var profile = road?.profileY;
            if (points == null || profile == null || points.Count < 2 || profile.Count != points.Count || road.isOrganicRiverBridge)
                return;
            var reach = Mathf.Max(0.01f, (road.widthMeters > 0f ? road.widthMeters : 6f) * 0.5f) + field.CellSize * 0.5f;
            for (var i = 1; i < points.Count; i++)
                FloorSegment(field, floor, points[i - 1], points[i], profile[i - 1], profile[i], reach);
        }

        private static void FloorSegment(LandformField field, float[] floor, Vector2 a, Vector2 b, float ya, float yb, float reach)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var x0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.x, b.x) - reach - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.y, b.y) - reach - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.x, b.x) + reach - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.y, b.y) + reach - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var center = field.CellCenterXZ(x, z);
                    var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(center - a, delta) / length);
                    if (Vector2.Distance(center, a + delta * t) > reach)
                        continue;
                    var index = field.Index(x, z);
                    var bed = Mathf.Lerp(ya, yb, t);
                    floor[index] = float.IsNaN(floor[index]) ? bed : Mathf.Min(floor[index], bed);
                }
            }
        }

        private static float AboveFloor(float[] floor, int index, float target) =>
            floor == null || float.IsNaN(floor[index]) ? target : Mathf.Max(target, floor[index]);
    }
}
