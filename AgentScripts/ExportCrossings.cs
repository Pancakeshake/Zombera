using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.World.City;

// Export the REAL driveway crossings, so a driveway can be looked at rather than
// imagined.
//
// The crossings are read off the builder that owns them rather than re-derived from
// lot rects: CityPrefabRoadNetworkBuilder keeps the exact list it hands to the
// sidewalk mesher, and a second derivation would be free to disagree with the
// pavement the game actually lays.
internal static class ExportCrossings
{
    private const string OutTsv = @"A:\Zombera\zombera_city_export\crossings.tsv";

    public static string Run()
    {
        var sb = new StringBuilder();
        var builder = Object.FindFirstObjectByType<Zombera.World.Roads.CityPrefabRoadNetworkBuilder>();
        if (builder == null) return "CROSSINGS_NO_BUILDER\n";

        var list = builder.DrivewayCrossings;
        if (list == null) return "CROSSINGS_NULL\n";
        sb.Append("CROSSINGS=").Append(list.Count).Append('\n');

        var inv = CultureInfo.InvariantCulture;
        var tsv = new StringBuilder();
        tsv.Append("index\txMin\txMax\tzMin\tzMax\tcenterX\tcenterZ\trampAlongX\twidth\tacross\n");
        for (int i = 0; i < list.Count; i++)
        {
            var c = list[i];
            var b = c.BoundsXZ;
            // "across" is the axis the street runs along; "width" is the driveway's
            // opening, which is the span on the other axis.
            float width = c.RampAlongX ? b.width : b.height;
            tsv.Append(i).Append('\t')
               .Append(b.xMin.ToString("F2", inv)).Append('\t')
               .Append(b.xMax.ToString("F2", inv)).Append('\t')
               .Append(b.yMin.ToString("F2", inv)).Append('\t')
               .Append(b.yMax.ToString("F2", inv)).Append('\t')
               .Append(b.center.x.ToString("F2", inv)).Append('\t')
               .Append(b.center.y.ToString("F2", inv)).Append('\t')
               .Append(c.RampAlongX ? "1" : "0").Append('\t')
               .Append(width.ToString("F2", inv)).Append('\t')
               .Append(c.RampAlongX ? "z" : "x").Append('\n');
        }
        Directory.CreateDirectory(Path.GetDirectoryName(OutTsv));
        File.WriteAllText(OutTsv, tsv.ToString(), new UTF8Encoding(false));
        sb.Append("CROSSINGS_PATH=").Append(OutTsv).Append('\n');

        // The widths actually present, which is what an apron has to be sized to.
        var widths = new List<float>();
        float min = 1e9f, max = -1e9f;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i].BoundsXZ;
            float w = list[i].RampAlongX ? b.width : b.height;
            widths.Add(w);
            if (w < min) min = w;
            if (w > max) max = w;
        }
        widths.Sort();
        if (widths.Count > 0)
        {
            sb.Append("WIDTH_MIN=").Append(min.ToString("F2", inv)).Append('\n');
            sb.Append("WIDTH_P50=").Append(widths[widths.Count / 2].ToString("F2", inv)).Append('\n');
            sb.Append("WIDTH_MAX=").Append(max.ToString("F2", inv)).Append('\n');
        }
        return sb.ToString();
    }
}
