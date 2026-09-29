using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Names the atlas by an explicit, verified table of rectangles instead of by guessing from position.
    /// </summary>
    /// <remarks>
    ///     WHY THE GUESSING HAD TO GO. The previous namer inferred what a tile was from WHERE it sat - which column,
    ///     which row band, how wide - and every re-export broke it silently. It put dice on <c>Btn_Random_*</c>, arrows
    ///     on <c>Dice_*</c>, and the body icons on <c>Icon_Row_1..6</c>. None of that raised an error, because a tile
    ///     called <c>Btn_Back_Default</c> that actually contains a die is still a perfectly valid sprite. A signature
    ///     like that is undetectable at runtime and expensive to find by eye.
    ///     <para>
    ///         So the rectangles are written down. Each entry is the tile's position in the art, read off the sheet
    ///         itself, and every entry is CHECKED AGAINST THE SLICER before it is used: a name is only published if a
    ///         tile exists within <see cref="Tolerance" /> of the figure recorded here. A re-export that moves anything
    ///         therefore fails loudly, with the offset it moved by, rather than quietly handing the wrong art to a
    ///         control.
    ///     </para>
    ///     <para>
    ///         Rects are in the slicer's own terms: <c>x</c> and <c>yTop</c> from the art's top-left, <c>w</c> and
    ///         <c>h</c> the tile's size. <c>yTop</c> rather than Unity's bottom-up <c>y</c> because the top edge is
    ///         what a person reads off a sheet in an image viewer, and the conversion happens once, here.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorIconTable
    {
        private const string AtlasPath = "Assets/02_Shared/Art/UI/charactercreatoricons.png";

        private const string RectsPath = "artifacts/character-creator/atlas-rects.txt";

        /// <summary>How far a tile may sit from its recorded rectangle and still be accepted.</summary>
        /// <remarks>
        ///     A few pixels, not a few dozen. The table exists to pin geometry down, so a generous tolerance would
        ///     defeat it - but a strict zero would fail on the one-pixel jitter that anti-aliased edges introduce
        ///     between two exports of the same artwork.
        /// </remarks>
        private const int Tolerance = 4;

        /// <summary>One named element: its art position and the sprite name it should carry.</summary>
        private readonly struct Entry
        {
            public Entry(string name, int x, int yTop, int w, int h)
            {
                Name = name;
                X = x;
                YTop = yTop;
                W = w;
                H = h;
            }

            public string Name { get; }

            public int X { get; }

            public int YTop { get; }

            public int W { get; }

            public int H { get; }
        }

        // ================================================================== the table
        //
        // A description of the current export, not a set of values to tune. The names are the durable part - they are
        // what every control asks for at runtime - so when the sheet is re-exported and the art shifts, these
        // rectangles are RE-ANCHORED to the fresh slice (each entry takes the tile whose centre is nearest) rather
        // than nudged into range. Raising Tolerance instead would quietly let an entry drift onto its neighbour and
        // hand a control the wrong art; the check below is what keeps that from happening silently.

        private static readonly Entry[] Entries =
        {
            // ---- action buttons: three state columns of four buttons -------------------------------
            //
            // COLUMN 1 IS THE HOVER FACE AND COLUMN 2 IS THE RESTING ONE. That is the reverse of what this table used
            // to say, and the two names below have been swapped to match: the bright gold face reads as the highlight
            // and the dark face as the resting state. Named the other way round, every button wore its hover art at
            // rest and went dark the moment it was pointed at. Column 3 (x~564) is the pressed variant, which was
            // already correct. The disabled column is the first four tiles of the gender/dice block.
            new Entry("Btn_Confirm_Hover", 25, 20, 244, 69),
            new Entry("Btn_Confirm_Default", 284, 23, 238, 65),
            new Entry("Btn_Confirm_Pressed", 539, 22, 226, 66),

            new Entry("Btn_Back_Hover", 25, 98, 243, 63),
            new Entry("Btn_Back_Default", 285, 99, 237, 60),
            new Entry("Btn_Back_Pressed", 540, 99, 225, 60),

            new Entry("Btn_Reset_Hover", 25, 170, 243, 60),
            new Entry("Btn_Reset_Default", 284, 171, 238, 58),
            new Entry("Btn_Reset_Pressed", 540, 171, 225, 58),

            new Entry("Btn_Random_Hover", 25, 242, 243, 58),
            new Entry("Btn_Random_Default", 284, 242, 238, 57),
            new Entry("Btn_Random_Pressed", 540, 242, 225, 57),

            // ---- the gender toggle: TWO rows of four, male above female -----------------------------
            //
            // BOTH ROWS SIT AT THE SAME FOUR x POSITIONS, which is what made this easy to get wrong: the previous
            // table read the pair as "male, selected, female, selected" across the FIRST row, so both names ending
            // in Female pointed at male tiles and the toggle drew a male symbol on the female side of it. The rows
            // are yTop 23 and yTop 123; the sheet's own caption-free grid is the only thing that distinguishes them.
            new Entry("Gender_Male_Default", 898, 23, 89, 87),
            new Entry("Gender_Male_Hover", 999, 24, 89, 86),
            new Entry("Gender_Male_Selected", 1100, 23, 88, 87),
            new Entry("Gender_Male_Disabled", 1200, 23, 90, 87),

            new Entry("Gender_Female_Default", 898, 123, 89, 90),
            new Entry("Gender_Female_Hover", 999, 123, 89, 90),
            new Entry("Gender_Female_Selected", 1100, 123, 88, 90),
            new Entry("Gender_Female_Disabled", 1200, 123, 90, 90),

            // ---- dice (the RANDOM button's icon) ---------------------------------------------------
            new Entry("Dice_Hover", 1305, 26, 85, 81),
            new Entry("Dice_Default", 1400, 26, 83, 82),
            new Entry("Dice_Pressed", 1491, 26, 83, 82),
            new Entry("Dice_Disabled", 1582, 26, 84, 82),

            // ---- tabs, selected ----------------------------------------------------------------
            new Entry("Tab_Body", 1305, 217, 86, 77),
            new Entry("Tab_Hair", 1399, 217, 84, 77),
            new Entry("Tab_Skin", 1491, 217, 83, 77),
            new Entry("Tab_Preset", 1582, 217, 84, 77),

            // ---- tabs, idle ---------------------------------------------------------------------
            new Entry("Tab_Body_Idle", 1304, 127, 87, 82),
            new Entry("Tab_Hair_Idle", 1399, 127, 84, 82),
            new Entry("Tab_Skin_Idle", 1491, 127, 83, 82),
            new Entry("Tab_Preset_Idle", 1582, 127, 84, 82),

            // ---- the nine Body-tab icons, each an icon AND its caption in one button ---------------
            // Two rows: six across the top, three below. The runtime resolves these by display name, so the names here
            // are the catalog's display names, not the sprite file names.
            new Entry("Row_Height", 1100, 320, 85, 80),
            new Entry("Row_UpperMuscle", 1198, 320, 88, 124),
            new Entry("Row_LowerMuscle", 1296, 320, 86, 80),
            new Entry("Row_ForearmLength", 1099, 454, 99, 112),
            new Entry("Row_LegSeparation", 1211, 454, 103, 112),
            new Entry("Row_FeetSize", 1327, 454, 104, 100),

            // ---- the four category cards have MOVED SHEETS ----------------------------------------
            //
            // They are no longer named here. The rail's cards - and their gold selected twins - come from
            // CharacterCreatoricon2.png, extracted by CharacterCreatorCardExtractor into the same Card_* file names
            // in the same folder. Naming them here as well would have the two passes writing the same four files
            // every run, and which art the rail ended up with would depend on the order the steps happen to be in.
            // One writer per file.

            // ---- name plates: the four wide bars down the middle column ---------------------------
            //
            // A STATE SET, IN THE ORDER THE SHEET DRAWS THEM: 0 is the rusted, most-decorated plate, 1 carries the
            // bright gold border, 2 is the plain one and 3 is the desaturated grey - which is the same
            // default/active/idle/disabled progression as the buttons and the tabs. Numbered rather than named after
            // a state, because which one a given control wants is a design decision, not something the art states.
            //
            // They are named separately from the five Slider_Track tiles (x~25): those are 392 wide and sit beside a
            // row's label, while these are 474 wide and span the plate.
            new Entry("NamePlate_0", 600, 320, 474, 52),
            new Entry("NamePlate_1", 600, 382, 474, 54),
            new Entry("NamePlate_2", 600, 446, 473, 49),
            new Entry("NamePlate_3", 600, 503, 474, 49),

            // ---- box backgrounds: the three large panels along the bottom-left --------------------
            //
            // All three are the same 208-tall plate at three widths, so they are numbered left to right by size
            // rather than by state - there is nothing state-like about them.
            new Entry("Box_Background_0", 25, 701, 216, 208),
            new Entry("Box_Background_1", 253, 701, 267, 208),
            new Entry("Box_Background_2", 529, 702, 328, 207),

            // ---- the scrollbar, one tile holding the whole control --------------------------------
            //
            // TRACK, CHEVRONS AND HANDLE, all in 27x151. Only the track is taken from here: the handle is drawn by
            // a Scrollbar at runtime and moves, so this tile's own handle has to come out or the two would sit on
            // top of each other. The extractor measures where it is and splits it - see SplitScrollbar.
            new Entry("Scrollbar", 1625, 764, 27, 151),

            // ---- slider tracks -------------------------------------------------------------------
            new Entry("Slider_Track_0", 26, 325, 392, 36),
            new Entry("Slider_Track_1", 26, 373, 392, 36),
            new Entry("Slider_Track_2", 26, 420, 392, 37),
            new Entry("Slider_Track_3", 26, 469, 392, 36),
            new Entry("Slider_Track_4", 26, 520, 392, 36)
        };

        /// <summary>
        ///     Publishes every recorded name whose tile the slicer actually found.
        /// </summary>
        /// <remarks>
        ///     A name with no tile within tolerance is NOT published and is reported with its offset, so a re-export
        ///     that shifts the sheet produces a list of what moved rather than a set of controls wearing the wrong art.
        /// </remarks>
        [MenuItem("Tools/Character Creator/Name Atlas Sprites (table)")]
        public static void Apply()
        {
            var tiles = ReadTiles();
            if (tiles.Count == 0)
            {
                Debug.LogWarning("[CharacterCreatorIconTable] no tiles in " + RectsPath
                                 + " - run Tools > Character Creator > Slice Icon Atlas (direct) first.");
                return;
            }

            var atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
            var atlasHeight = atlas != null ? atlas.height : 941;

            var sheet = new List<SpriteMetaData>();
            var missing = new StringBuilder();
            var unmatched = 0;

            foreach (var entry in Entries)
            {
                var tile = Find(tiles, entry);
                if (tile == null)
                {
                    unmatched++;
                    missing.AppendLine("    " + entry.Name + " expected x " + entry.X + " yTop " + entry.YTop
                                       + " " + entry.W + "x" + entry.H + " - nearest tile is "
                                       + Describe(Nearest(tiles, entry)));
                    continue;
                }

                sheet.Add(new SpriteMetaData
                {
                    name = entry.Name,
                    // Unity measures a sprite rect from the texture's BOTTOM-left.
                    rect = new Rect(tile.Value.X, atlasHeight - (tile.Value.YTop + tile.Value.H), tile.Value.W,
                        tile.Value.H),
                    // 9-SLICE BORDERS, OR THE PLATES CANNOT BE STRETCHED. A name plate is 474x52 of drawn frame and
                    // a field is 800 wide; drawn as Image.Type.Simple that scales the corners and the bevel with it,
                    // and as Type.Sliced with no border it behaves the same way. The border is what tells uGUI which
                    // part of the tile is frame and which is fill.
                    border = BorderFor(entry.Name, entry.W, entry.H),
                    alignment = (int)SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f)
                });
            }

            // FAILS CLOSED. This used to warn and then publish whatever it had matched, so a total mismatch wrote an
            // EMPTY spritesheet - every name resolved to nothing, the atlas reported zero sub-sprites, and the only
            // trace was a warning among hundreds. A partial sheet is worse than none: it does not fail, it quietly
            // gives controls the wrong art. Stop instead, and let the pipeline step report it.
            if (missing.Length > 0)
            {
                throw new InvalidOperationException(
                    "[CharacterCreatorIconTable] " + unmatched + " of " + Entries.Length
                    + " recorded names matched no sliced tile, so nothing was published. The atlas has probably been "
                    + "re-exported and moved; update the table to the new positions. Unmatched:\n" + missing);
            }

            var importer = AssetImporter.GetAtPath(AtlasPath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning("[CharacterCreatorIconTable] no TextureImporter for " + AtlasPath
                                 + "; names resolved but could not be published.");
                return;
            }

            importer.spritesheet = sheet.ToArray();

            // THE MODE IS SET AFTER THE SHEET, NOT BEFORE. Assigning spritesheet re-normalises spriteImportMode, and
            // with a single-element sheet Unity collapses it back to Single and then discards the array on reimport.
            importer.spriteImportMode = sheet.Count == 1 ? SpriteImportMode.Single : SpriteImportMode.Multiple;

            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.maxTextureSize = 2048;
            importer.SaveAndReimport();

            Debug.Log("[CharacterCreatorIconTable] named " + sheet.Count + " of " + Entries.Length
                      + " recorded elements on " + AtlasPath + ".");
        }

        /// <summary>The sliced tile matching an entry, or null when nothing sits close enough.</summary>
        private static Tile? Find(List<Tile> tiles, Entry entry)
        {
            foreach (var tile in tiles)
            {
                if (Mathf.Abs(tile.X - entry.X) > Tolerance) continue;
                if (Mathf.Abs(tile.YTop - entry.YTop) > Tolerance) continue;

                // Size is allowed to differ a little: a tile's bounds move by a pixel or two between exports, and the
                // position is what identifies the element.
                if (Mathf.Abs(tile.W - entry.W) > Tolerance * 2) continue;
                if (Mathf.Abs(tile.H - entry.H) > Tolerance * 2) continue;

                return tile;
            }

            return null;
        }

        /// <summary>The closest tile to an entry, for reporting what moved.</summary>
        private static Tile Nearest(List<Tile> tiles, Entry entry)
        {
            var best = tiles[0];
            var bestDistance = int.MaxValue;

            foreach (var tile in tiles)
            {
                var distance = Mathf.Abs(tile.X - entry.X) + Mathf.Abs(tile.YTop - entry.YTop);
                if (distance >= bestDistance) continue;

                bestDistance = distance;
                best = tile;
            }

            return best;
        }

        private static string Describe(Tile? tile)
        {
            if (tile == null) return "(none)";

            var t = tile.Value;
            return "x " + t.X + " yTop " + t.YTop + " " + t.W + "x" + t.H;
        }

        /// <summary>
        ///     The 9-slice border for a named tile, in Unity's (left, bottom, right, top) order.
        /// </summary>
        /// <remarks>
        ///     MEASURED AGAINST THE ART, NOT INVENTED. Every plate here is a rounded, beveled frame around a flat
        ///     middle, so the border has to reach past the rounding and the bevel and stop before the middle - too
        ///     small and the corners distort, too large and the frame eats the fill. The figures are read off the
        ///     tiles: the plates round by about 20px, the name plates are 52 tall with a 9px bevel top and bottom,
        ///     and the scrollbar's chevrons take the first and last 25 rows of its 151.
        ///     <para>
        ///         Everything else gets no border, which is correct: an icon or a button tile is drawn at its own
        ///         size and is never stretched.
        ///     </para>
        /// </remarks>
        private static Vector4 BorderFor(string name, int width, int height)
        {
            if (name.StartsWith("NamePlate_")) return new Vector4(24f, 9f, 24f, 9f);
            if (name.StartsWith("Box_")) return new Vector4(20f, 20f, 20f, 20f);
            if (name == "Scrollbar") return new Vector4(0f, 25f, 0f, 25f);

            return Vector4.zero;
        }

        /// <summary>Reads the slicer's rectangles.</summary>
        private static List<Tile> ReadTiles()
        {
            var tiles = new List<Tile>();
            var full = Path.GetFullPath(RectsPath);
            if (!File.Exists(full)) return tiles;

            foreach (var line in File.ReadAllLines(full))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("x ")) continue;

                // "x 26 y 103 w 248 h 65   (yTop 103)" - walked as tokens, because the trailing group is unpaired.
                var parts = trimmed.Replace("(", " ").Replace(")", " ").Split(' ');
                var x = 0;
                var yTop = 0;
                var w = 0;
                var h = 0;

                for (var i = 0; i + 1 < parts.Length; i++)
                {
                    if (parts[i].Length == 0 || !int.TryParse(parts[i + 1], out var value)) continue;

                    switch (parts[i])
                    {
                        case "x": x = value; break;
                        case "w": w = value; break;
                        case "h": h = value; break;
                        case "yTop": yTop = value; break;
                    }
                }

                if (w > 0 && h > 0) tiles.Add(new Tile(x, yTop, w, h));
            }

            return tiles;
        }

        /// <summary>A sliced tile, in the slicer's own coordinates.</summary>
        private readonly struct Tile
        {
            public Tile(int x, int yTop, int w, int h)
            {
                X = x;
                YTop = yTop;
                W = w;
                H = h;
            }

            public int X { get; }

            public int YTop { get; }

            public int W { get; }

            public int H { get; }
        }
    }
}
