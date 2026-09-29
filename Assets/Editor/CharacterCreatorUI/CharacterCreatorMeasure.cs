using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Measures the reference art by colour, and writes the figures to a file.
    /// </summary>
    /// <remarks>
    ///     WHY MEASURE INSTEAD OF LOOK. Reading a position off a downscaled preview is only accurate to a few
    ///     percent, and a few percent at this size is 20-40 design units - which is exactly the error this layout
    ///     is trying to remove. The art has a known palette (gold #D6A651, near-black panels), so the edges of the
    ///     major blocks can be found by scanning rows and columns for where those colours start and stop.
    ///     <para>
    ///         The result goes to a FILE, not the console, so the numbers can be read without a round trip through
    ///         the editor log. All figures are in ART PIXELS; <see cref="CharacterCreatorUiMetrics" /> converts them.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorMeasure
    {
        private const string ArtPath = CharacterCreatorAtlas.ReferenceImagePath;

        private const string OutputPath = "artifacts/character-creator/measurements.txt";

        private static Sprite LoadArt()
        {
            return AssetDatabase.LoadAssetAtPath<Sprite>(ArtPath);
        }

        /// <summary>
        ///     Reads the art's pixels from the file on disk.
        /// </summary>
        /// <remarks>
        ///     NOT through the imported Texture2D. The reference PNG is imported without Read/Write enabled, so
        ///     <c>GetPixels32</c> throws on it - and turning Read/Write on would change the import settings of a file
        ///     the UI references, for a one-off measurement. Decoding the file directly costs one byte array and
        ///     touches nothing.
        /// </remarks>
        private static Texture2D LoadPixels(out bool owned)
        {
            owned = false;

            var path = Path.GetFullPath(ArtPath);
            if (!File.Exists(path)) return null;

            var tex = new Texture2D(2, 2);
            if (!tex.LoadImage(File.ReadAllBytes(path)))
            {
                Object.DestroyImmediate(tex);
                return null;
            }

            owned = true;
            return tex;
        }

        [MenuItem("Tools/Character Creator/Measure Reference Art")]
        public static void Run()
        {
            var tex = LoadPixels(out var owned);
            if (tex == null)
            {
                Debug.LogWarning("[CharacterCreatorMeasure] could not read " + ArtPath);
                return;
            }

            try
            {
                var w = tex.width;
                var h = tex.height;
                var px = tex.GetPixels32();

                var sb = new StringBuilder();
                sb.AppendLine("reference art: " + w + "x" + h);
                sb.AppendLine();

                // The control panel is the largest near-neutral dark region on the right. Its plate is darker and
                // flatter than the sunset behind it, so a brightness threshold isolates it reliably.
                sb.AppendLine("--- dark panel bounds (right half) ---");
                AppendDarkBounds(px, w, h, sb);

                sb.AppendLine();
                sb.AppendLine("--- gold pixels (saturated warm) ---");
                AppendGoldRows(px, w, h, sb);

                sb.AppendLine();
                sb.AppendLine("--- row scans: dark-run extents at sample rows ---");
                for (var y = 100; y < h - 60; y += 20)
                    sb.AppendLine("  y=" + y + "  dark run right half: x " + DarkRun(px, w, y, w / 2, w));

                sb.AppendLine();
                sb.AppendLine("--- column scans: dark-run extents at sample columns ---");
                for (var x = w / 2; x < w - 10; x += 40)
                    sb.AppendLine("  x=" + x + "  dark run: y " + DarkRunVertical(px, w, h, x));

                var dir = Path.GetDirectoryName(OutputPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(OutputPath, sb.ToString());
                Debug.Log("[CharacterCreatorMeasure] Wrote " + OutputPath);
            }
            finally
            {
                if (owned && tex != null) Object.DestroyImmediate(tex);
            }
        }

        /// <summary>Luminance below this counts as "the dark UI plate" rather than the art behind it.</summary>
        private const int DarkCutoff = 46;

        private static bool IsDark(Color32 c)
        {
            return c.r + c.g + c.b < DarkCutoff * 3;
        }

        private static void AppendDarkBounds(Color32[] px, int w, int h, StringBuilder sb)
        {
            var minX = w;
            var maxX = -1;
            var minY = h;
            var maxY = -1;
            var count = 0;

            // Scanned generously and then trimmed by density, because the art is full of dark debris and shadow.
            var columnHits = new int[w];
            var rowHits = new int[h];

            for (var y = 0; y < h; y++)
            for (var x = w / 2; x < w; x++)
            {
                if (!IsDark(px[y * w + x])) continue;

                columnHits[x]++;
                rowHits[y]++;
                count++;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }

            sb.AppendLine("  raw extents: x " + minX + ".." + maxX + ", y " + minY + ".." + maxY + ", hits " + count);
            AppendDenseRuns("  columns with >=120 dark px", columnHits, 120, sb);
            AppendDenseRuns("  rows    with >=200 dark px", rowHits, 200, sb);
        }

        private static void AppendDenseRuns(string label, int[] hits, int threshold, StringBuilder sb)
        {
            var runs = new List<string>();
            var start = -1;

            for (var i = 0; i < hits.Length; i++)
            {
                if (hits[i] >= threshold)
                {
                    if (start < 0) start = i;
                    continue;
                }

                if (start >= 0)
                {
                    runs.Add(start + ".." + (i - 1));
                    start = -1;
                }
            }

            if (start >= 0) runs.Add(start + ".." + (hits.Length - 1));
            sb.AppendLine(label + ": " + string.Join(", ", runs));
        }

        private static void AppendGoldRows(Color32[] px, int w, int h, StringBuilder sb)
        {
            // The palette gold is #D6A651: red high, green mid, blue low, and strongly ordered.
            var first = -1;
            var last = -1;
            var total = 0;

            for (var y = 0; y < h; y++)
            {
                var rowGold = 0;
                for (var x = 0; x < w; x++)
                {
                    var c = px[y * w + x];
                    if (c.r > 150 && c.g > 100 && c.g < 200 && c.b < 130 && c.r > c.g && c.g > c.b) rowGold++;
                }

                if (rowGold < 12) continue;
                total += rowGold;
                if (first < 0) first = y;
                last = y;
            }

            sb.AppendLine("  rows containing significant gold: y " + first + ".." + last + ", pixels " + total);

            // The tab strip is the topmost dense gold band; finding its row range locates the panel's top edge.
            var bands = new List<string>();
            var start = -1;
            for (var y = 0; y < h; y++)
            {
                var rowGold = 0;
                for (var x = 0; x < w; x++)
                {
                    var c = px[y * w + x];
                    if (c.r > 150 && c.g > 100 && c.g < 200 && c.b < 130 && c.r > c.g && c.g > c.b) rowGold++;
                }

                if (rowGold >= 12)
                {
                    if (start < 0) start = y;
                    continue;
                }

                if (start >= 0)
                {
                    bands.Add(start + ".." + (y - 1));
                    start = -1;
                }
            }

            if (start >= 0) bands.Add(start + ".." + (h - 1));
            sb.AppendLine("  gold bands: " + string.Join(", ", bands));
        }

        private static string DarkRun(Color32[] px, int w, int y, int fromX, int toX)
        {
            var start = -1;
            var best = -1;
            var bestLen = 0;
            var cur = -1;
            var curLen = 0;

            for (var x = fromX; x < toX; x++)
            {
                if (IsDark(px[y * w + x]))
                {
                    if (cur < 0) cur = x;
                    curLen++;
                    if (curLen <= bestLen) continue;

                    best = cur;
                    bestLen = curLen;
                    continue;
                }

                cur = -1;
                curLen = 0;
            }

            start = best;
            return start < 0 ? "none" : start + ".." + (start + bestLen - 1) + " (" + bestLen + ")";
        }

        private static string DarkRunVertical(Color32[] px, int w, int h, int x)
        {
            var best = -1;
            var bestLen = 0;
            var cur = -1;
            var curLen = 0;

            for (var y = 0; y < h; y++)
            {
                if (IsDark(px[y * w + x]))
                {
                    if (cur < 0) cur = y;
                    curLen++;
                    if (curLen <= bestLen) continue;

                    best = cur;
                    bestLen = curLen;
                    continue;
                }

                cur = -1;
                curLen = 0;
            }

            return best < 0 ? "none" : best + ".." + (best + bestLen - 1) + " (" + bestLen + ")";
        }
    }
}
