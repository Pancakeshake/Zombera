// HydrologySolver partial: tributary splits and confluence bookkeeping.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class HydrologySolver
    {
        /// <summary>
        ///     Splits a few non-longest mountain rivers into an upper tributary and a lower trunk at a point on the
        ///     existing course. The channel geometry is unchanged, so this adds no carve work; it records the
        ///     tributary reach that the basin already has without inventing a connector across the terrain.
        /// </summary>
        private static RiverPolyline[] SplitForConfluences(
            RiverPolyline[] rivers, LandformField field, bool[] padCore, int wanted)
        {
            if (rivers == null || rivers.Length == 0 || wanted <= 0)
                return rivers;

            var list = new List<RiverPolyline>(rivers);
            var order = new List<int>(list.Count);
            for (var i = 0; i < list.Count; i++)
                order.Add(i);
            order.Sort((a, b) => MeasureRiver(list[b]).CompareTo(MeasureRiver(list[a])));

            var created = 0;
            foreach (var index in order)
            {
                if (created >= wanted || index >= list.Count)
                    break;
                if (index == order[0])
                    continue;
                var source = list[index];
                if (source?.PointsXZ == null || source.Kind != RiverKind.MainStem || source.PointsXZ.Length < 24)
                    continue;
                var split = Mathf.RoundToInt(source.PointsXZ.Length * 0.62f);
                split = Mathf.Clamp(split, 10, source.PointsXZ.Length - 10);
                if (IsPadPoint(field, padCore, source.PointsXZ[split]))
                {
                    var found = false;
                    for (var offset = 1; offset < source.PointsXZ.Length / 5 && !found; offset++)
                    {
                        foreach (var candidate in new[] { split + offset, split - offset })
                        {
                            if (candidate < 10 || candidate > source.PointsXZ.Length - 10)
                                continue;
                            if (IsPadPoint(field, padCore, source.PointsXZ[candidate]))
                                continue;
                            split = candidate;
                            found = true;
                            break;
                        }
                    }

                    if (!found)
                        continue;
                }

                var splitPoint = source.PointsXZ[split];

                var lower = CloneRiver(source);
                lower.PointsXZ = Slice(source.PointsXZ, split, source.PointsXZ.Length - split);
                lower.WidthMeters = Slice(source.WidthMeters, split, lower.PointsXZ.Length);
                lower.DepthMeters = Slice(source.DepthMeters, split, lower.PointsXZ.Length);
                lower.InOceanAtPoint = Slice(source.InOceanAtPoint, split, lower.PointsXZ.Length);
                lower.SurfaceWorldYMeters = Slice(source.SurfaceWorldYMeters, split, lower.PointsXZ.Length);

                var upper = CloneRiver(source);
                upper.PointsXZ = Slice(source.PointsXZ, 0, split + 1);
                upper.WidthMeters = Slice(source.WidthMeters, 0, split + 1);
                upper.DepthMeters = Slice(source.DepthMeters, 0, split + 1);
                upper.InOceanAtPoint = Array.Empty<bool>();
                upper.SurfaceWorldYMeters = Slice(source.SurfaceWorldYMeters, 0, split + 1);
                upper.StableId = source.StableId ^ 0x9E3779B97F4A7C15UL;
                upper.ParentRiverStableId = lower.StableId;
                upper.RiverSystemStableId = lower.RiverSystemStableId;
                upper.Kind = RiverKind.Tributary;
                upper.HasOceanMouth = false;
                upper.OceanMouthXZ = default;
                upper.HasConfluence = true;
                upper.ConfluenceXZ = splitPoint;

                list[index] = lower;
                list.Add(upper);
                created++;
            }

            return list.ToArray();
        }

        private static RiverPolyline CloneRiver(RiverPolyline source) => new()
        {
            StableId = source.StableId,
            RiverSystemStableId = source.RiverSystemStableId,
            ParentRiverStableId = source.ParentRiverStableId,
            Kind = source.Kind,
            FlowAccumulation = source.FlowAccumulation,
            HasOceanMouth = source.HasOceanMouth,
            OceanMouthXZ = source.OceanMouthXZ,
            HasConfluence = source.HasConfluence,
            ConfluenceXZ = source.ConfluenceXZ,
            SourceLakeStableId = source.SourceLakeStableId,
            JoinLakeStableId = source.JoinLakeStableId
        };

        private static T[] Slice<T>(T[] source, int start, int count)
        {
            if (source == null || source.Length == 0)
                return Array.Empty<T>();
            var result = new T[Mathf.Max(0, count)];
            Array.Copy(source, Mathf.Min(start, source.Length), result, 0,
                Mathf.Min(result.Length, source.Length - Mathf.Min(start, source.Length)));
            return result;
        }
    }
}
