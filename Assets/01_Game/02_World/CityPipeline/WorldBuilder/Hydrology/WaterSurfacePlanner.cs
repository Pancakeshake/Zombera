using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Decides which rivers and lakes get a water surface and what their centre and height controls are.
    /// </summary>
    /// <remarks>
    ///     Lives beside the hydrology plan rather than in the Water assembly so the offline chain, which cannot compile
    ///     that assembly, still produces the same surfaces live builds its meshes from.
    /// </remarks>
    public static class WaterSurfacePlanner
    {
        /// <summary>One river run's controls and depths, as the mesh builder consumes them.</summary>
        public sealed class RiverSurface
        {
            public ulong StableId;
            public List<Vector3> Controls;
            public List<float> Depths;
        }

        public static List<RiverSurface> PlanRivers(
            HydrologyPlan hydrology, float seaLevelWorldY, out int invalidSkips)
        {
            invalidSkips = 0;
            var planned = new List<RiverSurface>();

            var features = hydrology.FootprintPlan?.Features;
            if (features != null && features.Count > 0)
            {
                PlanFeatureRivers(features, hydrology, planned);
                return planned;
            }

            PlanPolylineRivers(hydrology, seaLevelWorldY, planned, ref invalidSkips);
            return planned;
        }

        public static List<LakeRecord> PlanLakes(HydrologyPlan hydrology, out int invalidSkips)
        {
            invalidSkips = 0;
            var planned = new List<LakeRecord>();
            var lakes = hydrology.Lakes;
            if (lakes == null)
                return planned;

            for (var i = 0; i < lakes.Length; i++)
            {
                var lake = lakes[i];
                if (lake?.OutlineXZ == null || lake.OutlineXZ.Length < 3)
                {
                    invalidSkips++;
                    continue;
                }

                planned.Add(lake);
            }

            return planned;
        }

        private static void PlanFeatureRivers(
            IReadOnlyList<InlandWaterFootprintPlan.Feature> features,
            HydrologyPlan hydrology,
            List<RiverSurface> planned)
        {
            for (var f = 0; f < features.Count; f++)
            {
                var feature = features[f];
                if (feature == null || !feature.IsRiver || feature.Points == null || feature.Points.Count < 2)
                    continue;

                var controls = new List<Vector3>(feature.Points.Count);
                var depths = new List<float>(feature.Points.Count);
                for (var p = 0; p < feature.Points.Count; p++)
                {
                    var point = feature.Points[p];
                    if (point == null)
                        continue;
                    controls.Add(new Vector3(point.CenterXZ.x, point.SurfaceWorldY, point.CenterXZ.y));
                    depths.Add(ResolvePointDepth(point));
                }

                planned.Add(new RiverSurface
                {
                    StableId = feature.StableId,
                    Controls = controls,
                    Depths = depths,
                });
            }
        }

        private static void PlanPolylineRivers(
            HydrologyPlan hydrology,
            float seaLevelWorldY,
            List<RiverSurface> planned,
            ref int invalidSkips)
        {
            var rivers = hydrology.Rivers;
            if (rivers == null || rivers.Length == 0)
                return;

            for (var r = 0; r < rivers.Length; r++)
            {
                var river = rivers[r];
                if (river?.PointsXZ == null || river.PointsXZ.Length < 2)
                {
                    invalidSkips++;
                    continue;
                }

                var controls = new List<Vector3>(river.PointsXZ.Length);
                var depths = new List<float>(river.PointsXZ.Length);
                for (var p = 0; p < river.PointsXZ.Length; p++)
                {
                    var surfaceY = river.SurfaceWorldYMeters != null && p < river.SurfaceWorldYMeters.Length
                        ? river.SurfaceWorldYMeters[p]
                        : seaLevelWorldY;
                    controls.Add(new Vector3(river.PointsXZ[p].x, surfaceY, river.PointsXZ[p].y));
                    // The RAW polyline carries the river's own authored depth per point; the footprint's fitted clearance
                    // is the equivalent value when a plan exists, and this branch is only reached without one.
                    depths.Add(Mathf.Max(0.05f, river.DepthMeters != null && p < river.DepthMeters.Length
                        ? river.DepthMeters[p]
                        : 2f));
                }

                planned.Add(new RiverSurface
                {
                    StableId = river.StableId,
                    Controls = controls,
                    Depths = depths,
                });
            }
        }

        /// <summary>
        ///     Water depth at a footprint control.
        /// </summary>
        /// <remarks>
        ///     Uses the control's REQUESTED bed clearance, which is the depth the carve was asked to produce, rather than
        ///     re-sampling terrain. Re-sampling would report a depth that disagrees with the mesh wherever the
        ///     cross-section tapers toward the bank, and would cost a terrain lookup per control per rebuild.
        /// </remarks>
        public static float ResolvePointDepth(InlandWaterFootprintPlan.Point point) =>
            Mathf.Max(0.05f, point.RequestedBedClearanceMeters);
    }
}
