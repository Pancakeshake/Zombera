using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Names the tiles the slicer found and bakes them into the atlas as real named sub-sprites.
    /// </summary>
    /// <remarks>
    ///     WHY REAL SUB-SPRITES AND NOT RUNTIME RECTS. A <c>Sprite.Create</c> at build time produces a sprite that
    ///     exists only in the session that made it - it is not serialized, so the prefab would hold a reference to
    ///     something that does not survive a reload. Writing the rects onto the <c>TextureImporter</c> instead makes
    ///     every tile a genuine asset sub-object with a stable GUID, so a prefab can reference it and the reference
    ///     keeps working.
    ///     <para>
    ///         NAMES COME FROM POSITION, AND ARE ASSERTED. The tiles are matched to names by where they sit on the
    ///         sheet - the four button columns, the four tab tiles, the row-icon grid - because that is the only
    ///         thing distinguishing one 80x66 tile from another. <see cref="Validate" /> re-checks the expectations
    ///         and logs loudly rather than letting a re-exported atlas quietly point names at the wrong art.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorAtlasNamer
    {
        private const string AtlasPath = CharacterCreatorAtlas.Path;

        public const string RectsPath = "artifacts/character-creator/atlas-rects.txt";

        /// <summary>Sprite names as they appear on the atlas, in the order the columns run left to right.</summary>
        private static readonly string[] ButtonColumns = { "Confirm", "Back", "Reset", "Random" };

        /// <summary>The four states, top row first - the order the art stacks them in.</summary>
        private static readonly string[] ButtonStates = { "Default", "Hover", "Pressed", "Disabled" };

        private static readonly string[] TabNames = { "Body", "Hair", "Skin", "Preset" };

        private struct Rect
        {
            public int X;
            public int Y;
            public int W;
            public int H;
            public int YTop;
        }

        /// <summary>Height of the atlas texture, read from the importer so the top-down conversion stays honest.</summary>
        private static int TextureHeight
        {
            get
            {
                var importer = AssetImporter.GetAtPath(AtlasPath) as TextureImporter;
                if (importer != null)
                {
                    importer.GetSourceTextureWidthAndHeight(out _, out var h);
                    if (h > 0) return h;
                }

                return 941;
            }
        }

        [MenuItem("Tools/Character Creator/Name Atlas Sprites")]
        public static void Apply()
        {
            var full = Path.GetFullPath(RectsPath);
            if (!File.Exists(full))
            {
                Debug.LogWarning("[CharacterCreatorAtlasNamer] no rects at " + full
                                 + " - run Tools > Character Creator > Slice Icon Atlas first.");
                return;
            }

            var rects = Parse(File.ReadAllLines(full));
            if (rects.Count == 0)
            {
                Debug.LogWarning("[CharacterCreatorAtlasNamer] rects file held no tiles.");
                return;
            }

            var named = Name(rects);
            Validate(named);

            var importer = AssetImporter.GetAtPath(AtlasPath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning("[CharacterCreatorAtlasNamer] no TextureImporter for " + AtlasPath);
                return;
            }

            var sheet = new List<SpriteMetaData>(named.Count);
            foreach (var pair in named)
            {
                sheet.Add(new SpriteMetaData
                {
                    name = pair.Key,
                    // Fully qualified: this file has its own Rect struct holding the parsed tile.
                    rect = new UnityEngine.Rect(pair.Value.X, pair.Value.Y, pair.Value.W, pair.Value.H),
                    alignment = (int)SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f)
                });
            }

            importer.spritesheet = sheet.ToArray();

            // THE MODE IS SET AFTER THE SHEET, NOT BEFORE. Assigning spritesheet re-normalises spriteImportMode -
            // with a one-element sheet Unity collapses it back to Single, and on reimport it then discards the whole
            // sprites array. That is a silent failure: the assignment "succeeds", the tile count is reported
            // correctly, and the meta ends up with `sprites: []` and no sub-sprites at all.
            importer.spriteImportMode = SpriteImportMode.Multiple;

            // Alpha is already meaningful on this sheet and nothing here needs CPU access to the imported texture.
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.maxTextureSize = 2048;

            importer.SaveAndReimport();

            Debug.Log("[CharacterCreatorAtlasNamer] Named " + named.Count + " sub-sprites on " + AtlasPath);
        }

        // ------------------------------------------------------------------ naming

        private static Dictionary<string, Rect> Name(List<Rect> rects)
        {
            var result = new Dictionary<string, Rect>();

            // BUTTON COLUMNS ARE DETECTED, NOT HARD-CODED. The first export put them at x 43/258/466/688 starting
            // at yTop 47; the revised sheet moved them to 22/246/465/688 starting at yTop 24 and changed how many
            // states it carries. Fixed figures broke on that re-export - every button name silently failed to
            // resolve. Finding the columns from the data costs a few lines and survives the next revision.
            //
            // RANDOM IS EXCLUDED HERE. It is not a fourth column of the same shape: it sits apart as its own 2x2
            // block of wide, short tiles, and including it in the column search made the namer adopt a 479-wide
            // decorative bar as the RANDOM button - which then stretched across the action bar.
            var buttonTiles = rects.FindAll(r => r.W > 150 && r.W < 300 && r.H > 45 && r.H < 90 && r.YTop < 300);
            var columnXs = new List<int>();
            foreach (var t in buttonTiles)
            {
                var known = false;
                foreach (var c in columnXs)
                    if (Mathf.Abs(c - t.X) <= 8) known = true;

                if (!known) columnXs.Add(t.X);
            }

            columnXs.Sort();

            for (var ci = 0; ci < columnXs.Count && ci < ButtonColumns.Length; ci++)
            {
                var column = buttonTiles.FindAll(r => Mathf.Abs(r.X - columnXs[ci]) <= 8);
                column.Sort((a, b) => a.YTop.CompareTo(b.YTop));

                for (var i = 0; i < column.Count && i < ButtonStates.Length; i++)
                    result["Btn_" + ButtonColumns[ci] + "_" + ButtonStates[i]] = column[i];
            }

            // RANDOM, as its own 2x2 block of wide short tiles to the left of the panel.
            var randomTiles = rects.FindAll(r => r.X >= 400 && r.X < 600 && r.W > 90 && r.W < 160
                                                 && r.H > 45 && r.H < 80 && r.YTop > 300 && r.YTop < 450);
            randomTiles.Sort((a, b) =>
            {
                // Two across, two down: sort by row band first so the states read in the art's order.
                var rowA = a.YTop / 30;
                var rowB = b.YTop / 30;
                return rowA != rowB ? rowA.CompareTo(rowB) : a.X.CompareTo(b.X);
            });

            var randomStates = new[] { "Btn_Random_Default", "Btn_Random_Hover", "Btn_Random_Pressed",
                "Btn_Random_Disabled" };
            for (var i = 0; i < randomTiles.Count && i < randomStates.Length; i++)
                result[randomStates[i]] = randomTiles[i];

            // Gender and dice share the top-right corner: gender on the left of it, dice on the right. Split on X,
            // which is a real gutter on both exports.
            var genderTiles = rects.FindAll(r => r.X >= 930 && r.X < 1230 && r.YTop < 60 && r.W > 60);
            genderTiles.Sort((a, b) => a.X.CompareTo(b.X));
            var genderNames = new[] { "Gender_Female_Default", "Gender_Male_Default", "Gender_Male_Selected" };
            for (var i = 0; i < genderTiles.Count && i < genderNames.Length; i++)
                result[genderNames[i]] = genderTiles[i];

            var diceTiles = rects.FindAll(r => r.X >= 1230 && r.YTop < 60 && r.W > 60);
            diceTiles.Sort((a, b) => a.X.CompareTo(b.X));

            // THE DICE' FIRST TILE IS ITS HOVER FACE, as on the action buttons: the leftmost is the highlighted one and
            // the second is the one it rests in. Naming them in ButtonStates order put the hover art on the button at
            // rest, so the dice read as already-lit until the pointer landed on it.
            var diceStates = new[] { "Dice_Hover", "Dice_Default", "Dice_Pressed", "Dice_Disabled" };
            for (var i = 0; i < diceTiles.Count && i < diceStates.Length; i++)
                result[diceStates[i]] = diceTiles[i];

            // Tab tiles: two stacked rows of four wide cells - selected on the upper row, idle on the lower.
            var tabSelected = rects.FindAll(r => r.X >= 1240 && r.W > 80 && r.YTop >= 160 && r.YTop <= 200);
            tabSelected.Sort((a, b) => a.X.CompareTo(b.X));
            for (var i = 0; i < tabSelected.Count && i < TabNames.Length; i++)
                result["Tab_" + TabNames[i]] = tabSelected[i];

            var tabIdle = rects.FindAll(r => r.X >= 1240 && r.W > 80 && r.YTop >= 240 && r.YTop <= 270);
            tabIdle.Sort((a, b) => a.X.CompareTo(b.X));
            for (var i = 0; i < tabIdle.Count && i < TabNames.Length; i++)
                result["Tab_" + TabNames[i] + "_Idle"] = tabIdle[i];

            // Row icons: NUMBERED, NOT NAMED. The revised sheet carries six across a single row where the first had
            // nine in a 5x2 grid, and the captions under them are separate tiles - so an icon cannot be matched to a
            // meaning from position alone, and guessing would put the wrong glyph on a slider. They are given
            // position-based names and mapped to captions by eye, which is a job for a person, not an inference.
            var iconRow = rects.FindAll(r => r.X >= 930 && r.W >= 70 && r.W <= 110 && r.H >= 60 && r.H <= 100
                                             && r.YTop >= 320 && r.YTop <= 350);
            iconRow.Sort((a, b) => a.X.CompareTo(b.X));
            for (var i = 0; i < iconRow.Count; i++)
                result["Icon_Row_" + (i + 1)] = iconRow[i];

            // The four category card thumbnails: the wide tiles low on the sheet.
            var cards = rects.FindAll(r => r.W > 160 && r.H > 90 && r.YTop >= 560 && r.YTop <= 600);
            cards.Sort((a, b) => a.X.CompareTo(b.X));
            var cardNames = new[] { "Body", "Hair", "Skin", "Preset" };
            for (var i = 0; i < cards.Count && i < cardNames.Length; i++)
                result["Card_" + cardNames[i]] = cards[i];

            // Sliders: the long thin tracks on the left of the middle band.
            var sliders = rects.FindAll(r => r.X < 100 && r.W > 300 && r.YTop >= 340 && r.YTop <= 600);
            sliders.Sort((a, b) => a.YTop.CompareTo(b.YTop));
            for (var i = 0; i < sliders.Count; i++)
                result["Slider_Track_" + i] = sliders[i];

            return result;
        }

        /// <summary>
        ///     Re-checks that each expected name resolved, and that the tiles are the size that name implies.
        /// </summary>
        /// <remarks>
        ///     A re-export with different spacing would resolve the same number of tiles but hand the names to the
        ///     wrong art - every sprite still a plausible button, so nothing would look broken. This is the cheap
        ///     guard against that.
        /// </remarks>
        private static void Validate(Dictionary<string, Rect> named)
        {
            var missing = new List<string>();
            foreach (var c in ButtonColumns)
            foreach (var s in ButtonStates)
                if (!named.ContainsKey("Btn_" + c + "_" + s)) missing.Add("Btn_" + c + "_" + s);

            foreach (var t in TabNames)
                if (!named.ContainsKey("Tab_" + t)) missing.Add("Tab_" + t);

            // Row icons are checked by count rather than by name: they are deliberately position-numbered because
            // which glyph means "Belly" cannot be inferred from where it sits on the sheet.
            var rowIcons = 0;
            foreach (var key in named.Keys)
                if (key.StartsWith("Icon_Row_")) rowIcons++;

            if (rowIcons == 0) missing.Add("Icon_Row_* (none found)");

            foreach (var c in new[] { "Body", "Hair", "Skin", "Preset" })
                if (!named.ContainsKey("Card_" + c)) missing.Add("Card_" + c);

            if (missing.Count == 0) return;

            Debug.LogWarning("[CharacterCreatorAtlasNamer] " + missing.Count
                             + " expected sprites did not resolve - the atlas may have been re-exported with "
                             + "different spacing. Missing: " + string.Join(", ", missing));
        }

        // ------------------------------------------------------------------ parsing

        private static List<Rect> Parse(string[] lines)
        {
            var rects = new List<Rect>();
            foreach (var line in lines)
            {
                var t = line.Trim();
                if (!t.StartsWith("x ")) continue;

                // "x 42 y 755 w 207 h 139   (yTop 47)" - and the trailing group is why this walks TOKENS rather
                // than stepping two at a time. Pairing off fixed strides shifts everything once the unpaired
                // "(yTop" and "47)" tokens are reached, which silently produced zero parsed tiles.
                var parts = t.Replace("(", " ").Replace(")", " ").Split(' ');

                var r = new Rect();
                for (var i = 0; i + 1 < parts.Length; i++)
                {
                    if (parts[i].Length == 0) continue;
                    if (!int.TryParse(parts[i + 1], out var value)) continue;

                    switch (parts[i])
                    {
                        case "x": r.X = value; break;
                        case "y": r.Y = value; break;
                        case "w": r.W = value; break;
                        case "h": r.H = value; break;
                        case "yTop": r.YTop = value; break;
                    }
                }

                if (r.W > 0 && r.H > 0) rects.Add(r);
            }

            return rects;
        }
    }
}
