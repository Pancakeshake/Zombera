using System.Globalization;
using System.Text;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Writes the W5 canopy grid and tree-list identity for the map and gate.</summary>
    public static class ForestDensityFieldMapExport
    {
        private const int BlockCells = 4;
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        /// <summary>Product export: canopy plus the number of terrain trees the placer committed.</summary>
        public static void Write(ForestDensityField field, int treeCount)
        {
            if (!CanWrite(field))
                return;

            var builder = BuildHeader(field);
            builder.Append("],\"metrics\":{\"trees\":");
            builder.Append(treeCount);
            builder.Append("}}");
            WorldFeatureExport.Write("w5_forest", builder.ToString());
        }

        /// <summary>Harness export: the C# scatter, its metrics, and the repeated-run hash.</summary>
        public static void Write(ForestDensityField field, ForestScatterResult first, ForestScatterResult second)
        {
            if (!CanWrite(field) || first == null)
                return;

            var repeatHash = second != null ? second.TreeHash : first.TreeHash;
            var treeHash = first.TreeHash.ToString("X16", Invariant);
            var builder = BuildHeader(field);
            builder.Append("],\"metrics\":{\"trees\":");
            builder.Append(first.Trees.Length);
            builder.Append(",\"forestCells\":");
            builder.Append(first.ForestCells);
            builder.Append(",\"plantableForestCells\":");
            builder.Append(first.PlantableForestCells);
            builder.Append(",\"grassCells\":");
            builder.Append(first.GrassCells);
            builder.Append(",\"forestCover\":");
            builder.Append(first.ForestCover.ToString("0.####", Invariant));
            builder.Append(",\"forestCoverAll\":");
            builder.Append(first.ForestCoverAll.ToString("0.####", Invariant));
            builder.Append(",\"grassCover\":");
            builder.Append(first.GrassCover.ToString("0.####", Invariant));
            builder.Append(",\"treesOnWater\":");
            builder.Append(first.TreesOnWater);
            builder.Append(",\"treesOnRoads\":");
            builder.Append(first.TreesOnRoads);
            builder.Append(",\"treesOnPads\":");
            builder.Append(first.TreesOnPads);
            builder.Append(",\"treesOnLots\":");
            builder.Append(first.TreesOnLots);
            builder.Append(",\"treeHash\":\"");
            builder.Append(treeHash);
            builder.Append("\",\"treeHashRepeat\":\"");
            builder.Append(repeatHash.ToString("X16", Invariant));
            builder.Append("\"}}");
            WorldFeatureExport.Write("w5_forest", builder.ToString());

            var trees = new StringBuilder(128);
            trees.Append("{\"count\":");
            trees.Append(first.Trees.Length);
            trees.Append(",\"hash\":\"");
            trees.Append(treeHash);
            trees.Append("\",\"repeatHash\":\"");
            trees.Append(repeatHash.ToString("X16", Invariant));
            trees.Append("\",\"deterministic\":");
            trees.Append(first.TreeHash == repeatHash ? "true" : "false");
            trees.Append('}');
            WorldFeatureExport.Write("w5_trees", trees.ToString());
            WriteTreePositions(first.Trees);
        }

        // Measure input for the vegetation study: x,z float pairs beside the feature JSON.
        private static void WriteTreePositions(ForestTreePlacement[] trees)
        {
            var directory = System.Environment.GetEnvironmentVariable("ZOMBERA_FEATURE_EXPORT_DIR");
            if (string.IsNullOrEmpty(directory))
                return;
            var values = new float[trees.Length * 2];
            for (var i = 0; i < trees.Length; i++)
            {
                values[i * 2] = trees[i].X;
                values[i * 2 + 1] = trees[i].Z;
            }

            System.IO.Directory.CreateDirectory(directory);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(directory, "w5-trees.f32"),
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(new System.ReadOnlySpan<float>(values)).ToArray());
        }

        private static bool CanWrite(ForestDensityField field) =>
            field != null && field.Canopy01 != null && WorldFeatureExport.Enabled;

        private static StringBuilder BuildHeader(ForestDensityField field)
        {
            var blockWidth = (field.Width + BlockCells - 1) / BlockCells;
            var blockHeight = (field.Height + BlockCells - 1) / BlockCells;
            var builder = new StringBuilder(blockWidth * blockHeight * 3 + 512);
            builder.Append("{\"kind\":\"w5_forest\",\"blockMeters\":");
            builder.Append((BlockCells * field.CellSizeMeters).ToString("0.##", Invariant));
            builder.Append(",\"origin\":[");
            builder.Append(field.OriginXZ.x.ToString("0.##", Invariant));
            builder.Append(',');
            builder.Append(field.OriginXZ.y.ToString("0.##", Invariant));
            builder.Append("],\"width\":");
            builder.Append(blockWidth);
            builder.Append(",\"height\":");
            builder.Append(blockHeight);
            builder.Append(",\"cover\":[");

            for (var bz = 0; bz < blockHeight; bz++)
            {
                for (var bx = 0; bx < blockWidth; bx++)
                {
                    var sum = 0f;
                    var count = 0;
                    for (var z = bz * BlockCells; z < (bz + 1) * BlockCells && z < field.Height; z++)
                    {
                        for (var x = bx * BlockCells; x < (bx + 1) * BlockCells && x < field.Width; x++)
                        {
                            sum += field.Canopy01[z * field.Width + x];
                            count++;
                        }
                    }

                    if (bx > 0 || bz > 0)
                        builder.Append(',');
                    var cover = count > 0 ? sum / count : 0f;
                    builder.Append((int)System.Math.Round(cover * 100f));
                }
            }

            return builder;
        }
    }
}
