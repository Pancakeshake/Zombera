using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor.CharacterCreatorUI;
using Object = UnityEngine.Object;
using Tile = Zombera.Editor.CharacterCreatorUI.CharacterCreatorAtlasSlicer.Tile;

namespace Zombera.Editor
{
    /// <summary>
    ///     The day/night readout's plate: slices <c>DayNighticons.png</c> into eight named tiles, and binds one of
    ///     them behind the clock.
    /// </summary>
    /// <remarks>
    ///     IT DOES NOT GO THROUGH <see cref="UiSheetSlicer" />, AND THE SHEET'S SHAPE IS WHY. That slicer models a
    ///     sheet as N variants across by TWO states down - resting and lit - which is what every button sheet here
    ///     is. This one is TWO icons across by FOUR down, and the eight tiles are eight DIFFERENT pictures rather
    ///     than two states of four, so there is no column that owns a "lit" twin. Reusing it would have meant
    ///     inventing a state that does not exist.
    ///     <para>
    ///         THE MEASUREMENT IS STILL SHARED. <c>CharacterCreatorAtlasSlicer.Measure</c> is pure - pixels in,
    ///         rects out - and knows nothing about states, so the flood fill, the split on block-wide empty lines
    ///         and the Unity-coordinate conversion all come from the one implementation that already paid for them.
    ///         Only the naming and the publishing are new, and they are a table lookup.
    ///     </para>
    /// </remarks>
    public static partial class WorldHudDayNightArt
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/DayNighticons.png";
        public const string RectsPath = "artifacts/hud/day-night-art-rects.txt";
        public const string CropFolder = "artifacts/hud/day-night-art";
        public const string JobName = "hud-day-night-art-slice";

        /// <summary>Which plate the readout wears until something drives it by time of day.</summary>
        /// <remarks>
        ///     ONE PLATE IS BOUND, ALL EIGHT ARE SLICED. The other seven exist as sub-sprites on the sheet and
        ///     nothing refers to them yet, because choosing between them needs a time mapping - which hour is
        ///     "Sun_Rays" and which is "Set_Red" - and that is a design decision rather than something the art
        ///     states. Sun_Full is the one that reads as a plain daytime HUD, which is what the clock shows most of
        ///     the time.
        /// </remarks>
        public const string DefaultPlate = "Sun_Full";

        /// <summary>Named left to right, then top row to bottom - which is how the sheet reads.</summary>
        /// <remarks>
        ///     NAMED FOR WHAT IS DRAWN, NOT FOR AN HOUR. "Sun_Rays" and "Set_Red" describe the picture; calling them
        ///     dawn, dusk, morning and evening would bake in a time mapping nobody has stated, and a wrong one is
        ///     invisible until the clock reaches the hour it is wrong at.
        /// </remarks>
        private static readonly string[] Names =
        {
            "Sun_Rays", "Set_Red",
            "Sun_Low", "Set_Pink",
            "Sun_Full", "Moon_Crescent",
            "Sun_Pale", "Moon_Full"
        };

        private const int Columns = 2;
        private const int MinTile = 24;

        /// <summary>Ceiling the importer may not go below. The sheet is 2172 wide, so 2048 would crush it.</summary>
        private const int MaxTextureSize = 4096;

        private static readonly Dictionary<string, Sprite> Cache = new();

        // ── Entry points ──────────────────────────────────────────────────────

        [MenuItem("Tools/World/HUD — Slice Day/Night Plates", priority = -494)]
        public static void SliceFromMenu()
        {
            var report = Slice(out var ok);
            if (ok) Debug.Log("[WorldHudDayNightArt] " + report);
            else Debug.LogError("[WorldHudDayNightArt] " + report);
        }

        /// <summary>MCP entry point, queued: it decodes a 1.5M-pixel sheet, flood-fills it and reimports a texture.</summary>
        public static string QueueSlice()
        {
            return EditorJobQueue.TryBegin(
                JobName,
                () =>
                {
                    var report = Slice(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("day/night plate slice or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        // ── Slicing ───────────────────────────────────────────────────────────

        private static string Slice(out bool ok)
        {
            ok = false;

            if (!TryReadSheet(out var pixels, out var width, out var height, out var error)) return error;

            var tiles = CharacterCreatorAtlasSlicer.Measure(pixels, width, height);
            if (tiles.Count != Names.Length)
                return "measured " + tiles.Count + " tiles on " + SheetPath + ", expected " + Names.Length
                       + ". The sheet has been re-exported with a different grid.";

            var ordered = OrderReadingWay(tiles);
            var builder = new StringBuilder();
            builder.AppendLine("sheet      : " + SheetPath + "  " + width + "x" + height);
            builder.AppendLine("tiles      : " + tiles.Count + "  (" + Columns + " across, " + (Names.Length / Columns)
                               + " down)");

            for (var i = 0; i < ordered.Count; i++)
                builder.AppendLine(string.Format("  {0,-16} x {1,4} y {2,4} w {3,3} h {4,3}",
                    Names[i], ordered[i].XTop, ordered[i].YTop, ordered[i].W, ordered[i].H));

            if (!TryPublish(ordered, width, height, out error)) return error;

            builder.AppendLine(Verify(ordered, width, height, out ok));
            WriteReport(builder, ok);
            return builder.ToString().TrimEnd();
        }

        /// <summary>
        ///     Puts the tiles in the order a person reads them: top row first, left to right.
        /// </summary>
        /// <remarks>
        ///     THE TOP ROW HAS THE LARGEST Y. These rects are in Unity sprite coordinates - origin bottom-left - so
        ///     the row that looks like the top one in an image viewer carries the larger y, and the measurement hands
        ///     them back the other way round. Sorting ascending would name the whole sheet upside down, which looks
        ///     like nothing at all in the prefab and like a sunset at noon in the game.
        /// </remarks>
        private static List<Tile> OrderReadingWay(List<Tile> tiles)
        {
            var bands = new List<float>();
            foreach (var tile in tiles)
            {
                var known = false;
                foreach (var band in bands)
                    if (Mathf.Abs(band - tile.YTop) < tile.H * 0.5f) known = true;

                if (!known) bands.Add(tile.YTop);
            }

            bands.Sort((a, b) => b.CompareTo(a));

            var ordered = new List<Tile>(tiles.Count);
            foreach (var band in bands)
            {
                var row = new List<Tile>();
                foreach (var tile in tiles)
                    if (Mathf.Abs(tile.YTop - band) < tile.H * 0.5f) row.Add(tile);

                row.Sort((a, b) => a.XTop.CompareTo(b.XTop));
                ordered.AddRange(row);
            }

            return ordered;
        }

        private static bool TryReadSheet(out Color32[] pixels, out int width, out int height, out string error)
        {
            pixels = null;
            width = 0;
            height = 0;
            error = null;

            var full = Path.GetFullPath(SheetPath);
            if (!File.Exists(full))
            {
                error = "no sheet at " + full + " - fix WorldHudDayNightArt or put the art there.";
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

        private static bool TryPublish(List<Tile> ordered, int width, int height, out string error)
        {
            error = null;

            AssetDatabase.ImportAsset(SheetPath, ImportAssetOptions.ForceUpdate);

            if (!(AssetImporter.GetAtPath(SheetPath) is TextureImporter importer))
            {
                error = "no TextureImporter for " + SheetPath;
                return false;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = MaxTextureSize;
            ClearCrushingPlatformOverride(importer);

            var sheet = new List<SpriteMetaData>(ordered.Count);
            for (var i = 0; i < ordered.Count; i++)
                sheet.Add(new SpriteMetaData
                {
                    name = Names[i],
                    rect = new Rect(ordered[i].XTop, ordered[i].YTop, ordered[i].W, ordered[i].H),
                    alignment = (int)SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f)
                });

            importer.spritesheet = sheet.ToArray();

            // AFTER THE SHEET, NEVER BEFORE: assigning spritesheet re-normalises spriteImportMode, and on a
            // single-element sheet Unity collapses it back to Single and drops the array on the next reimport.
            importer.spriteImportMode = SpriteImportMode.Multiple;

            importer.SaveAndReimport();
            Cache.Clear();
            return true;
        }

        private static void ClearCrushingPlatformOverride(TextureImporter importer)
        {
            var platform = importer.GetPlatformTextureSettings("DefaultTexturePlatform");
            if (!platform.overridden) return;
            if (platform.maxTextureSize >= importer.maxTextureSize) return;

            var was = platform.maxTextureSize;
            platform.overridden = false;
            importer.SetPlatformTextureSettings(platform);

            Debug.LogWarning("[WorldHudDayNightArt] cleared a DefaultTexturePlatform override of " + was + " on "
                             + SheetPath + "; it would have crushed the sheet.");
        }

        private static string Verify(List<Tile> ordered, int width, int height, out bool ok)
        {
            var builder = new StringBuilder();

            var sprites = new Dictionary<string, Sprite>();
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(SheetPath))
                if (asset is Sprite sprite) sprites[sprite.name] = sprite;

            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(SheetPath);
            var native = texture != null && texture.width == width && texture.height == height;
            builder.AppendLine("imported   : " + (texture == null ? "null" : texture.width + "x" + texture.height)
                               + (native ? "  native" : "  CRUSHED, expected " + width + "x" + height));
            builder.AppendLine("sub-sprites: " + sprites.Count + "  (expected " + Names.Length + ")");

            var problems = sprites.Count == Names.Length && native ? 0 : 1;
            foreach (var name in Names)
            {
                if (sprites.TryGetValue(name, out var sprite))
                {
                    builder.AppendLine(string.Format("  {0,-16} x {1,4} y {2,4} w {3,3} h {4,3}  ok",
                        name, (int)sprite.rect.x, (int)sprite.rect.y, (int)sprite.rect.width, (int)sprite.rect.height));
                    continue;
                }

                builder.AppendLine("  MISSING   " + name);
                problems++;
            }

            ok = problems == 0;
            builder.AppendLine("result     : " + (ok ? "OK" : problems + " problem(s)"));
            return builder.ToString().TrimEnd();
        }

        private static void WriteReport(StringBuilder builder, bool ok)
        {
            var directory = Path.GetDirectoryName(RectsPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            File.WriteAllText(RectsPath, "state=" + (ok ? "ok" : "failed") + "\n" + builder);
        }

        // ── Lookup ────────────────────────────────────────────────────────────

        /// <summary>Loads a published plate by name, or null if the sheet does not carry it.</summary>
        /// <remarks>
        ///     <c>LoadAllAssetsAtPath</c>, NOT <c>LoadAssetAtPath</c> - a tile cut through the importer is a
        ///     SUB-asset, and the single-asset call returns only the first sprite on the texture.
        /// </remarks>
        public static Sprite Sprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Cache.TryGetValue(name, out var cached) && cached != null) return cached;

            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(SheetPath))
            {
                if (asset is not Sprite sprite || sprite.name != name) continue;

                Cache[name] = sprite;
                return sprite;
            }

            return null;
        }
    }
}
