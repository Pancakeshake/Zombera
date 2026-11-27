// InlandWaterFootprintPlan partial: the water surface follows its bed, and a drop is a fall.
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     R135: outside lakes the free surface may stand at most <see cref="MaxSurfaceAboveBedMeters" />
    ///     above the carved bed, so where the bed drops the surface drops with it. Each control-to-control
    ///     drop over the bound is one fall.
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>Depth the free surface may keep outside lakes, in metres.</summary>
        public const float MaxSurfaceAboveBedMeters = 3f;

        /// <summary>The level the free surface may keep over <paramref name="bed" />: never more than the bound.</summary>
        public static float CappedLevel(float level, float bed) =>
            Mathf.Min(level, bed + MaxSurfaceAboveBedMeters);

        /// <summary>True when the surface drops more than the bound between two controls: a fall.</summary>
        public static bool IsFall(float upper, float lower) =>
            upper - lower > MaxSurfaceAboveBedMeters;

        /// <summary>
        ///     Samples the carved bed under every river control, records each control-to-control drop over
        ///     the bound, and exports the falls. Reads the surfaces the carve used; writes no water level.
        /// </summary>
        /// <returns>How many falls it recorded.</returns>
        public int RecordRiverFalls(LandformField field)
        {
            if (field == null || _features == null)
                return 0;
            var falls = new List<SurfaceFall>();
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || !feature.IsRiver || feature.Points == null || feature.Points.Count < 2)
                    continue;

                var points = feature.Points;
                var previousLevel = 0f;
                var hasPrevious = false;
                for (var i = 0; i < points.Count; i++)
                {
                    var point = points[i];
                    if (point == null || point.CarveSkipped || point.InOceanOverlap || point.InLakeOverlap)
                        continue;
                    var ground = SampleCenterlineGround(field, point);
                    if (float.IsNaN(ground))
                        continue;

                    var level = CappedLevel(point.SurfaceWorldY, ground);
                    if (hasPrevious && IsFall(previousLevel, level))
                        falls.Add(new SurfaceFall
                        {
                            X = point.CenterXZ.x,
                            Z = point.CenterXZ.y,
                            River = feature.SourceRiverStableId != 0UL
                                ? feature.SourceRiverStableId
                                : feature.StableId,
                            Drop = previousLevel - level,
                        });
                    previousLevel = level;
                    hasPrevious = true;
                }
            }

            WriteFalls(falls);
            return falls.Count;
        }

        private static void WriteFalls(List<SurfaceFall> falls)
        {
            var json = new StringBuilder("{\"falls\":[");
            for (var i = 0; i < falls.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                var fall = falls[i];
                json.Append("{\"x\":").Append(fall.X.ToString("0.0", CultureInfo.InvariantCulture))
                    .Append(",\"z\":").Append(fall.Z.ToString("0.0", CultureInfo.InvariantCulture))
                    .Append(",\"river\":").Append(fall.River)
                    .Append(",\"drop\":").Append(fall.Drop.ToString("0.00", CultureInfo.InvariantCulture))
                    .Append('}');
            }

            json.Append("]}");
            WorldFeatureExport.Write("p3_falls", json.ToString());
        }

        private struct SurfaceFall
        {
            public float X;
            public float Z;
            public float Drop;
            public ulong River;
        }
    }
}
