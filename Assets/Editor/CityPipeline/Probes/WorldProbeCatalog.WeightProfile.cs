#if UNITY_EDITOR
// WorldProbeCatalog.WeightProfile.cs
// weight-profile: WHY a painted region renders as mush.
//
// A region can be painted "100% of four layers" in two completely different ways, and they need opposite
// fixes:
//
//   DECISIVE   one layer wins each texel and the winner changes between texels. The albedo changes, but
//              every texel shows ONE surface. This is a boundary, however busy, and the fix is to widen
//              the transition - softness.
//   AMBIGUOUS  no layer wins. Every texel is a near-equal mix of four albedos, so the shader averages
//              four unrelated textures and the region reads as grey noise. NO amount of edge softening
//              helps, because there is no edge: the mush is uniform. The fix is to make the weights
//              decisive, not smoother.
//
// presence=100% on four layers cannot tell these apart - it is the same number either way. The
// discriminator is the SPREAD between the top two weights: near 0 is a coin toss, large is a winner.
// This probe reports that spread, plus what each layer contributes on average.
//
// It also reports the same numbers for one reference tile so a region can be compared against a tile
// that looks right, instead of against an absolute threshold that would be invented here.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string WeightProfileProbe = "weight-profile";

        /// <summary>Alphamap texels sampled per tile. Enough for a stable share, cheap enough for many tiles.</summary>
        private const int WeightProfileStride = 4;

        /// <summary>A weight at or above this makes a layer the clear winner of its texel.</summary>
        private const float WeightProfileWinnerLevel = 0.6f;

        /// <summary>Top-two gap below this means neither layer really won the texel.</summary>
        private const float WeightProfileCoinTossGap = 0.1f;

        private static EditorJobResult RunWeightProfile(int sampleBudget)
        {
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
                return EditorJobResult.Failure("no active terrain; build the world first");

            var targets = ResolveWeightProfileTargets(terrains);
            if (targets.Count == 0)
                return EditorJobResult.Failure("no terrain with TerrainData");

            var budget = Mathf.Max(1024, sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine("=== weight profile: is the paint DECISIVE or AMBIGUOUS? ===");
            builder.AppendLine("winnerLevel=" + WeightProfileWinnerLevel.ToString("F2", CultureInfo.InvariantCulture) +
                               " coinTossGap=" + WeightProfileCoinTossGap.ToString("F2", CultureInfo.InvariantCulture) +
                               " stride=" + WeightProfileStride +
                               " budget=" + budget);
            builder.AppendLine();

            for (var i = 0; i < targets.Count; i++)
            {
                if (budget <= 0)
                {
                    builder.AppendLine("(budget exhausted after " + i + " tiles)");
                    break;
                }

                var stats = MeasureWeightProfile(targets[i], ref budget, out var error);
                if (stats.Texels == 0)
                {
                    builder.AppendLine(targets[i].name + ": unavailable (" + (error ?? "no texels") + ")");
                    continue;
                }

                AppendWeightProfile(builder, targets[i], stats);
                builder.AppendLine();
            }

            builder.AppendLine("READ: coinTossShare is the number that decides the fix. High coin-toss share means");
            builder.AppendLine("no layer owns those texels, so the shader averages unrelated albedos and the region");
            builder.AppendLine("renders as noise. That is a WEIGHT problem, and softening edges cannot touch it.");
            builder.AppendLine("Low coin-toss share with many winners means the region is decisive but busy, which is");
            builder.AppendLine("a BOUNDARY problem and does respond to softening.");
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>
        ///     The tiles to compare. The saturated mountain tile is the subject because the camera frame in
        ///     the bug report sits on it; a grass tile is the reference because that is what "looks right"
        ///     looks like here. Both are resolved by name so the comparison is stable between runs.
        /// </summary>
        private static List<Terrain> ResolveWeightProfileTargets(Terrain[] terrains)
        {
            var wanted = new[] { "Terrain_0_0", "Terrain_1_0", "Terrain_0_6", "Terrain_1_6", "Terrain_7_3" };
            var found = new List<Terrain>(wanted.Length);
            for (var w = 0; w < wanted.Length; w++)
            {
                for (var i = 0; i < terrains.Length; i++)
                {
                    if (terrains[i] != null && terrains[i].terrainData != null && terrains[i].name == wanted[w])
                    {
                        found.Add(terrains[i]);
                        break;
                    }
                }
            }

            if (found.Count > 0)
                return found;

            var fallback = new List<Terrain>(1);
            for (var i = 0; i < terrains.Length; i++)
            {
                if (terrains[i] != null && terrains[i].terrainData != null)
                {
                    fallback.Add(terrains[i]);
                    break;
                }
            }

            return fallback;
        }

        private struct WeightProfileStats
        {
            public int Texels;
            public int Layers;

            /// <summary>Share of texels where some layer reached <see cref="WeightProfileWinnerLevel" />.</summary>
            public double DecisiveShare;

            /// <summary>Share of texels where the top two weights were within the coin-toss gap.</summary>
            public double CoinTossShare;

            /// <summary>Mean gap between the top two weights. Near 0 is a coin toss.</summary>
            public double MeanTopGap;

            /// <summary>Mean number of layers holding at least 10% of the texel.</summary>
            public double MeanActiveLayers;

            public double MeanEntropy;

            /// <summary>Mean weight per layer across the tile, indexed by layer.</summary>
            public double[] MeanWeight;

            /// <summary>Share of texels in which the layer is the single largest, indexed by layer.</summary>
            public double[] WinnerShare;

            public string PresenceText;
        }

        private static WeightProfileStats MeasureWeightProfile(Terrain terrain, ref int budget, out string error)
        {
            error = null;
            var stats = new WeightProfileStats();
            var data = terrain.terrainData;
            if (data == null)
            {
                error = "no TerrainData";
                return stats;
            }

            var width = data.alphamapWidth;
            var height = data.alphamapHeight;
            var layers = data.alphamapLayers;
            if (width < 4 || height < 4 || layers < 1)
            {
                error = "alphamap too small";
                return stats;
            }

            var block = data.GetAlphamaps(0, 0, width, height);
            if (block == null)
            {
                error = "GetAlphamaps returned null";
                return stats;
            }

            var palette = UnityEditor.AssetDatabase.LoadAssetAtPath<WorldSurfacePalette>(SurfacePaletteAssetPath);
            var names = BiomeCoverageProductionRun.BuildSemanticNames(palette);

            var meanWeight = new double[layers];
            var winnerShare = new double[layers];
            var presence = new int[layers];
            double gapSum = 0d;
            double activeSum = 0d;
            double entropySum = 0d;
            var decisive = 0;
            var coinToss = 0;
            var texels = 0;

            for (var z = 0; z < height; z += WeightProfileStride)
            {
                for (var x = 0; x < width; x += WeightProfileStride)
                {
                    if (budget <= 0)
                        break;

                    budget -= layers;
                    texels++;

                    var best = 0f;
                    var second = 0f;
                    var bestLayer = 0;
                    var active = 0;
                    var entropy = 0d;
                    for (var l = 0; l < layers; l++)
                    {
                        var w = block[z, x, l];
                        meanWeight[l] += w;
                        if (w > 0.0001f)
                        {
                            entropy -= w * System.Math.Log(w);
                        }

                        if (w >= 0.1f)
                        {
                            active++;
                            presence[l]++;
                        }

                        if (w > best)
                        {
                            second = best;
                            best = w;
                            bestLayer = l;
                        }
                        else if (w > second)
                        {
                            second = w;
                        }
                    }

                    winnerShare[bestLayer]++;
                    var gap = best - second;
                    gapSum += gap;
                    activeSum += active;
                    entropySum += entropy;
                    if (best >= WeightProfileWinnerLevel) decisive++;
                    if (gap <= WeightProfileCoinTossGap) coinToss++;
                }
            }

            if (texels == 0)
            {
                error = "budget exhausted before any texel was read";
                return stats;
            }

            stats.Texels = texels;
            stats.Layers = layers;
            stats.DecisiveShare = 100d * decisive / texels;
            stats.CoinTossShare = 100d * coinToss / texels;
            stats.MeanTopGap = gapSum / texels;
            stats.MeanActiveLayers = activeSum / texels;
            stats.MeanEntropy = entropySum / texels;
            stats.MeanWeight = new double[layers];
            stats.WinnerShare = new double[layers];
            for (var l = 0; l < layers; l++)
            {
                stats.MeanWeight[l] = meanWeight[l] / texels;
                stats.WinnerShare[l] = 100d * winnerShare[l] / texels;
            }

            var presenceBuilder = new StringBuilder();
            for (var l = 0; l < layers; l++)
            {
                var share = 100d * presence[l] / texels;
                if (share < 1d) continue;
                if (presenceBuilder.Length > 0) presenceBuilder.Append(' ');
                presenceBuilder.Append(l).Append(':');
                presenceBuilder.Append(names != null && l < names.Length && !string.IsNullOrEmpty(names[l])
                    ? names[l]
                    : "layer" + l);
                presenceBuilder.Append('=').Append(share.ToString("F0", CultureInfo.InvariantCulture)).Append('%');
            }

            stats.PresenceText = presenceBuilder.Length == 0 ? "(none above 1%)" : presenceBuilder.ToString();
            return stats;
        }

        private static void AppendWeightProfile(StringBuilder builder, Terrain terrain, in WeightProfileStats stats)
        {
            builder.AppendLine(terrain.name + ": texels=" + stats.Texels +
                               " decisive(winner>=" + WeightProfileWinnerLevel.ToString("F1",
                                   CultureInfo.InvariantCulture) + ")=" +
                               stats.DecisiveShare.ToString("F1", CultureInfo.InvariantCulture) + "%" +
                               " COIN-TOSS(top2gap<=" + WeightProfileCoinTossGap.ToString("F1",
                                   CultureInfo.InvariantCulture) + ")=" +
                               stats.CoinTossShare.ToString("F1", CultureInfo.InvariantCulture) + "%");
            builder.AppendLine("  meanTopGap=" + stats.MeanTopGap.ToString("F4", CultureInfo.InvariantCulture) +
                               " meanActiveLayers(>=10%)=" +
                               stats.MeanActiveLayers.ToString("F2", CultureInfo.InvariantCulture) +
                               " meanEntropy=" + stats.MeanEntropy.ToString("F3", CultureInfo.InvariantCulture));

            var order = new List<int>(stats.Layers);
            for (var l = 0; l < stats.Layers; l++)
                if (stats.WinnerShare[l] >= 1d || stats.MeanWeight[l] >= 0.01d)
                    order.Add(l);

            // Sorted by win share, descending. Written as a comparison over a captured array rather than a
            // lambda closing over `stats`, which C# forbids for an `in` parameter (CS1628).
            var winShare = stats.WinnerShare;
            order.Sort((a, b) => winShare[b].CompareTo(winShare[a]));

            builder.AppendLine("  layer            meanWeight  winsTexels");
            for (var i = 0; i < order.Count; i++)
            {
                var l = order[i];
                builder.AppendLine("  " + l.ToString(CultureInfo.InvariantCulture).PadLeft(2) + " " +
                                   stats.MeanWeight[l].ToString("F4", CultureInfo.InvariantCulture).PadRight(12) +
                                   stats.WinnerShare[l].ToString("F1", CultureInfo.InvariantCulture) + "%");
            }

            builder.AppendLine("  presence(>=10%): " + stats.PresenceText);
        }
    }
}
#endif
