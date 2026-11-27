using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed partial class CountrysidePlan
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        /// <summary>Feature JSON for the map exporter and offline gate.</summary>
        public string ToJson()
        {
            var builder = new StringBuilder(4096);
            builder.Append("{\"version\":");
            builder.Append(Version);
            builder.Append(",\"seed\":");
            builder.Append(Seed);
            builder.Append(",\"grid\":{\"width\":");
            builder.Append(Width);
            builder.Append(",\"height\":");
            builder.Append(Height);
            builder.Append(",\"cellSizeMeters\":");
            AppendNumber(builder, CellSizeMeters, "0.###");
            builder.Append(",\"originXZ\":");
            AppendPoint(builder, OriginXZ);
            builder.Append("},\"useRle\":");
            AppendUseRle(builder);
            builder.Append(",\"fields\":");
            AppendFields(builder);
            builder.Append(",\"farmsteads\":");
            AppendFarmsteads(builder);
            builder.Append(",\"houses\":");
            AppendHouses(builder);
            builder.Append(",\"boundaries\":");
            AppendBoundaries(builder);
            builder.Append(",\"tracks\":");
            AppendTracks(builder);
            builder.Append(",\"stats\":");
            AppendStats(builder);
            builder.Append('}');
            return builder.ToString();
        }

        private void AppendUseRle(StringBuilder builder)
        {
            builder.Append('[');
            if (Use == null || Use.Length == 0)
            {
                builder.Append(']');
                return;
            }

            var value = Use[0];
            var count = 0;
            var first = true;
            for (var i = 0; i < Use.Length; i++)
            {
                if (Use[i] == value)
                {
                    count++;
                    continue;
                }

                AppendRun(builder, value, count, ref first);
                value = Use[i];
                count = 1;
            }

            AppendRun(builder, value, count, ref first);
            builder.Append(']');
        }

        private static void AppendRun(StringBuilder builder, byte value, int count, ref bool first)
        {
            if (!first)
                builder.Append(',');
            first = false;
            builder.Append(value);
            builder.Append(',');
            builder.Append(count);
        }

        private void AppendFields(StringBuilder builder)
        {
            builder.Append('[');
            for (var i = 0; i < Fields.Count; i++)
            {
                var field = Fields[i];
                if (i > 0)
                    builder.Append(',');
                builder.Append("{\"id\":");
                builder.Append(field.Id);
                builder.Append(",\"farm\":");
                builder.Append(field.Farm);
                builder.Append(",\"use\":\"");
                builder.Append(UseName(field.Use));
                builder.Append("\",\"areaM2\":");
                AppendNumber(builder, field.AreaM2, "0.0");
                builder.Append(",\"centroid\":");
                AppendPoint(builder, field.Centroid);
                builder.Append('}');
            }

            builder.Append(']');
        }

        private void AppendFarmsteads(StringBuilder builder)
        {
            builder.Append('[');
            for (var i = 0; i < Farmsteads.Count; i++)
            {
                var farm = Farmsteads[i];
                if (i > 0)
                    builder.Append(',');
                builder.Append("{\"id\":");
                builder.Append(farm.Id);
                builder.Append(",\"roadId\":");
                builder.Append(farm.RoadId);
                builder.Append(",\"center\":");
                AppendPoint(builder, farm.Center);
                builder.Append(",\"yawDeg\":");
                AppendNumber(builder, farm.YawDeg, "0.0");
                builder.Append(",\"lane\":");
                AppendPoints(builder, farm.Lane);
                builder.Append(",\"buildings\":[");
                for (var b = 0; b < farm.Buildings.Count; b++)
                {
                    if (b > 0)
                        builder.Append(',');
                    var building = farm.Buildings[b];
                    builder.Append("{\"kind\":\"");
                    builder.Append(building.Kind);
                    builder.Append("\",\"corners\":");
                    AppendPoints(builder, building.Corners);
                    builder.Append('}');
                }

                builder.Append("]}");
            }

            builder.Append(']');
        }

        private void AppendHouses(StringBuilder builder)
        {
            builder.Append('[');
            for (var i = 0; i < Houses.Count; i++)
            {
                var house = Houses[i];
                if (i > 0)
                    builder.Append(',');
                builder.Append("{\"id\":");
                builder.Append(house.Id);
                builder.Append(",\"roadId\":");
                builder.Append(house.RoadId);
                builder.Append(",\"center\":");
                AppendPoint(builder, house.Center);
                builder.Append(",\"yawDeg\":");
                AppendNumber(builder, house.YawDeg, "0.0");
                builder.Append(",\"townDistanceMeters\":");
                AppendNumber(builder, house.TownDistanceMeters, "0.0");
                builder.Append(",\"corners\":");
                AppendPoints(builder, house.Corners);
                builder.Append(",\"drive\":");
                AppendPoints(builder, house.Drive);
                builder.Append('}');
            }

            builder.Append(']');
        }

        private void AppendBoundaries(StringBuilder builder)
        {
            builder.Append('[');
            for (var i = 0; i < Boundaries.Count; i++)
            {
                var edge = Boundaries[i];
                if (i > 0)
                    builder.Append(',');
                builder.Append("{\"kind\":\"");
                builder.Append(edge.Kind);
                builder.Append("\",\"a\":");
                AppendPoint(builder, edge.A);
                builder.Append(",\"b\":");
                AppendPoint(builder, edge.B);
                builder.Append('}');
            }

            builder.Append(']');
        }

        private void AppendTracks(StringBuilder builder)
        {
            builder.Append('[');
            for (var i = 0; i < Tracks.Count; i++)
            {
                var track = Tracks[i];
                if (i > 0)
                    builder.Append(',');
                builder.Append("{\"farm\":");
                builder.Append(track.Farm);
                builder.Append(",\"points\":");
                AppendPoints(builder, track.Points);
                builder.Append('}');
            }

            builder.Append(']');
        }

        private void AppendStats(StringBuilder builder)
        {
            builder.Append("{\"farmsteads\":");
            builder.Append(Stats.Farmsteads);
            builder.Append(",\"fields\":");
            builder.Append(Stats.Fields);
            builder.Append(",\"arable\":");
            builder.Append(Stats.Arable);
            builder.Append(",\"pasture\":");
            builder.Append(Stats.Pasture);
            builder.Append(",\"orchard\":");
            builder.Append(Stats.Orchard);
            builder.Append(",\"woodlot\":");
            builder.Append(Stats.Woodlot);
            builder.Append(",\"houses\":");
            builder.Append(Stats.Houses);
            builder.Append(",\"eligibleCells\":");
            builder.Append(Stats.EligibleCells);
            builder.Append(",\"farmedCells\":");
            builder.Append(Stats.FarmedCells);
            builder.Append(",\"farmedShare\":");
            AppendNumber(builder, Stats.FarmedShare, "0.000");
            builder.Append(",\"hedgerowMeters\":");
            AppendNumber(builder, Stats.HedgerowMeters, "0.0");
            builder.Append(",\"fenceMeters\":");
            AppendNumber(builder, Stats.FenceMeters, "0.0");
            builder.Append(",\"trackMeters\":");
            AppendNumber(builder, Stats.TrackMeters, "0.0");
            builder.Append('}');
        }

        private static void AppendPoints(StringBuilder builder, Vector2[] points)
        {
            builder.Append('[');
            if (points != null)
            {
                for (var i = 0; i < points.Length; i++)
                {
                    if (i > 0)
                        builder.Append(',');
                    AppendPoint(builder, points[i]);
                }
            }

            builder.Append(']');
        }

        private static void AppendPoint(StringBuilder builder, Vector2 point)
        {
            builder.Append('[');
            AppendNumber(builder, point.x, "0.0");
            builder.Append(',');
            AppendNumber(builder, point.y, "0.0");
            builder.Append(']');
        }

        private static void AppendNumber(StringBuilder builder, float value, string format)
        {
            if (Mathf.Abs(value) < 0.0001f)
                value = 0f;
            builder.Append(value.ToString(format, Invariant));
        }

        private static string UseName(CountrysideUse use)
        {
            switch (use)
            {
                case CountrysideUse.Arable:
                    return "Arable";
                case CountrysideUse.Pasture:
                    return "Pasture";
                case CountrysideUse.Orchard:
                    return "Orchard";
                case CountrysideUse.Woodlot:
                    return "Woodlot";
                default:
                    return "None";
            }
        }
    }
}
