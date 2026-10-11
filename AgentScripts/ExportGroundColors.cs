using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

// Export the terrain's REAL surface colours over the city region.
//
// The Blender scene had no ground because terrains are not MeshRenderers, so the
// first attempt invented a flat dark green - which rendered the block interiors as
// near-black voids and made the whole neighbourhood unreadable. Guessing again
// would repeat that. The ground here is sampled from the terrain's own alphamaps
// and the actual TerrainLayer assets, so the blocks come out the colour the game
// paints them: grass, dirt, rock or asphalt as the splatmap says.
//
// Output is an OBJ of flat quad cells, one per sample, with a per-cell colour
// written to a sidecar so Blender can build a material per layer.
internal static class ExportGroundColors
{
    // Sized to the CITY's real footprint, measured off the imported scene.
    //
    // The city in Blender occupies x = [-223.5, 223.5], y = [-255.5, 223.5], with
    // z = [-0.9, 48.5] as HEIGHT - so both exports sit in Unity axes directly and
    // there is no conversion to reason about. An earlier window of x [-110, 250],
    // z [-60, 260] was taken from object centres and put the ground two thirds off
    // the city. This covers the blocks plus margin.
    private const float MinX = -240f, MaxX = 240f;
    private const float MinZ = -270f, MaxZ = 240f;
    private const int Steps = 64;

    private const string OutObj = @"A:\Zombera\zombera_city_export\ground.obj";
    private const string OutCsv = @"A:\Zombera\zombera_city_export\ground_layers.csv";
    private const string OutLayerTsv = @"A:\Zombera\zombera_city_export\terrain_layers.tsv";

    public static string Run()
    {
        var terrain = Terrain.activeTerrain;
        if (terrain == null && Terrain.activeTerrains.Length > 0)
            terrain = Terrain.activeTerrains[0];
        if (terrain == null) return "GROUND_NO_TERRAIN\n";

        var td = terrain.terrainData;
        var origin = terrain.transform.position;
        var inv = CultureInfo.InvariantCulture;

        // The layers the terrain actually uses, in alphamap channel order, with
        // the diffuse asset path each one points at. Written to a TSV so Blender
        // can build a material per layer from the SAME texture the game paints -
        // the same discipline as materials.tsv, and for the same reason: deriving
        // a filename from a layer name is a guess, and the guess was wrong once.
        var layers = td.terrainLayers;
        var layerTsv = new StringBuilder();
        layerTsv.Append("index\tname\tdiffuse\ttileX\ttileY\n");
        int layerCountActual = layers != null ? layers.Length : 0;
        for (int i = 0; i < layerCountActual; i++)
        {
            var L = layers[i];
            if (L == null) { layerTsv.Append(i).Append("\t<null>\t\t\t\n"); continue; }
            string path = L.diffuseTexture != null
                ? UnityEditor.AssetDatabase.GetAssetPath(L.diffuseTexture) : "";
            layerTsv.Append(i).Append('\t').Append(L.name).Append('\t').Append(path)
                     .Append('\t').Append(L.tileSize.x.ToString("F2", CultureInfo.InvariantCulture))
                     .Append('\t').Append(L.tileSize.y.ToString("F2", CultureInfo.InvariantCulture))
                     .Append('\n');
        }
        File.WriteAllText(OutLayerTsv, layerTsv.ToString(), new UTF8Encoding(false));

        var sb = new StringBuilder();
        sb.Append("GROUND_LAYERS=").Append(layerCountActual).Append('\n');
        for (int i = 0; i < layerCountActual; i++)
            sb.Append("  layer[").Append(i).Append("] ")
              .Append(layers[i] != null ? layers[i].name : "<null>").Append('\n');
        Debug.Log(sb.ToString());

        int n = Steps + 1;
        var verts = new Vector3[n * n];
        var layerIdx = new int[n * n];

        for (int j = 0; j < n; j++)
        {
            float z = Mathf.Lerp(MinZ, MaxZ, j / (float)Steps);
            for (int i = 0; i < n; i++)
            {
                float x = Mathf.Lerp(MinX, MaxX, i / (float)Steps);
                int k = j * n + i;

                float u = (x - origin.x) / td.size.x;
                float v = (z - origin.z) / td.size.z;
                if (u < 0f || u > 1f || v < 0f || v > 1f)
                {
                    verts[k] = new Vector3(float.NaN, 0f, 0f);
                    layerIdx[k] = -1;
                    continue;
                }

                float y = origin.y + td.GetInterpolatedHeight(u, v);
                // UNITY AXES, UNCONVERTED - the same frame the block export uses.
                //
                // Measured off the imported scene: the city's height axis came in as
                // Blender z with a span of 49 m, so neither OBJ path is applying an
                // axis conversion and both files are in Unity (x, y, z). Negating z
                // here, as an earlier version did, rotated the ground a quarter turn
                // away from the city it belongs under.
                verts[k] = new Vector3(x, y, z);

                // Alphamaps are indexed (x, y, layer) with y running along Z.
                int ax = Mathf.Clamp(Mathf.RoundToInt(u * (td.alphamapWidth - 1)), 0, td.alphamapWidth - 1);
                int ay = Mathf.Clamp(Mathf.RoundToInt(v * (td.alphamapHeight - 1)), 0, td.alphamapHeight - 1);
                var weights = td.GetAlphamaps(ax, ay, 1, 1);

                int best = 0;
                float bestW = -1f;
                int layerCount = weights.GetLength(2);
                for (int L = 0; L < layerCount; L++)
                {
                    float w = weights[0, 0, L];
                    if (w > bestW) { bestW = w; best = L; }
                }
                layerIdx[k] = best;
            }
        }

        // --- OBJ, one quad per cell -----------------------------------------
        //
        // The ground is exported as ONE mesh, not one group per layer. Splitting
        // 4000 cells into 17 objects would make the Blender outliner unusable and
        // the boundaries would show as hard material seams - whereas the terrain
        // itself blends between layers, so hard seams would be less faithful than
        // the single dominant-layer look this gives.
        //
        // UVs are in TILES OF THE LAYER'S OWN TEXTURE - the region's size divided
        // by that layer's tile size - so a 22.22 m grass tile covers 22.22 m here
        // exactly as it does in the game. That is the same metric-scale discipline
        // as the sidewalk joints: the tiling is a number in metres, not a UV guess.
        var obj = new StringBuilder();
        obj.Append("# Zombera ground, sampled from the terrain's own splatmap\n");
        for (int k = 0; k < verts.Length; k++)
        {
            var p = verts[k];
            if (float.IsNaN(p.x)) p = Vector3.zero;
            obj.Append("v ").Append(p.x.ToString("F3", inv)).Append(' ')
               .Append(p.y.ToString("F3", inv)).Append(' ')
               .Append(p.z.ToString("F3", inv)).Append('\n');
        }
        obj.Append("o Ground\n");

        float spanX = MaxX - MinX, spanZ = MaxZ - MinZ;
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                int k = j * n + i;
                float tileSize = 22.22f;
                if (layerIdx[k] >= 0 && layers != null && layerIdx[k] < layers.Length &&
                    layers[layerIdx[k]] != null && layers[layerIdx[k]].tileSize.x > 0.01f)
                    tileSize = layers[layerIdx[k]].tileSize.x;
                obj.Append("vt ").Append((i / (float)Steps * spanX / tileSize).ToString("F4", inv))
                   .Append(' ').Append((j / (float)Steps * spanZ / tileSize).ToString("F4", inv))
                   .Append('\n');
            }
        }
        for (int j = 0; j < Steps; j++)
        {
            for (int i = 0; i < Steps; i++)
            {
                int a = j * n + i, b = a + 1, c = a + n + 1, d = a + n;
                if (float.IsNaN(verts[a].x) || float.IsNaN(verts[b].x) ||
                    float.IsNaN(verts[c].x) || float.IsNaN(verts[d].x)) continue;
                obj.Append("f ")
                   .Append(a + 1).Append('/').Append(a + 1).Append(' ')
                   .Append(b + 1).Append('/').Append(b + 1).Append(' ')
                   .Append(c + 1).Append('/').Append(c + 1).Append(' ')
                   .Append(d + 1).Append('/').Append(d + 1).Append('\n');
            }
        }
        File.WriteAllText(OutObj, obj.ToString(), new UTF8Encoding(false));

        // --- per-cell dominant layer, so Blender can group by real material --
        var csv = new StringBuilder();
        csv.Append("x,z,layerIndex,layerName\n");
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                int k = j * n + i;
                if (layerIdx[k] < 0) continue;
                string nm = (layers != null && layerIdx[k] < layers.Length && layers[layerIdx[k]] != null)
                    ? layers[layerIdx[k]].name : "?";
                csv.Append(verts[k].x.ToString("F2", inv)).Append(',')
                   .Append(verts[k].z.ToString("F2", inv)).Append(',')
                   .Append(layerIdx[k]).Append(',').Append(nm).Append('\n');
            }
        }
        File.WriteAllText(OutCsv, csv.ToString(), new UTF8Encoding(false));

        return "GROUND_VERTS=" + (n * n) + "\nGROUND_CSV=" + OutCsv + "\nGROUND_PATH=" + OutObj + "\n";
    }
}
