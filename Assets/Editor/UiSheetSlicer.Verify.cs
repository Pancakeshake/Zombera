using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Tile = Zombera.Editor.CharacterCreatorUI.CharacterCreatorAtlasSlicer.Tile;

namespace Zombera.Editor
{
    /// <summary>
    ///     The verification half of a slice: what was published, and what the art's proportions mean for the
    ///     row it has to sit in.
    /// </summary>
    /// <remarks>
    ///     SPLIT OUT OF THE ENGINE AT THE 500-LINE RULE, along the seam that matters. Nothing here can change
    ///     what was published - it only describes it - so a failure in this file costs a report, never a slice.
    /// </remarks>
    public static partial class UiSheetSlicer
    {
        // ── Verification ──────────────────────────────────────────────────────

        /// <summary>
        ///     Re-reads the SAVED asset and reports every published sprite, its rect, and whether the imported texture
        ///     survived at its native size.
        /// </summary>
        /// <remarks>
        ///     Compares against the asset rather than the in-memory sheet we just assigned, because a save that
        ///     quietly discarded the sheet is exactly the failure this exists to catch.
        /// </remarks>
        private static string Verify(UiSheetSpec spec, List<NamedTile> named, int sourceWidth, int sourceHeight,
            float upperBrightness, float lowerBrightness, bool litIsUpper, out bool ok)
        {
            var builder = new StringBuilder();
            builder.AppendLine("sheet      : " + spec.SheetPath + "  " + sourceWidth + "x" + sourceHeight);
            builder.AppendLine("lit row    : " + (litIsUpper ? "upper" : "lower") + " (declared)   luminance "
                              + upperBrightness.ToString("0.0") + " upper vs " + lowerBrightness.ToString("0.0")
                              + " lower");

            var sprites = new Dictionary<string, Sprite>();
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(spec.SheetPath))
                if (asset is Sprite sprite) sprites[sprite.name] = sprite;

            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(spec.SheetPath);
            var textureIsNative = texture != null && texture.width == sourceWidth && texture.height == sourceHeight;
            builder.AppendLine("imported   : "
                               + (texture == null ? "null" : texture.width + "x" + texture.height)
                               + (textureIsNative ? "  native" : "  CRUSHED, expected "
                                   + sourceWidth + "x" + sourceHeight));
            builder.AppendLine("sub-sprites: " + sprites.Count + "  (expected " + named.Count + ")");
            builder.AppendLine();

            var missing = 0;
            var mismatched = 0;
            var minWidth = int.MaxValue;
            var maxWidth = 0;
            var minHeight = int.MaxValue;
            var maxHeight = 0;
            var totalWidth = 0;
            var totalHeight = 0;

            foreach (var entry in named)
            {
                totalWidth += entry.TileRect.W;
                totalHeight += entry.TileRect.H;
                if (entry.TileRect.W < minWidth) minWidth = entry.TileRect.W;
                if (entry.TileRect.W > maxWidth) maxWidth = entry.TileRect.W;
                if (entry.TileRect.H < minHeight) minHeight = entry.TileRect.H;
                if (entry.TileRect.H > maxHeight) maxHeight = entry.TileRect.H;

                if (!sprites.TryGetValue(entry.Name, out var sprite))
                {
                    builder.AppendLine("  MISSING   " + entry.Name);
                    missing++;
                    continue;
                }

                var rect = sprite.rect;
                var matches = Mathf.Approximately(rect.x, entry.TileRect.XTop)
                              && Mathf.Approximately(rect.y, entry.TileRect.YTop)
                              && Mathf.Approximately(rect.width, entry.TileRect.W)
                              && Mathf.Approximately(rect.height, entry.TileRect.H);

                if (!matches) mismatched++;

                builder.AppendLine(string.Format("  {0,-26} x {1,4} y {2,4} w {3,3} h {4,3}  {5}",
                    entry.Name, (int)rect.x, (int)rect.y, (int)rect.width, (int)rect.height,
                    matches ? "ok" : "RECT MISMATCH, published " + entry.TileRect.XTop + "," + entry.TileRect.YTop
                                     + " " + entry.TileRect.W + "x" + entry.TileRect.H));
            }

            builder.AppendLine();
            builder.AppendLine("tile sizes : w " + minWidth + ".." + maxWidth + "  h " + minHeight + ".." + maxHeight);
            builder.AppendLine(Proportion(spec, named.Count, totalWidth, totalHeight));
            builder.AppendLine("cropped to : " + spec.CropFolder);

            var countMatches = sprites.Count == named.Count;
            if (!countMatches)
                builder.AppendLine("FAIL: sub-sprite count " + sprites.Count + " does not match the " + named.Count
                                   + " names published. A one-element sheet collapses back to Single mode and drops "
                                   + "the whole array.");

            ok = missing == 0 && mismatched == 0 && countMatches && textureIsNative;
            builder.AppendLine("result     : " + (ok ? "OK" : "FAILED"));
            return builder.ToString().TrimEnd();
        }

        /// <summary>
        ///     Works out what the art's proportions mean for the tab row, and says so plainly.
        /// </summary>
        /// <remarks>
        ///     THE CHECK THAT WAS MISSING, and it is the whole reason this slicer exists rather than a hand-slice:
        ///     the tab row's own budget check compares eight widths against the canvas, and nothing anywhere compared
        ///     the ART's shape against the slot's. But the first version of THIS check then overcorrected and treated
        ///     1.82 as mandatory. It is not - see <see cref="SparseFill" /> - so this reports the tab size the art
        ///     implies, how much of the bar that uses, and the scale the baked lettering would render at.
        /// </remarks>
        private static string Proportion(UiSheetSpec spec, int count, int totalWidth, int totalHeight)
        {
            if (count == 0 || totalHeight == 0) return "proportion : no tiles to measure";

            var artAspect = (float)totalWidth / totalHeight;
            var artWidth = (float)totalWidth / count;

            // The tab's height is fixed by the prefab, so its width is whatever the art's aspect makes it.
            var tabWidth = spec.SlotHeight * artAspect;
            var rowUsed = tabWidth * spec.Columns.Length + spec.Chrome;

            var builder = new StringBuilder();
            builder.Append("proportion : ").Append(artAspect.ToString("0.00")).Append("  ->  each tab ")
                .Append(tabWidth.ToString("0")).Append("x").Append(spec.SlotHeight.ToString("0"))
                .Append(" at the row's height, using ").Append(rowUsed.ToString("0")).Append(" of ")
                .Append(spec.RegionWidth.ToString("0")).Append(" px of bar");

            if (rowUsed > spec.RegionWidth)
            {
                builder.AppendLine("  TOO WIDE");
                builder.Append("             Eight tabs that shape need ").Append(rowUsed.ToString("0"))
                    .Append(" px and the row has ").Append(spec.RegionWidth.ToString("0"))
                    .AppendLine(" px. The height is fixed, so the width has to come down:");
                builder.Append("             re-export toward ").Append(spec.TargetAspect.ToString("0.00"))
                    .Append(" aspect, or grow the top bar past ")
                    .Append(spec.SlotHeight.ToString("0")).Append(" px tall to take it as drawn.");
                return builder.ToString();
            }

            var fill = rowUsed / spec.RegionWidth;
            builder.Append("  (").Append((fill * 100f).ToString("0")).Append("% used)");

            if (fill >= SparseFill) return builder.Append("  ok").ToString();

            builder.AppendLine("  SMALL");
            builder.Append("             The buttons render at ").Append((tabWidth / artWidth * 100f).ToString("0"))
                .AppendLine("% of the size the art is drawn at, and the baked lettering shrinks with them.");
            builder.Append("             Fine if smaller tabs are what you want; otherwise ask for a cell nearer ")
                .Append(spec.TargetAspect.ToString("0.00")).Append(" aspect, which fills the row.");
            return builder.ToString();
        }

        /// <summary>One published sprite: the name it is bound by, and the rect it was measured at.</summary>
        private readonly struct NamedTile
        {
            public readonly string Name;
            public readonly Tile TileRect;

            public NamedTile(string name, Tile tileRect)
            {
                Name = name;
                TileRect = tileRect;
            }
        }
    }
}
