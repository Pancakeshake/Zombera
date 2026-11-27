using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // A flagged street is a deck to every later pass (no grading, no frontage, never trimmed), so
    // only the part over the river may keep the flag.
    public static partial class CityLotFlow
    {
        /// <summary>
        ///     Cut each two-point bridge street down to its river span and landings; the dry parts
        ///     become streets. Runs after the joining steps, which need the whole flagged street to
        ///     see that it joins the blocks on both banks.
        /// </summary>
        private static void SplitBridgeSpans(List<RoadPolyline> roads, TownInput input)
        {
            var linkId = 590000;
            var kitId = 0;
            for (var r = 0; r < roads.Count; r++)
                kitId = Mathf.Max(kitId, roads[r].id);
            for (var r = roads.Count - 1; r >= 0; r--)
            {
                var road = roads[r];
                if (!road.isOrganicRiverBridge || road.pointsXZ.Count != 2)
                    continue;
                // Removed first: the splitter drops a dry part that lies on a street in the list.
                roads.RemoveAt(r);
                AddSpanParts(roads, road, CityStreetFirstLayout.SplitBridgeSpan(road.pointsXZ[0],
                    road.pointsXZ[1], point => LinkWet(point, input), roads), ref linkId, ref kitId);
            }
        }

        private static void AddSpanParts(List<RoadPolyline> roads, RoadPolyline road,
            List<(Vector2 A, Vector2 B, bool Bridge)> parts, ref int linkId, ref int kitId)
        {
            for (var p = 0; p < parts.Count; p++)
            {
                if (parts[p].Bridge &&
                    CityStreetFirstLayout.DuplicateBridge(roads, null, parts[p].A, parts[p].B))
                    continue;
                // The deck keeps the street's id; a dry part of a kit street stays in the kit range.
                var id = road.id;
                if (!parts[p].Bridge)
                    id = road.id >= 660000 ? ++kitId : linkId++;
                var part = new RoadPolyline
                {
                    id = id, roadClass = road.roadClass, widthMeters = road.widthMeters,
                    isOrganicRiverBridge = parts[p].Bridge, preserveWorldPath = road.preserveWorldPath
                };
                part.pointsXZ.Add(parts[p].A);
                part.pointsXZ.Add(parts[p].B);
                roads.Add(part);
            }
        }

        /// <summary>Every cell the harness trim cuts: water class, or a carved bed with depth.</summary>
        private static bool LinkWet(Vector2 point, TownInput input)
        {
            var field = input.Field;
            var plan = input.Water?.SourcePlan;
            if (field?.WorldHeights == null)
                return false;
            var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
            if (!InGrid(field, x, z))
                return false;
            var index = z * field.Width + x;
            if (plan?.WaterClass != null && index < plan.WaterClass.Length &&
                plan.WaterClass[index] != WorldWaterClass.None)
                return true;
            if (plan?.DepthMeters != null && index < plan.DepthMeters.Length &&
                plan.DepthMeters[index] > 0.05f)
                return true;
            return CityStreetFirstLayout.InRiverBand(plan, point);
        }
    }
}
