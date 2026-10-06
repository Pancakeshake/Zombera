using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>
    ///     Cuts the two squad-bar tab plates out of <c>Squadbar.png</c> and writes them as real assets.
    /// </summary>
    /// <remarks>
    ///     THIS SHEET HAS NO ALPHA TO SLICE ON, which is why it does not go through <see cref="UiSheetSlicer" />.
    ///     The other sheets are cut-outs - transparent where there is no art - so their alpha is exact and there is
    ///     nothing to tune. This one is FULLY OPAQUE with the transparency CHECKERBOARD baked in as pixels, white at
    ///     about 254 and a light grey at about 235, so a flood fill on alpha would find the whole image occupied and
    ///     return a single tile.
    ///     <para>
    ///         WHAT THE BACKDROP RELIABLY IS, THOUGH, IS BRIGHT AND COLOURLESS - which is the test used instead. It
    ///         is safe here because the plates are dark and their rims are saturated: gold on one row, green on the
    ///         other, both far from neutral. And the fill only ever spreads FROM THE BORDER, so a bright specular
    ///         highlight INSIDE a plate cannot be eaten, because it is not reachable from outside.
    ///     </para>
    ///     <para>
    ///         THE CUT IS INSET BY A COUPLE OF PIXELS, and that is not cosmetic tidiness. A tile's outermost ring is
    ///         the ANTI-ALIASED SEAM where the plate meets the checkerboard - a one-pixel blend of bright backdrop
    ///         and dark plate, neither bright enough nor colourless enough for the key to catch. Left in, it renders
    ///         as a thin pale outline around every tab. Keying harder instead would eat the plate's own edge along
    ///         with it.
    ///     </para>
    ///     <para>
    ///         ITS TWO PLATES ARE THE TWO STATES, and the sheet offers four of each - the same plate repeated across
    ///         the row, differing only in where the grunge falls. The LARGEST of each row is taken, so a plate that
    ///         the generator clipped at an edge loses to a whole one.
    ///     </para>
    /// </remarks>
    public static partial class WorldHudSquadTabArt
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/Squadbar.png";

        /// <summary>Where the two cut plates are written. Not a sheet - two ordinary sprite assets.</summary>
        public const string OutputFolder = "Assets/02_Shared/Art/UI/HUD";

        public const string InactiveName = "SquadTab";
        public const string SelectedName = "SquadTab_Selected";

        /// <summary>A pixel counts as backdrop when it is at least this bright…</summary>
        private const int MinLuminance = 190;

        /// <summary>…and at most this colourful. The checker's two greys sit at 254 and 235, both near-neutral.</summary>
        private const int MaxSaturation = 30;

        /// <summary>Rows of the sheet nearer together than this belong to the same band of plates.</summary>
        private const int RowBand = 24;

        /// <summary>How much of each tile's outer ring to drop - the anti-aliased seam against the checkerboard.</summary>
        private const int SeamInset = 2;

        /// <summary>Smallest thing worth calling a plate, so a stray mark cannot win a row.</summary>
        private const int MinTile = 24;

        private const string JobName = "hud-squad-tab-art-extract";

        private const string SheetPathInactive = OutputFolder + "/" + InactiveName + ".png";
        private const string SheetPathSelected = OutputFolder + "/" + SelectedName + ".png";

        [MenuItem("Tools/World/HUD — Extract Squad Tab Plates", priority = -496)]
        public static void ExtractFromMenu()
        {
            var report = Extract(out var ok);
            if (ok) Debug.Log("[WorldHudSquadTabArt] " + report);
            else Debug.LogError("[WorldHudSquadTabArt] " + report);
        }

        /// <summary>
        ///     MCP entry point. QUEUED, not inline: it decodes a 1.5M-pixel sheet, flood-fills it, writes two PNGs and
        ///     reimports them, which AGENTS.md section 9 keeps off the MCP request thread.
        /// </summary>
        public static string QueueExtract()
        {
            return EditorJobQueue.TryBegin(
                JobName,
                () =>
                {
                    var report = Extract(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("squad tab plate extraction failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Extract(out bool ok)
        {
            ok = false;

            if (!TryReadSheet(out var pixels, out var width, out var height, out var error)) return error;

            var outside = KeyBackdrop(pixels, width, height);
            var tiles = FindTiles(outside, width, height);
            if (!TryPickPlates(tiles, out var inactive, out var selected, out error)) return error;

            var report = new StringBuilder();
            report.AppendLine("sheet      : " + SheetPath + "  " + width + "x" + height);
            report.AppendLine("backdrop   : " + Count(outside) + " of " + outside.Length + " px keyed out");
            report.AppendLine("plates     : " + tiles.Count + " found, largest of each row taken");

            if (!TryWritePlate(pixels, outside, width, inactive, SheetPathInactive, report, out error)) return error;
            if (!TryWritePlate(pixels, outside, width, selected, SheetPathSelected, report, out error)) return error;

            AssetDatabase.Refresh();
            ConfigureImporter(SheetPathInactive);
            ConfigureImporter(SheetPathSelected);

            report.AppendLine("sprites    : " + InactiveName + " and " + SelectedName + " in " + OutputFolder);
            ok = true;
            return report.ToString().TrimEnd();
        }

        // ── Keying ────────────────────────────────────────────────────────────

        private static bool TryReadSheet(out Color32[] pixels, out int width, out int height, out string error)
        {
            pixels = null;
            width = 0;
            height = 0;
            error = null;

            var full = Path.GetFullPath(SheetPath);
            if (!File.Exists(full))
            {
                error = "no sheet at " + full + " - put the art there, or fix WorldHudSquadTabArt.";
                return false;
            }

            var texture = new Texture2D(2, 2);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(full)))
                {
                    error = "could not decode " + full;
                    return false;
                }

                width = texture.width;
                height = texture.height;
                pixels = texture.GetPixels32();
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            return true;
        }

        /// <summary>Marks the backdrop that can be reached from the image's border.</summary>
        private static bool[] KeyBackdrop(Color32[] pixels, int width, int height)
        {
            var backdrop = new bool[pixels.Length];
            for (var i = 0; i < pixels.Length; i++)
            {
                var c = pixels[i];
                var high = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                var low = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                var luminance = (c.r * 299 + c.g * 587 + c.b * 114) / 1000;
                backdrop[i] = luminance >= MinLuminance && high - low <= MaxSaturation;
            }

            var outside = new bool[pixels.Length];
            var stack = new Stack<int>();

            for (var x = 0; x < width; x++)
            {
                Seed(stack, outside, backdrop, x);
                Seed(stack, outside, backdrop, (height - 1) * width + x);
            }

            for (var y = 0; y < height; y++)
            {
                Seed(stack, outside, backdrop, y * width);
                Seed(stack, outside, backdrop, y * width + width - 1);
            }

            while (stack.Count > 0)
            {
                var i = stack.Pop();
                var x = i % width;
                var y = i / width;

                if (x > 0) Seed(stack, outside, backdrop, i - 1);
                if (x < width - 1) Seed(stack, outside, backdrop, i + 1);
                if (y > 0) Seed(stack, outside, backdrop, i - width);
                if (y < height - 1) Seed(stack, outside, backdrop, i + width);
            }

            return outside;
        }

        private static void Seed(Stack<int> stack, bool[] outside, bool[] backdrop, int i)
        {
            if (outside[i] || !backdrop[i]) return;

            outside[i] = true;
            stack.Push(i);
        }

        private static int Count(bool[] flags)
        {
            var total = 0;
            foreach (var flag in flags)
                if (flag) total++;

            return total;
        }

        // ── Finding ───────────────────────────────────────────────────────────

        /// <summary>Connected runs of everything the key did NOT take, tightened and inset past the seam.</summary>
        private static List<Tile> FindTiles(bool[] outside, int width, int height)
        {
            var seen = new bool[outside.Length];
            var tiles = new List<Tile>();
            var stack = new Stack<int>();

            for (var start = 0; start < outside.Length; start++)
            {
                if (outside[start] || seen[start]) continue;

                int minX = width, maxX = -1, minY = height, maxY = -1;
                stack.Push(start);
                seen[start] = true;

                while (stack.Count > 0)
                {
                    var i = stack.Pop();
                    var x = i % width;
                    var y = i / width;

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;

                    for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;

                        var nx = x + dx;
                        var ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;

                        var ni = ny * width + nx;
                        if (outside[ni] || seen[ni]) continue;

                        seen[ni] = true;
                        stack.Push(ni);
                    }
                }

                var w = maxX - minX + 1 - SeamInset * 2;
                var h = maxY - minY + 1 - SeamInset * 2;
                if (w < MinTile || h < MinTile) continue;

                tiles.Add(new Tile { X = minX + SeamInset, Y = minY + SeamInset, W = w, H = h });
            }

            return tiles;
        }

        /// <summary>
        ///     Takes the largest plate from each of the sheet's two rows.
        /// </summary>
        /// <remarks>
        ///     THE ROW WITH THE LARGER Y IS THE UNLIT ONE. These rects are in Unity's own sprite coordinates - origin
        ///     bottom-left - so the row that looks like the TOP one in an image viewer carries the LARGER y, and it
        ///     is the gold plate. Reading the rows the other way round would silently swap the two states, which
        ///     looks entirely plausible in the prefab and wrong the moment a squad is selected.
        /// </remarks>
        private static bool TryPickPlates(List<Tile> tiles, out Tile inactive, out Tile selected, out string error)
        {
            inactive = null;
            selected = null;
            error = null;

            if (tiles.Count < 2)
            {
                error = "found " + tiles.Count + " plate(s) on " + SheetPath + "; the sheet needs two rows of them.";
                return false;
            }

            var bands = new List<int>();
            foreach (var tile in tiles)
            {
                var known = false;
                foreach (var band in bands)
                    if (Mathf.Abs(band - tile.Y) < RowBand) known = true;

                if (!known) bands.Add(tile.Y);
            }

            if (bands.Count != 2)
            {
                error = "expected the plates to fall into two rows and found " + bands.Count
                        + "; the sheet layout has changed.";
                return false;
            }

            bands.Sort();

            foreach (var tile in tiles)
                if (Mathf.Abs(tile.Y - bands[1]) < RowBand && (inactive == null || Area(tile) > Area(inactive)))
                    inactive = tile;

            foreach (var tile in tiles)
                if (Mathf.Abs(tile.Y - bands[0]) < RowBand && (selected == null || Area(tile) > Area(selected)))
                    selected = tile;

            if (inactive != null && selected != null) return true;

            error = "a row produced no plate at all.";
            return false;
        }

        private static int Area(Tile tile)
        {
            return tile.W * tile.H;
        }

        // ── Writing ───────────────────────────────────────────────────────────

        private static bool TryWritePlate(Color32[] pixels, bool[] outside, int sheetWidth, Tile tile, string path,
            StringBuilder report, out string error)
        {
            error = null;

            Directory.CreateDirectory(OutputFolder);

            var cropped = new Color32[tile.W * tile.H];
            for (var y = 0; y < tile.H; y++)
            {
                var source = (tile.Y + y) * sheetWidth + tile.X;
                var destination = y * tile.W;
                for (var x = 0; x < tile.W; x++)
                {
                    var pixel = pixels[source + x];
                    // THE KEY BECOMES REAL ALPHA HERE, which is the whole point of the exercise: the sheet had
                    // none, so without this the checkerboard would ship as part of the plate.
                    if (outside[source + x]) pixel.a = 0;
                    cropped[destination + x] = pixel;
                }
            }

            var texture = new Texture2D(tile.W, tile.H, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(cropped);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            report.AppendLine("  " + Path.GetFileName(path) + "  " + tile.W + "x" + tile.H
                              + "  aspect " + ((float)tile.W / tile.H).ToString("0.00"));
            return true;
        }

        /// <summary>Writes the sprite import settings the two plates need.</summary>
        /// <remarks>
        ///     MIPMAPS ON, unlike every other sheet here, and the reason is arithmetic rather than taste: the plates
        ///     come out around 528x263 and render about 76x38, a SEVENFOLD reduction. With mipmaps off that is
        ///     bilinear sampling of four texels per output pixel, which aliases badly on grunge. The button sheets
        ///     run at roughly 1.4x and do not need them.
        /// </remarks>
        private static void ConfigureImporter(string path)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer))
            {
                Debug.LogWarning("[WorldHudSquadTabArt] no TextureImporter for " + path);
                return;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.maxTextureSize = 2048;
            importer.SaveAndReimport();
        }

        /// <summary>The two plates, for callers that bind them.</summary>
        public static Sprite Inactive()
        {
            return AssetDatabase.LoadAssetAtPath<Sprite>(SheetPathInactive);
        }

        public static Sprite Selected()
        {
            return AssetDatabase.LoadAssetAtPath<Sprite>(SheetPathSelected);
        }

        /// <summary>One plate's rect, in the sheet's own bottom-up coordinates.</summary>
        private sealed class Tile
        {
            public int X;
            public int Y;
            public int W;
            public int H;
        }
    }
}
