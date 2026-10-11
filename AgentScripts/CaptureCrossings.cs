using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace AgentScripts
{
    /// <summary>
    /// Regenerates the driveway crossings and WRITES THEM OUT IN THE SAME CALL.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS IS ONE SCRIPT AND NOT TWO STEPS. CityPrefabRoadNetworkBuilder
    ///         keeps <c>_drivewayCrossings</c> as a <c>[System.NonSerialized]</c> field,
    ///         and the city bench SAVES THE SCENE at the end of its build. Anything that
    ///         reads the list from a later tool call is therefore reading a fresh domain
    ///         against a reloaded scene, where the field is empty - measured, an export
    ///         run immediately after a successful build reported <c>crossings=0</c> while
    ///         the build's own log for the same run said <c>crossings=81</c>. The meshes
    ///         survive because they are saved; the list that produced them does not.
    ///     </para>
    ///     <para>
    ///         So the generation and the dump happen together. Both calls are idempotent -
    ///         GenerateDistrictLotTerrain clears the list at its top and the build
    ///         measured <c>replaced=1</c> for the crossing re-lay, i.e. it replaced the
    ///         pavement rather than stacking a second copy.
    ///     </para>
    ///     <para>
    ///         The crossings are the right thing to persist because they ARE the driveways:
    ///         CityPrefabResidentialLotBuilder.AddDriveway emits each one from the very rect
    ///         it hands to MakeSubZone, so the file cannot disagree with the painted
    ///         driveway. An apron placed from this file is therefore on a real driveway.
    ///     </para>
    /// </remarks>
    public static class CaptureCrossings
    {
        private const string OutTsv = @"A:\Zombera\zombera_city_export\crossings.tsv";

        public static void Run()
        {
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            if (builder == null)
            {
                Debug.LogError("[CaptureCrossings] no CityPrefabRoadNetworkBuilder in the open scene");
                return;
            }

            // 1. subdivisions and the driveway rects, which is where the crossings are
            //    recorded. Depends on district lots, so those are re-made first.
            builder.GenerateDistrictLots();
            builder.GenerateDistrictLotTerrain();

            var list = builder.DrivewayCrossings;
            int n = list != null ? list.Count : -1;
            Debug.Log("[CaptureCrossings] captured crossings=" + n);

            // 2. re-lay the bands against them, so the pavement matches the file.
            if (n > 0)
                builder.GenerateSidewalkDrivewayCrossings();

            if (list == null || n <= 0)
            {
                Debug.LogWarning("[CaptureCrossings] nothing to write - crossings=" + n);
                return;
            }

            var inv = CultureInfo.InvariantCulture;
            var tsv = new StringBuilder();
            tsv.Append("index\txMin\txMax\tzMin\tzMax\tcenterX\tcenterZ\trampAlongX\twidth\tacross\n");
            float wMin = 1e9f, wMax = -1e9f;
            for (int i = 0; i < n; i++)
            {
                var c = list[i];
                var b = c.BoundsXZ;
                // Width is the driveway's opening: the span on the axis the street does
                // NOT run along. RampAlongX means the ramp tapers along X, so the street
                // runs along X and the opening is measured in Z.
                float width = c.RampAlongX ? b.height : b.width;
                if (width < wMin) wMin = width;
                if (width > wMax) wMax = width;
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
            Debug.Log("[CaptureCrossings] wrote " + OutTsv +
                      " widthMin=" + wMin.ToString("F2", inv) +
                      " widthMax=" + wMax.ToString("F2", inv));
        }
    }
}
