#if UNITY_EDITOR
// WorldProbeCatalog.ShoreEdges.cs
// Traces the coastline on ALL FOUR map edges and reports articulation per side, plus how fast the
// terrain rises inland of the shoreline.
//
// WHY: the existing shoreline probe traces the west edge only, so it cannot answer "why is ONE edge
// straight?" - and per-edge displacement amplitude is rolled independently per side (measured on seed 1:
// West 1.295, East 0.807, South 1.100, North 0.758). A single-edge probe silently reports the healthiest
// edge on the map as if it spoke for all of them.
//
// The inland-rise columns are the instrument for "is a mountain sitting on the coast?": the interior
// orogens are held only offshore+shelf (250 m) from an ocean edge, and that keep-out deliberately excludes
// the beach band so ranges may terminate at / rise from beaches. Where they do, the sea-level contour is the
// mountain FOOT rather than the ocean coast, and no shoreline displacement can cut bays into it.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string ShoreEdgesProbe = "shore-edges";

        /// <summary>Spacing along the edge that the shoreline is traced on.</summary>
        private const float EdgeTraceStepMeters = 40f;

        /// <summary>Spacing of the inward scan used to find each crossing.</summary>
        private const float EdgeScanStepMeters = 6f;

        /// <summary>
        ///     How far inland the scan looks for the shoreline. Must exceed the deepest bay on ANY edge, or the
        ///     edges return different crossing counts and their path-length ratios are not comparable (measured
        ///     at 1500 m: North found 197 crossings against 261-281 elsewhere, inflating its ratio).
        /// </summary>
        private const float EdgeScanDepthMeters = 3000f;

        private const float EdgeMarginMeters = 400f;

        /// <summary>One traced shoreline sample. Along is stored WITH the crossing so indices cannot misalign.</summary>
        private readonly struct EdgeCrossing
        {
            public readonly float Along;
            public readonly float Inward;

            public EdgeCrossing(float along, float inward)
            {
                Along = along;
                Inward = inward;
            }
        }

        private static EditorJobResult RunShoreEdges(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine(sampler.Describe());
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason,
                    builder.ToString());

            var bounds = sampler.Bounds;
            builder.AppendLine("        crossings  waviness  pathLen  ratio  bays@400m  bays@2000m" +
                               "  rise+150m  rise+450m  rise+1000m");
            var sides = new[]
            {
                WorldMapEdgeSide.West, WorldMapEdgeSide.East,
                WorldMapEdgeSide.South, WorldMapEdgeSide.North
            };
            for (var s = 0; s < sides.Length; s++)
            {
                if (sampler.Exhausted)
                    break;
                AppendEdge(builder, sampler, bounds, sides[s]);
            }

            builder.AppendLine(sampler.Describe());
            builder.AppendLine();
            builder.AppendLine("ratio         = pathLength / straight span; a coved edge is well above 1.0.");
            builder.AppendLine("rise+Nm       = mean height gained above the shoreline N metres inland.");
            builder.AppendLine("  Large rise within 150-450 m means an interior OROGEN is standing on the coast: the");
            builder.AppendLine("  sea-level contour is then the mountain foot, and shoreline displacement cannot cut");
            builder.AppendLine("  bays into it no matter how it is tuned. Flat coastal land is the precondition for coves.");
            return EditorJobResult.Success(builder.ToString());
        }

        private static void AppendEdge(
            StringBuilder builder, TerrainGridSampler sampler, Bounds bounds, WorldMapEdgeSide side)
        {
            var alongMin = AlongMin(bounds, side) + EdgeMarginMeters;
            var alongMax = AlongMax(bounds, side) - EdgeMarginMeters;
            var crossings = new List<EdgeCrossing>();

            for (var along = alongMin; along <= alongMax; along += EdgeTraceStepMeters)
            {
                if (sampler.Exhausted)
                    break;

                if (TryFindCrossing(sampler, bounds, side, along, out var inward))
                    crossings.Add(new EdgeCrossing(along, inward));
            }

            if (crossings.Count < 2)
            {
                builder.AppendLine(side.ToString().PadRight(7) + " no shoreline traced");
                return;
            }

            var min = float.MaxValue;
            var max = float.MinValue;
            var path = 0f;
            for (var i = 0; i < crossings.Count; i++)
            {
                var inward = crossings[i].Inward;
                if (inward < min) min = inward;
                if (inward > max) max = inward;
                if (i == 0)
                    continue;
                var d = inward - crossings[i - 1].Inward;
                path += Mathf.Sqrt(d * d + EdgeTraceStepMeters * EdgeTraceStepMeters);
            }

            var straight = (crossings.Count - 1) * EdgeTraceStepMeters;
            builder.AppendLine(
                side.ToString().PadRight(7) +
                crossings.Count.ToString().PadLeft(10) +
                (max - min).ToString("F0", CultureInfo.InvariantCulture).PadLeft(9) +
                path.ToString("F0", CultureInfo.InvariantCulture).PadLeft(9) +
                (path / Mathf.Max(1f, straight)).ToString("F2", CultureInfo.InvariantCulture).PadLeft(7) +
                CountBays(crossings, 400f).ToString().PadLeft(11) +
                CountBays(crossings, 2000f).ToString().PadLeft(11) +
                InlandRise(sampler, bounds, side, crossings, 150f).ToString("F0", CultureInfo.InvariantCulture).PadLeft(11) +
                InlandRise(sampler, bounds, side, crossings, 450f).ToString("F0", CultureInfo.InvariantCulture).PadLeft(11) +
                InlandRise(sampler, bounds, side, crossings, 1000f).ToString("F0", CultureInfo.InvariantCulture).PadLeft(12));
        }

        /// <summary>
        ///     Mean height gained ABOVE the shoreline at a given distance inland - the "is a mountain on the
        ///     coast?" measurement.
        /// </summary>
        private static float InlandRise(
            TerrainGridSampler sampler,
            Bounds bounds,
            WorldMapEdgeSide side,
            List<EdgeCrossing> crossings,
            float inlandMeters)
        {
            var sum = 0f;
            var count = 0;
            for (var i = 0; i < crossings.Count; i += 4)
            {
                var crossing = crossings[i];
                PositionAt(side, bounds, crossing.Along, crossing.Inward, out var sx, out var sz);
                PositionAt(side, bounds, crossing.Along, crossing.Inward + inlandMeters, out var ix, out var iz);
                if (!sampler.TrySampleHeight(sx, sz, out var atShore))
                    continue;
                if (!sampler.TrySampleHeight(ix, iz, out var inland))
                    continue;

                sum += inland - atShore;
                count++;
            }

            return count == 0 ? 0f : sum / count;
        }

        private static float AlongMin(Bounds bounds, WorldMapEdgeSide side) =>
            side is WorldMapEdgeSide.West or WorldMapEdgeSide.East ? bounds.min.z : bounds.min.x;

        private static float AlongMax(Bounds bounds, WorldMapEdgeSide side) =>
            side is WorldMapEdgeSide.West or WorldMapEdgeSide.East ? bounds.max.z : bounds.max.x;

        /// <summary>World position at an inward distance from the named edge.</summary>
        private static void PositionAt(
            WorldMapEdgeSide side, Bounds bounds, float along, float inward, out float x, out float z)
        {
            switch (side)
            {
                case WorldMapEdgeSide.West:
                    x = bounds.min.x + inward; z = along; break;
                case WorldMapEdgeSide.East:
                    x = bounds.max.x - inward; z = along; break;
                case WorldMapEdgeSide.South:
                    x = along; z = bounds.min.z + inward; break;
                default:
                    x = along; z = bounds.max.z - inward; break;
            }
        }

        /// <summary>Inward distance from the named edge at which the terrain first rises above sea level.</summary>
        private static bool TryFindCrossing(
            TerrainGridSampler sampler, Bounds bounds, WorldMapEdgeSide side, float along, out float inward)
        {
            inward = 0f;
            var steps = Mathf.CeilToInt(EdgeScanDepthMeters / EdgeScanStepMeters);
            for (var i = 0; i <= steps; i++)
            {
                var d = i * EdgeScanStepMeters;
                PositionAt(side, bounds, along, d, out var x, out var z);
                if (!sampler.TrySampleHeight(x, z, out var height))
                    continue;
                if (height <= 0f)
                    continue;

                inward = d;
                return true;
            }

            return false;
        }

        /// <summary>
        ///     Bays/headlands as thresholded inflections at a given detrend window.
        ///     <para>
        ///     The window IS the scale filter: detrending over +/-window/2 makes anything much longer than the
        ///     window look locally linear and vanish from the residual. A 3 km undulation is therefore invisible
        ///     to a 400 m window, so both a short and a long window are reported - measuring only one scale is
        ///     how a change can land and still read as "no effect".
        ///     </para>
        /// </summary>
        private static int CountBays(List<EdgeCrossing> crossings, float windowMeters)
        {
            var halfWindow = Mathf.Max(1, Mathf.RoundToInt(windowMeters * 0.5f / EdgeTraceStepMeters));
            const float MinAmplitude = 40f;
            var pairs = 0;
            var previous = 0;
            for (var i = 0; i < crossings.Count; i++)
            {
                var sum = 0f;
                var count = 0;
                for (var k = Mathf.Max(0, i - halfWindow); k <= Mathf.Min(crossings.Count - 1, i + halfWindow); k++)
                {
                    sum += crossings[k].Inward;
                    count++;
                }

                var residual = crossings[i].Inward - sum / count;
                if (Mathf.Abs(residual) < MinAmplitude)
                {
                    previous = 0;
                    continue;
                }

                var sign = residual > 0f ? 1 : -1;
                if (previous != 0 && sign != previous)
                    pairs++;
                previous = sign;
            }

            return pairs;
        }
    }
}
#endif
