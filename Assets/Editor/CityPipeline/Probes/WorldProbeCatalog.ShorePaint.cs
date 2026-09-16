#if UNITY_EDITOR
// WorldProbeCatalog.ShorePaint.cs
// Compares the PAINTED surface layers against the terrain's actual shore band.
//
// WHY: the shore classification was re-keyed from map-edge distance to distance-from-real-ocean, but that
// claim cannot be checked from a height-shaded map - paint lives in the alphamaps, not the heightmap. This
// samples the alphamaps, buckets each sample by where it sits relative to sea level, and reports which
// layer dominates each bucket. If paint follows the terrain shore, the shore bucket is dominated by sand
// and the upland bucket is not; if they disagree, the buckets look alike and the re-key did not take.
//
// Requires a run that reaches PaintNaturalSurfaces (CoastIterationLoop.StartToPaintedSurfaces).

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string ShorePaintProbe = "shore-paint";

        private const string SurfacePaletteAssetPath =
            "Assets/02_Shared/ScriptableObjects/World/Profiles/WorldSurfacePalette.asset";

        private const string LandformProfileAssetPath =
            "Assets/02_Shared/ScriptableObjects/World/Profiles/LandformProfile.asset";

        /// <summary>Stride over each terrain's alphamap. 24x24 per terrain keeps this a few seconds.</summary>
        private const int PaintSamplesPerAxis = 24;

        private const int MaxReportedLayers = 6;

        private static EditorJobResult RunShorePaint()
        {
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
                return EditorJobResult.Failure("no active terrain; build the world first");

            var profile = AssetDatabase.LoadAssetAtPath<LandformProfile>(LandformProfileAssetPath);
            var beachTop = profile != null ? profile.OceanBeachMaxElevationMeters : 7f;

            var palette = AssetDatabase.LoadAssetAtPath<WorldSurfacePalette>(SurfacePaletteAssetPath);
            var names = BiomeCoverageProductionRun.BuildSemanticNames(palette);
            if (names == null || names.Length == 0)
                return EditorJobResult.Failure("palette has no mappings; cannot name layers");

            var counts = new Dictionary<string, int>[6];
            for (var i = 0; i < counts.Length; i++)
                counts[i] = new Dictionary<string, int>();
            var totals = new int[6];

            var shelter = BuildShelterGrid(terrains[0], out var shelterSize, out var shelterOrigin, out var shelterCell);
            for (var t = 0; t < terrains.Length; t++)
                AccumulateTerrain(terrains[t], beachTop, names, counts, totals,
                    shelter, shelterSize, shelterOrigin, shelterCell);

            var builder = new StringBuilder();
            var grand = 0;
            for (var i = 0; i < totals.Length; i++)
                grand += totals[i];
            builder.AppendLine("terrains=" + terrains.Length + " samples=" + grand +
                               " beachTopMeters=" + beachTop.ToString("F0", CultureInfo.InvariantCulture) +
                               " shelterGrid=" + shelterSize + "@" +
                               shelterCell.ToString("F0", CultureInfo.InvariantCulture) + "m");
            builder.AppendLine();
            AppendBucket(builder, "WATER     (h <= 0)", counts[0], totals[0]);
            AppendBucket(builder, "SHORE     (0 < h <= beachTop)", counts[1], totals[1]);
            AppendBucket(builder, "LOW LAND  (beachTop < h <= 30)", counts[2], totals[2]);
            AppendBucket(builder, "UPLAND    (h > 30)", counts[3], totals[3]);
            builder.AppendLine();
            AppendBucket(builder, "SHORE sheltered (shelter > 0.05)", counts[4], totals[4]);
            AppendBucket(builder, "SHORE exposed   (shelter < -0.05)", counts[5], totals[5]);
            builder.AppendLine();
            builder.AppendLine("Rows 1-4 check that sand is confined to the terrain's shore band. The last two");
            builder.AppendLine("split that band by shoreline shelter: if sand sits in coves and rock on points,");
            builder.AppendLine("SHELTERED should be sand-dominated and EXPOSED cliff-dominated.");
            builder.AppendLine("Shelter is recomputed here from this probe's own height sampling through the same");
            builder.AppendLine("BiomeOceanDistance algorithm the build uses, so it cannot drift from the runtime.");
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>
        ///     Rebuilds the shelter field from the terrain itself on a coarse regular grid, using the shared
        ///     distance/shelter algorithm, so the probe is independent of the live world service.
        /// </summary>
        private static float[] BuildShelterGrid(
            Terrain terrain, out int size, out Vector2 origin, out float cellSize)
        {
            // MUST match the runtime grid: the classifier runs on 16 m landform cells with a 4-cell blur, so a
            // coarser probe grid measures a coarser signal and under-reports the effect it is testing.
            // 750 x 750 over the 12 km map is exactly 16 m.
            const int Axis = 750;
            size = Axis;
            var bounds = terrain != null ? terrain.transform.position : Vector3.zero;
            var extent = 12000f;
            if (terrain != null && terrain.terrainData != null)
                extent = terrain.terrainData.size.x * 12f;

            origin = new Vector2(bounds.x, bounds.z);
            cellSize = extent / Axis;

            var sampler = new TerrainGridSampler(Axis * Axis + 8);
            var heights = new float[Axis * Axis];
            var mask = new bool[Axis * Axis];
            for (var z = 0; z < Axis; z++)
            {
                for (var x = 0; x < Axis; x++)
                {
                    var wx = origin.x + (x + 0.5f) * cellSize;
                    var wz = origin.y + (z + 0.5f) * cellSize;
                    var index = z * Axis + x;
                    if (!sampler.TrySampleHeight(wx, wz, out var metres))
                    {
                        heights[index] = float.PositiveInfinity;
                        continue;
                    }

                    heights[index] = metres;
                    mask[index] = metres <= 0f;
                }
            }

            var distance = BiomeOceanDistance.BuildFromMask(
                mask, Axis, Axis, cellSize, cellSize * 12f);
            return BiomeOceanDistance.BuildShelter(distance, Axis, Axis, cellSize, 4);
        }

        private static void AccumulateTerrain(
            Terrain terrain,
            float beachTop,
            string[] names,
            Dictionary<string, int>[] counts,
            int[] totals,
            float[] shelter,
            int shelterSize,
            Vector2 shelterOrigin,
            float shelterCell)
        {
            var data = terrain != null ? terrain.terrainData : null;
            if (data == null)
                return;

            var width = data.alphamapWidth;
            var height = data.alphamapHeight;
            var layers = Mathf.Min(data.alphamapLayers, names.Length);
            if (width <= 0 || height <= 0 || layers <= 0)
                return;

            var origin = terrain.transform.position;
            var size = data.size;

            for (var sy = 0; sy < PaintSamplesPerAxis; sy++)
            {
                var y = Mathf.Clamp(sy * height / PaintSamplesPerAxis, 0, height - 1);
                var row = data.GetAlphamaps(0, y, width, 1);
                for (var sx = 0; sx < PaintSamplesPerAxis; sx++)
                {
                    var x = Mathf.Clamp(sx * width / PaintSamplesPerAxis, 0, width - 1);

                    var best = 0;
                    var bestWeight = -1f;
                    for (var layer = 0; layer < layers; layer++)
                    {
                        var weight = row[0, x, layer];
                        if (weight <= bestWeight)
                            continue;
                        bestWeight = weight;
                        best = layer;
                    }

                    var worldX = origin.x + (x + 0.5f) / width * size.x;
                    var worldZ = origin.z + (y + 0.5f) / height * size.z;
                    var metres = terrain.SampleHeight(new Vector3(worldX, 0f, worldZ)) + origin.y;

                    var bucket = ResolveBucket(metres, beachTop);
                    var name = names[best];
                    counts[bucket].TryGetValue(name, out var existing);
                    counts[bucket][name] = existing + 1;
                    totals[bucket]++;

                    // Split the shore band by shoreline shelter: coves should collect sand, points rock.
                    if (bucket != 1 || shelter == null)
                        continue;

                    var gridX = Mathf.Clamp(
                        Mathf.FloorToInt((worldX - shelterOrigin.x) / shelterCell), 0, shelterSize - 1);
                    var gridZ = Mathf.Clamp(
                        Mathf.FloorToInt((worldZ - shelterOrigin.y) / shelterCell), 0, shelterSize - 1);
                    var value = shelter[gridZ * shelterSize + gridX];
                    if (value > 0.05f)
                    {
                        counts[4].TryGetValue(name, out var cove);
                        counts[4][name] = cove + 1;
                        totals[4]++;
                    }
                    else if (value < -0.05f)
                    {
                        counts[5].TryGetValue(name, out var point);
                        counts[5][name] = point + 1;
                        totals[5]++;
                    }
                }
            }
        }

        /// <summary>0 = water, 1 = shore band, 2 = low land, 3 = upland.</summary>
        private static int ResolveBucket(float metres, float beachTop)
        {
            if (metres <= 0f)
                return 0;
            if (metres <= beachTop)
                return 1;
            return metres <= 30f ? 2 : 3;
        }

        private static void AppendBucket(
            StringBuilder builder, string label, Dictionary<string, int> counts, int total)
        {
            if (total == 0)
            {
                builder.AppendLine(label + ": no samples");
                return;
            }

            var ranked = new List<KeyValuePair<string, int>>(counts);
            ranked.Sort(static (a, b) => b.Value.CompareTo(a.Value));
            builder.Append(label + " n=" + total + " top layers:");
            var shown = Mathf.Min(MaxReportedLayers, ranked.Count);
            for (var i = 0; i < shown; i++)
            {
                var share = 100f * ranked[i].Value / total;
                builder.Append("  " + ranked[i].Key + "=" +
                               share.ToString("F1", CultureInfo.InvariantCulture) + "%");
            }

            builder.AppendLine();
        }
    }
}
#endif
