using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Offline finalisation: stamp the rail corridor into the recorded height field so the map and viewer
    // test the same terrain the rail was fitted to. Deeper than the limit stays a W9 tunnel placeholder.
    public static partial class WorldRailPlanner
    {
        private const float RailStampHalfWidthMeters = 50f;
        private const float RailStampBlendMeters = 70f;
        private const float RailMaximumCutFillMeters = 10f;
        private const float RailStampMaxEarthworkMeters = 10f;
        private const float RailTerraceToleranceMeters = 2f;
        private static float _stampedCutMaxMeters;
        private static float _stampedFillMaxMeters;
        private static float _tunnelCoverMaxMeters;
        private static float _viaductHeightMaxMeters;

        private static WorldRailPlan ApplyOfflineCutFill(WorldRailPlan plan, LandformField field, HydrologyPlan hydrology)
        {
            _stampedCutMaxMeters = 0f;
            _stampedFillMaxMeters = 0f;
            _tunnelCoverMaxMeters = 0f;
            _viaductHeightMaxMeters = 0f;
            if (!WorldFeatureExport.Enabled)
                return plan;
            var count = field.WorldHeights.Length;
            var bestDistance = new float[count];
            var target = new float[count];
            var preStamp = (float[])field.WorldHeights.Clone();
            var extraTunnels = new List<WorldRailPlaceholder>[plan.Links.Count];
            var extraViaducts = new List<WorldRailPlaceholder>[plan.Links.Count];
            Array.Fill(bestDistance, float.PositiveInfinity);
            for (var linkIndex = 0; linkIndex < plan.Links.Count; linkIndex++)
            {
                var link = plan.Links[linkIndex];
                var points = link.Centerline;
                var conflictIndex = new List<int>();
                var conflictKind = new List<int>();
                for (var i = 0; i < points.Count; i++)
                {
                    var point = points[i];
                    if (IsWaterAt(hydrology, point))
                        continue;
                    var ground = LandformFieldSampling.SampleBilinear(field, point.x, point.z);
                    if (InPlaceholder(link.Tunnels, i))
                    {
                        _tunnelCoverMaxMeters = Mathf.Max(_tunnelCoverMaxMeters, ground - point.y);
                        continue;
                    }
                    if (InPlaceholder(link.Viaducts, i))
                    {
                        _viaductHeightMaxMeters = Mathf.Max(_viaductHeightMaxMeters, point.y - ground);
                        continue;
                    }
                    var cut = ground - point.y;
                    var fill = point.y - ground;
                    if (cut > RailMaximumCutFillMeters || fill > RailMaximumCutFillMeters)
                    {
                        // Deeper than the stamp limit: the profile already treats this as a structure,
                        // but the deck's own placeholder was fitted to the coarse route ground.
                        conflictIndex.Add(i);
                        conflictKind.Add(cut > 0f ? 1 : 2);
                        if (cut > 0f)
                            _tunnelCoverMaxMeters = Mathf.Max(_tunnelCoverMaxMeters, cut);
                        else
                            _viaductHeightMaxMeters = Mathf.Max(_viaductHeightMaxMeters, fill);
                        continue;
                    }
                    _stampedCutMaxMeters = Mathf.Max(_stampedCutMaxMeters, cut);
                    _stampedFillMaxMeters = Mathf.Max(_stampedFillMaxMeters, fill);
                    CollectPoint(field, hydrology, point, bestDistance, target);
                }
                extraTunnels[linkIndex] = CollectSpans(conflictIndex, conflictKind, points, 1);
                extraViaducts[linkIndex] = CollectSpans(conflictIndex, conflictKind, points, 2);
            }
            for (var index = 0; index < count; index++)
            {
                if (float.IsPositiveInfinity(bestDistance[index]))
                    continue;
                var center = field.CellCenterXZ(index % field.Width, index / field.Width);
                // A corridor blend must not fill water: the span is the bridge, and raising the bed
                // there creates land (and W6 islets) instead of a crossing.
                if (IsWaterAt(hydrology, center.x, center.y))
                    continue;
                var weight = bestDistance[index] <= RailStampHalfWidthMeters
                    ? 1f
                    : 1f - (bestDistance[index] - RailStampHalfWidthMeters) /
                      (RailStampBlendMeters - RailStampHalfWidthMeters);
                // A deck this far off the local ground is a viaduct (or a tunnel), not an earthwork;
                // leave the natural ground under it instead of building a fill to the deck.
                var stamped = Mathf.Lerp(field.WorldHeights[index], target[index], weight);
                if (Mathf.Abs(stamped - preStamp[index]) > RailStampMaxEarthworkMeters)
                    continue;
                field.WorldHeights[index] = stamped;
            }
            CorrectNearVertices(plan, field, hydrology, preStamp);
            GrowViaductsOffStampedGround(plan, field, hydrology, extraViaducts);
            WriteHeights(field);
            var links = new List<WorldRailLink>(plan.Links.Count);
            for (var i = 0; i < plan.Links.Count; i++)
            {
                var link = plan.Links[i];
                var tunnels = new List<WorldRailPlaceholder>(link.Tunnels);
                var viaducts = new List<WorldRailPlaceholder>(link.Viaducts);
                if (extraTunnels[i] != null) tunnels.AddRange(extraTunnels[i]);
                if (extraViaducts[i] != null) viaducts.AddRange(extraViaducts[i]);
                links.Add(new WorldRailLink(link.FromSiteId, link.ToSiteId, link.Centerline, link.Bridges,
                    link.RoadOverpasses, tunnels, viaducts));
            }
            return new WorldRailPlan(new List<WorldRailStation>(plan.Stations), links, plan.Omissions,
                plan.IsInterchangePlan);
        }

        // P14 R12: a viaduct runs on while its deck still stands more than 5 m over the stamped ground: an
        // abutment fill the stamp could not raise (earthwork limit, blend) otherwise floats the track.
        private const float RailViaductAbutmentFillMeters = 5f;

        private static void GrowViaductsOffStampedGround(
            WorldRailPlan plan, LandformField field, HydrologyPlan hydrology, List<WorldRailPlaceholder>[] extraViaducts)
        {
            for (var linkIndex = 0; linkIndex < plan.Links.Count; linkIndex++)
            {
                var link = plan.Links[linkIndex];
                var deck = ViaductDeckPoints(link, field, hydrology, extraViaducts[linkIndex]);
                var indices = new List<int>();
                var kinds = new List<int>();
                for (var i = 0; i < deck.Length; i++)
                {
                    if (!deck[i] || InPlaceholder(link.Viaducts, i))
                        continue;
                    indices.Add(i);
                    kinds.Add(2);
                }

                extraViaducts[linkIndex] = CollectSpans(indices, kinds, link.Centerline, 2);
            }
        }

        private static bool[] ViaductDeckPoints(
            WorldRailLink link, LandformField field, HydrologyPlan hydrology, List<WorldRailPlaceholder> extra)
        {
            var points = link.Centerline;
            var deck = new bool[points.Count];
            for (var i = 0; i < points.Count; i++)
                deck[i] = InPlaceholder(link.Viaducts, i) || (extra != null && InPlaceholder(extra, i));
            for (var i = 1; i < points.Count; i++)
                deck[i] |= deck[i - 1] && GrowsDeck(link, field, hydrology, i);
            for (var i = points.Count - 2; i >= 0; i--)
                deck[i] |= deck[i + 1] && GrowsDeck(link, field, hydrology, i);
            return deck;
        }

        private static bool GrowsDeck(WorldRailLink link, LandformField field, HydrologyPlan hydrology, int index)
        {
            var point = link.Centerline[index];
            return point.y - LandformFieldSampling.SampleBilinear(field, point.x, point.z) > RailViaductAbutmentFillMeters
                && !IsWaterAt(hydrology, point) && !InPlaceholder(link.Tunnels, index);
        }

        private static List<WorldRailPlaceholder> CollectSpans(List<int> indices, List<int> kinds,
            IReadOnlyList<Vector3> points, int kind)
        {
            List<WorldRailPlaceholder> spans = null;
            for (var i = 0; i < indices.Count; i++)
            {
                if (kinds[i] != kind)
                    continue;
                var first = i;
                var last = i;
                while (last + 1 < indices.Count && kinds[last + 1] == kind &&
                       indices[last + 1] == indices[last] + 1)
                    last++;
                var length = 0f;
                for (var k = first + 1; k <= last; k++)
                    length += Vector2.Distance(
                        new Vector2(points[indices[k - 1]].x, points[indices[k - 1]].z),
                        new Vector2(points[indices[k]].x, points[indices[k]].z));
                spans ??= new List<WorldRailPlaceholder>();
                spans.Add(new WorldRailPlaceholder(indices[first], indices[last],
                    points[indices[first]], points[indices[last]], length));
                i = last;
            }
            return spans;
        }

        /// <summary>
        ///     After the final terrace pass the recorded ground is stepped; a deck that now sits off it is a
        ///     structure, not a cut. Mark those spans so the audit does not read a tunnel/viaduct as a grade error.
        /// </summary>
        public static WorldRailPlan MarkTerrainStructures(WorldRailPlan plan, LandformField field)
        {
            if (plan?.Links == null || field?.WorldHeights == null)
                return plan;
            var links = new List<WorldRailLink>(plan.Links.Count);
            for (var linkIndex = 0; linkIndex < plan.Links.Count; linkIndex++)
            {
                var link = plan.Links[linkIndex];
                var points = link.Centerline;
                var conflictIndex = new List<int>();
                var conflictKind = new List<int>();
                for (var i = 0; i < points.Count; i++)
                {
                    if (InPlaceholder(link.Tunnels, i) || InPlaceholder(link.Viaducts, i))
                        continue;
                    var point = points[i];
                    var ground = AuditGround(field, point.x, point.z);
                    var difference = point.y - ground;
                    if (Mathf.Abs(difference) <= RailTerraceToleranceMeters)
                        continue;
                    if (difference > 0f)
                    {
                        if (difference > 60f)
                            continue;
                        _viaductHeightMaxMeters = Mathf.Max(_viaductHeightMaxMeters, difference);
                        conflictIndex.Add(i);
                        conflictKind.Add(2);
                    }
                    else
                    {
                        _tunnelCoverMaxMeters = Mathf.Max(_tunnelCoverMaxMeters, -difference);
                        conflictIndex.Add(i);
                        conflictKind.Add(1);
                    }
                }
                var tunnels = new List<WorldRailPlaceholder>(link.Tunnels);
                var viaducts = new List<WorldRailPlaceholder>(link.Viaducts);
                var extraTunnels = CollectSpans(conflictIndex, conflictKind, points, 1);
                var extraViaducts = CollectSpans(conflictIndex, conflictKind, points, 2);
                if (extraTunnels != null) tunnels.AddRange(extraTunnels);
                if (extraViaducts != null) viaducts.AddRange(extraViaducts);
                links.Add(new WorldRailLink(link.FromSiteId, link.ToSiteId, link.Centerline, link.Bridges,
                    link.RoadOverpasses, tunnels, MergeTouching(viaducts, points)));
            }
            return new WorldRailPlan(new List<WorldRailStation>(plan.Stations), links, plan.Omissions,
                plan.IsInterchangePlan);
        }

        // P14 R12c: a grown abutment touching a span is one deck, not a separate zero-length stub.
        private static List<WorldRailPlaceholder> MergeTouching(List<WorldRailPlaceholder> spans, IReadOnlyList<Vector3> points)
        {
            var indices = new List<int>();
            var kinds = new List<int>();
            for (var i = 0; i < points.Count; i++)
            {
                if (!InPlaceholder(spans, i))
                    continue;
                indices.Add(i);
                kinds.Add(2);
            }
            return CollectSpans(indices, kinds, points, 2) ?? new List<WorldRailPlaceholder>();
        }

        private static bool InPlaceholder(IReadOnlyList<WorldRailPlaceholder> spans, int index)
        {
            foreach (var span in spans)
                if (index >= span.FirstPoint && index <= span.LastPoint)
                    return true;
            return false;
        }

        private static void CorrectNearVertices(WorldRailPlan plan, LandformField field, HydrologyPlan hydrology,
            float[] preStamp)
        {
            for (var pass = 0; pass < 1; pass++)
            {
                for (var linkIndex = 0; linkIndex < plan.Links.Count; linkIndex++)
                {
                    var points = plan.Links[linkIndex].Centerline;
                    for (var i = 0; i < points.Count; i++)
                    {
                        var point = points[i];
                        if (IsWaterAt(hydrology, point))
                            continue;
                        if (Mathf.Abs(point.y - LandformFieldSampling.SampleBilinear(field, point.x, point.z)) > 10f)
                            continue;
                        var lx = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize - 0.5f);  // the 2x2 cells whose centres surround the point
                        var lz = Mathf.FloorToInt((point.z - field.OriginXZ.y) / field.CellSize - 0.5f);  // the 2x2 cells whose centres surround the point
                        for (var dz = 0; dz <= 1; dz++)
                        for (var dx = 0; dx <= 1; dx++)
                        {
                            if (lx + dx < 0 || lz + dz < 0 || lx + dx >= field.Width || lz + dz >= field.Height)
                                continue;
                            if (IsWaterAt(hydrology, field.CellCenterXZ(lx + dx, lz + dz).x, field.CellCenterXZ(lx + dx, lz + dz).y))
                                continue;
                            var index = field.Index(lx + dx, lz + dz);
                            if (preStamp != null && preStamp.Length == field.WorldHeights.Length &&
                                Mathf.Abs(point.y - preStamp[index]) > RailStampMaxEarthworkMeters)
                                continue;
                            field.WorldHeights[index] = point.y;
                        }
                    }
                }
            }
        }

        /// <summary>The audit reads the ground at cell centres, like the terrain bake (LandformFieldSampling).</summary>
        private static float AuditGround(LandformField field, float x, float z) =>
            LandformFieldSampling.SampleBilinear(field, x, z);

        private static void CollectPoint(LandformField field, HydrologyPlan hydrology, Vector3 point,
            float[] bestDistance, float[] target)
        {
            var cell = field.CellSize;
            var centerX = Mathf.FloorToInt((point.x - field.OriginXZ.x) / cell);
            var centerZ = Mathf.FloorToInt((point.z - field.OriginXZ.y) / cell);
            var reach = Mathf.CeilToInt((RailStampBlendMeters + cell) / cell);
            for (var dz = -reach; dz <= reach; dz++)
            for (var dx = -reach; dx <= reach; dx++)
            {
                var x = centerX + dx;
                var z = centerZ + dz;
                if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                    continue;
                var wx = field.OriginXZ.x + (x + 0.5f) * cell;
                var wz = field.OriginXZ.y + (z + 0.5f) * cell;
                var distance = Vector2.Distance(new Vector2(point.x, point.z), new Vector2(wx, wz));
                if (distance > RailStampBlendMeters)
                    continue;
                var index = field.Index(x, z);
                if (distance >= bestDistance[index])
                    continue;
                bestDistance[index] = distance;
                target[index] = point.y;
            }
        }

        private static float SeaLevelOf(HydrologyPlan hydrology)
        {
            if (hydrology?.WaterClass == null)
                return float.MinValue;
            for (var i = 0; i < hydrology.WaterClass.Length; i++)
                if (hydrology.WaterClass[i] == WorldWaterClass.Ocean)
                    return hydrology.SurfaceWorldY[i];
            return float.MinValue;
        }

        private static bool IsWaterAt(HydrologyPlan hydrology, Vector3 point) =>
            IsWaterAt(hydrology, point.x, point.z);

        private static bool IsWaterAt(HydrologyPlan hydrology, float x, float z)
        {
            var local = (new Vector2(x, z) - hydrology.OriginXZ) / hydrology.CellSizeMeters;
            var ix = Mathf.FloorToInt(local.x);
            var iz = Mathf.FloorToInt(local.y);
            if (!hydrology.TrySampleCell(ix, iz, out var water))
                return false;
            return water.Class != WorldWaterClass.None || water.DepthMeters > 0f;
        }

        private static void WriteHeights(LandformField field)
        {
            var features = global::System.Environment.GetEnvironmentVariable("ZOMBERA_FEATURE_EXPORT_DIR");
            if (string.IsNullOrEmpty(features))
                return;
            var seedDir = Directory.GetParent(features)?.FullName;
            if (string.IsNullOrEmpty(seedDir))
                return;
            var bytes = new byte[field.WorldHeights.Length * sizeof(float)];
            Buffer.BlockCopy(field.WorldHeights, 0, bytes, 0, bytes.Length);
            File.WriteAllBytes(Path.Combine(seedDir, "landform-heights-post-tunnels.f32"), bytes);
        }
    }
}
