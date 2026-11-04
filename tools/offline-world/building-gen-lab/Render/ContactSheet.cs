using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Sandbox.Render;

namespace Zombera.BuildingGenLab
{
    /// <summary>One rendered building with the violations found for it, plus its config key.</summary>
    public sealed class SheetItem
    {
        public PlanView Plan;
        public List<Violation> Violations = new();
        public string ConfigKey = string.Empty;
        public List<string> FailedRules = new();
    }

    /// <summary>
    ///     Contact sheets: a failures sheet first (diverse, most-violated-rules first), then one sheet
    ///     per rule. Every tile is the plan render scaled by an integer factor to fit.
    /// </summary>
    public static class ContactSheet
    {
        public const int MaxFailureTiles = 100;
        public const int MaxRuleTiles = 48;
        private const int TileWidth = 360;
        private const int TileHeight = 300;
        private const int Columns = 5;
        private const int Gap = 8;
        private const int Margin = 12;
        private const int TitleHeight = 14;

        public static string BuildFailures(string sheetsDir, List<SheetItem> failing)
        {
            if (failing.Count == 0)
                return null;

            var ordered = PickDiverse(failing);
            var frequency = RuleFrequency(ordered);
            ordered.Sort((a, b) => CompareFailureOrder(a, b, frequency));
            string first = null;
            var page = 1;
            for (var start = 0; start < ordered.Count; start += MaxFailureTiles)
            {
                var take = Math.Min(MaxFailureTiles, ordered.Count - start);
                var slice = ordered.GetRange(start, take);
                var name = page == 1 ? "00-failures.png" : "00-failures-" + page + ".png";
                var path = Path.Combine(sheetsDir, name);
                WriteSheet(path, "FAILURES  PAGE " + page + "  " + ordered.Count + " FAILING", slice);
                first ??= path;
                page++;
            }

            return first;
        }

        public static void BuildRuleSheets(string sheetsDir, List<SheetItem> all, List<string> ruleNames)
        {
            foreach (var rule in ruleNames)
            {
                var offenders = new List<SheetItem>();
                foreach (var item in all)
                    if (item.FailedRules.Contains(rule))
                        offenders.Add(item);
                if (offenders.Count == 0)
                    continue;
                if (offenders.Count > MaxRuleTiles)
                    offenders = offenders.GetRange(0, MaxRuleTiles);
                WriteSheet(Path.Combine(sheetsDir, "rule-" + PlanRenderer.SafeLabel(rule) + ".png"),
                    "RULE " + rule + "  " + offenders.Count + " OFFENDERS", offenders);
            }
        }

        private static void WriteSheet(string path, string title, List<SheetItem> items)
        {
            var columns = Math.Min(Columns, Math.Max(1, items.Count));
            var rows = (items.Count + columns - 1) / columns;
            var width = 2 * Margin + columns * TileWidth + (columns - 1) * Gap;
            var height = TitleHeight + Margin + rows * TileHeight + Math.Max(0, rows - 1) * Gap + Margin;
            var raster = new Raster(width, height, PlanRenderer.White);
            BitmapFont.Draw(raster, Margin, 2, title, PlanRenderer.Ink, 1);

            for (var i = 0; i < items.Count; i++)
            {
                var column = i % columns;
                var row = i / columns;
                var x = Margin + column * (TileWidth + Gap);
                var y = TitleHeight + Margin + row * (TileHeight + Gap);
                var tile = Tile(items[i]);
                Blit(raster, tile, x, y);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            raster.SavePng(path);
        }

        private static Raster Tile(SheetItem item)
        {
            var small = RenderFitting(item);
            var factor = Math.Max(1, Math.Min((TileWidth - 8) / small.Width, (TileHeight - 8) / small.Height));
            var tile = new Raster(TileWidth, TileHeight, PlanRenderer.White);
            var x = (TileWidth - small.Width * factor) / 2;
            var y = (TileHeight - small.Height * factor) / 2;
            BlitScaled(tile, small, x, y, factor);
            tile.RectOutline(0, 0, TileWidth - 1, TileHeight - 1, PlanRenderer.Grey);
            return tile;
        }

        private static Raster RenderFitting(SheetItem item)
        {
            var best = PlanRenderer.Render(item.Plan, item.Violations, 24);
            const int maxWidth = TileWidth - 8;
            const int maxHeight = TileHeight - 8;
            if (best.Width <= maxWidth && best.Height <= maxHeight)
                return best;

            var factor = Math.Max(1, Math.Max((best.Width + maxWidth - 1) / maxWidth,
                (best.Height + maxHeight - 1) / maxHeight));
            return factor <= 1 ? best : Downscale(best, factor);
        }

        /// <summary>Integer nearest-neighbour downscale, sampling each block's centre so no row/column is
        /// dropped entirely (an edge sample can be the white margin and yield a blank tile).</summary>
        private static Raster Downscale(Raster source, int factor)
        {
            var width = Math.Max(1, source.Width / factor);
            var height = Math.Max(1, source.Height / factor);
            var result = new Raster(width, height, PlanRenderer.White);
            var offset = factor / 2;
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var sx = Math.Min(source.Width - 1, x * factor + offset);
                var sy = Math.Min(source.Height - 1, y * factor + offset);
                result.SetPixel(x, y, source.PixelAt(sx, sy));
            }

            return result;
        }

        private static void Blit(Raster destination, Raster source, int x, int y)
        {
            for (var sy = 0; sy < source.Height; sy++)
            for (var sx = 0; sx < source.Width; sx++)
                destination.SetPixel(x + sx, y + sy, source.PixelAt(sx, sy));
        }

        private static void BlitScaled(Raster destination, Raster source, int x, int y, int factor)
        {
            for (var sy = 0; sy < source.Height; sy++)
            for (var sx = 0; sx < source.Width; sx++)
            {
                var color = source.PixelAt(sx, sy);
                for (var dy = 0; dy < factor; dy++)
                for (var dx = 0; dx < factor; dx++)
                    destination.SetPixel(x + sx * factor + dx, y + sy * factor + dy, color);
            }
        }

        /// <summary>
        ///     Most-violated-rules first, but a config+rule pair may contribute at most 3 buildings before
        ///     the rest are considered; anything still unpicked fills the remaining slots in that order.
        /// </summary>
        private static List<SheetItem> PickDiverse(List<SheetItem> items)
        {
            var sorted = new List<SheetItem>(items);
            sorted.Sort(CompareItems);
            var picked = new List<SheetItem>(sorted.Count);
            var pickedSet = new HashSet<SheetItem>();
            var used = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var item in sorted)
            {
                if (Blocked(item, used))
                    continue;
                picked.Add(item);
                pickedSet.Add(item);
                Mark(item, used);
            }

            foreach (var item in sorted)
                if (pickedSet.Add(item))
                    picked.Add(item);
            return picked;
        }

        private static int CompareItems(SheetItem a, SheetItem b)
        {
            var byRules = b.FailedRules.Count.CompareTo(a.FailedRules.Count);
            return byRules != 0 ? byRules : string.CompareOrdinal(a.Plan.Label, b.Plan.Label);
        }

        /// <summary>
        ///     Non-generator failures first; within them the rarest failed rule leads. Buildings that fail
        ///     only generator_* rules come last.
        /// </summary>
        private static int CompareFailureOrder(SheetItem a, SheetItem b, Dictionary<string, int> frequency)
        {
            var aReal = HasRealFailure(a);
            var bReal = HasRealFailure(b);
            if (aReal != bReal)
                return aReal ? -1 : 1;
            if (aReal)
            {
                var byRarity = RarestFailure(a, frequency).CompareTo(RarestFailure(b, frequency));
                if (byRarity != 0)
                    return byRarity;
                var byRules = RealFailureCount(b).CompareTo(RealFailureCount(a));
                if (byRules != 0)
                    return byRules;
            }

            return string.CompareOrdinal(a.Plan.Label, b.Plan.Label);
        }

        private static Dictionary<string, int> RuleFrequency(List<SheetItem> items)
        {
            var frequency = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var item in items)
            foreach (var rule in item.FailedRules)
            {
                frequency.TryGetValue(rule, out var count);
                frequency[rule] = count + 1;
            }

            return frequency;
        }

        private static bool IsGeneratorRule(string rule) =>
            rule != null && rule.StartsWith("generator_", StringComparison.Ordinal);

        private static bool HasRealFailure(SheetItem item)
        {
            foreach (var rule in item.FailedRules)
                if (!IsGeneratorRule(rule))
                    return true;
            return false;
        }

        private static int RealFailureCount(SheetItem item)
        {
            var count = 0;
            foreach (var rule in item.FailedRules)
                if (!IsGeneratorRule(rule))
                    count++;
            return count;
        }

        private static int RarestFailure(SheetItem item, Dictionary<string, int> frequency)
        {
            var rarest = int.MaxValue;
            foreach (var rule in item.FailedRules)
            {
                if (IsGeneratorRule(rule))
                    continue;
                var count = frequency.TryGetValue(rule, out var found) ? found : int.MaxValue;
                if (count < rarest)
                    rarest = count;
            }

            return rarest;
        }

        private static bool Blocked(SheetItem item, Dictionary<string, int> used)
        {
            foreach (var rule in item.FailedRules)
                if (used.TryGetValue(item.ConfigKey + "|" + rule, out var count) && count >= 3)
                    return true;
            return false;
        }

        private static void Mark(SheetItem item, Dictionary<string, int> used)
        {
            foreach (var rule in item.FailedRules)
            {
                var key = item.ConfigKey + "|" + rule;
                used.TryGetValue(key, out var count);
                used[key] = count + 1;
            }
        }
    }
}
