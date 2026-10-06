using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>
    ///     Cuts the two <c>+</c> plates out of <c>plus_icon.png</c>.
    /// </summary>
    /// <remarks>
    ///     ITS OWN RECT TABLE, for the reason every sheet in this folder has one: the two plates are not on a grid,
    ///     they are two drawings of the same button side by side, and a measured lane would either clip a rim or
    ///     pull the lit plate's glow into the dark one.
    ///     <para>
    ///         NOTHING IS KEYED. The sheet is 32bpp with REAL alpha - its border is transparent - so the plates are
    ///         cropped rather than cut out. This is the same shape as <c>formationcontrols.png</c> and the opposite of
    ///         <c>Squadbar.png</c>, whose transparency is a baked-in checkerboard.
    ///     </para>
    ///     <para>
    ///         THE TWO PLATES ARE THE BUTTON'S TWO STATES: dark at rest, lit under the pointer. That is a
    ///         <c>Selectable</c> sprite swap rather than a runtime state, so nothing in the HUD has to know about
    ///         hover.
    ///     </para>
    /// </remarks>
    public static partial class WorldHudAddSquadTabArt
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/plus_icon.png";

        /// <summary>Where the two plates are written. Not a sheet - two ordinary sprite assets.</summary>
        public const string OutputFolder = "Assets/02_Shared/Art/UI/HUD";

        public const string NodeName = "AddSquadTab";

        private const string JobNameExtract = "hud-add-squad-tab-art-extract";

        /// <summary>A plate is a solid octagon, so a crop that is mostly transparent landed on the gap.</summary>
        private const float MinOpaqueFraction = 0.90f;

        /// <summary>
        ///     X and Y are in IMAGE coordinates - origin TOP-LEFT, as the sheet reads in a viewer. The one conversion
        ///     to Unity's bottom-up pixel array happens in <see cref="TryWritePlate" />.
        /// </summary>
        private static readonly PlateRect[] Table =
        {
            new("AddSquadTab", false, 159, 126, 669, 622),
            new("AddSquadTab", true, 938, 126, 674, 622)
        };

        [MenuItem("Tools/World/HUD — Extract Add-Squad Plates", priority = -492)]
        public static void ExtractFromMenu()
        {
            var report = Extract(out var ok);
            if (ok) Debug.Log("[WorldHudAddSquadTabArt] " + report);
            else Debug.LogError("[WorldHudAddSquadTabArt] " + report);
        }

        /// <summary>MCP entry point. Queued: it decodes a 1.5M-pixel sheet and reimports two textures.</summary>
        public static string QueueExtract()
        {
            return EditorJobQueue.TryBegin(
                JobNameExtract,
                () =>
                {
                    var report = Extract(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("add-squad plate extraction or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Extract(out bool ok)
        {
            ok = false;

            if (!TryReadSheet(out var pixels, out var width, out var height, out var error)) return error;
            if (!TryValidateRects(width, height, out error)) return error;

            var report = new StringBuilder();
            report.AppendLine("sheet  : " + SheetPath + "  " + width + "x" + height + "  32bpp, real alpha");

            Directory.CreateDirectory(OutputFolder);

            foreach (var entry in Table)
            {
                if (!TryWritePlate(pixels, width, height, entry, report, out var fraction, out error)) return error;

                if (fraction < MinOpaqueFraction)
                {
                    return entry.Name + " came out " + (fraction * 100f).ToString("0.0")
                           + "% opaque, so its rect is sitting in the gap between the two plates";
                }
            }

            AssetDatabase.Refresh();
            foreach (var entry in Table) ConfigureImporter(entry.AssetPath);

            report.AppendLine("sprites: " + Table.Length + " assets in " + OutputFolder);
            report.AppendLine(Verify(out ok));
            return report.ToString().TrimEnd();
        }

        /// <summary>One plate: which state it is, and where it sits on the sheet.</summary>
        private readonly struct PlateRect
        {
            public readonly bool Lit;
            public readonly int X;
            public readonly int Y;
            public readonly int W;
            public readonly int H;

            public PlateRect(string label, bool lit, int x, int y, int w, int h)
            {
                Lit = lit;
                X = x;
                Y = y;
                W = w;
                H = h;
                AssetPath = OutputFolder + "/" + label + (lit ? "_Selected" : "") + ".png";
            }

            public string AssetPath { get; }

            public string Name => Path.GetFileNameWithoutExtension(AssetPath);

            public float Aspect => (float)W / H;
        }

        // ── Reading ───────────────────────────────────────────────────────────

        private static bool TryReadSheet(out Color32[] pixels, out int width, out int height, out string error)
        {
            pixels = null;
            width = 0;
            height = 0;
            error = null;

            var full = Path.GetFullPath(SheetPath);
            if (!File.Exists(full))
            {
                error = "no sheet at " + full + " - put the art there, or fix WorldHudAddSquadTabArt.";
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

        /// <summary>
        ///     The rects have to sit inside the sheet, and the two states have to be the same shape.
        /// </summary>
        /// <remarks>
        ///     A rect that hangs off the sheet is the one mistake this table can make that would otherwise be silent:
        ///     the crop clamps, the plate loses a slice, and it still renders as a button. The aspect check catches a
        ///     row that drifted, which is what a re-export does to a hand-written table.
        /// </remarks>
        private static bool TryValidateRects(int width, int height, out string error)
        {
            error = null;

            if (Table.Length != 2)
            {
                error = "the rect table holds " + Table.Length + " entries; two are expected (one plate, two states).";
                return false;
            }

            foreach (var entry in Table)
            {
                if (entry.X < 0 || entry.Y < 0 || entry.X + entry.W > width || entry.Y + entry.H > height)
                {
                    error = entry.Name + " at (" + entry.X + "," + entry.Y + ") " + entry.W + "x" + entry.H
                            + " falls outside the " + width + "x" + height + " sheet.";
                    return false;
                }
            }

            var resting = Table[0];
            var lit = Table[1];
            var drift = Mathf.Abs(resting.Aspect - lit.Aspect) / resting.Aspect;
            if (drift <= 0.05f) return true;

            error = "the two states are different shapes (" + resting.W + "x" + resting.H + " and "
                    + lit.W + "x" + lit.H + "), so the button would jump when the pointer crosses it.";
            return false;
        }

        // ── Writing ───────────────────────────────────────────────────────────

        private static bool TryWritePlate(Color32[] pixels, int sheetWidth, int sheetHeight, PlateRect rect,
            StringBuilder report, out float opaqueFraction, out string error)
        {
            error = null;

            var cropped = new Color32[rect.W * rect.H];

            // THE ONE COORDINATE CONVERSION IN THIS FILE. The table's Y counts down from the top of the sheet; the
            // pixel array counts up from the bottom. Both rows then advance upwards, so the plate lands the right way
            // up without a flip anywhere.
            var unityBottomRow = sheetHeight - rect.Y - rect.H;

            var opaque = 0;
            for (var dy = 0; dy < rect.H; dy++)
            {
                var source = (unityBottomRow + dy) * sheetWidth + rect.X;
                var destination = dy * rect.W;
                for (var dx = 0; dx < rect.W; dx++)
                {
                    var pixel = pixels[source + dx];
                    if (pixel.a > 0) opaque++;
                    cropped[destination + dx] = pixel;
                }
            }

            opaqueFraction = (float)opaque / cropped.Length;

            var texture = new Texture2D(rect.W, rect.H, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(cropped);
                texture.Apply();
                File.WriteAllBytes(rect.AssetPath, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            report.AppendLine(string.Format("  {0,-26} {1,4}x{2,-4} aspect {3:0.00}  from ({4},{5})  opaque {6:0.0}%",
                rect.Name, rect.W, rect.H, rect.Aspect, rect.X, rect.Y, opaqueFraction * 100f));

            return true;
        }

        /// <summary>Writes the sprite import settings the plates need.</summary>
        /// <remarks>
        ///     MIPMAPS ON: a plate is 669x622 and draws at about 41x38, a reduction of sixteen times, so without them
        ///     the thin gold rim crawls as the row resizes. The squad tab plates needed them for a sevenfold
        ///     reduction and the top bar's button sheets, at 1.4x, did not.
        /// </remarks>
        private static void ConfigureImporter(string path)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer))
            {
                Debug.LogWarning("[WorldHudAddSquadTabArt] no TextureImporter for " + path);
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

        // ── Verifying ─────────────────────────────────────────────────────────

        /// <summary>Re-reads the two files from disk, because the in-memory crop cannot show a bad import.</summary>
        private static string Verify(out bool ok)
        {
            var builder = new StringBuilder();
            var problems = 0;

            foreach (var entry in Table)
            {
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(entry.AssetPath);
                if (sprite == null)
                {
                    builder.AppendLine("verify FAIL: " + entry.Name + " did not import as a Sprite");
                    problems++;
                    continue;
                }

                if ((int)sprite.rect.width == entry.W && (int)sprite.rect.height == entry.H) continue;

                builder.AppendLine("verify FAIL: " + entry.Name + " imported at "
                                   + (int)sprite.rect.width + "x" + (int)sprite.rect.height
                                   + ", expected " + entry.W + "x" + entry.H);
                problems++;
            }

            ok = problems == 0;
            if (!ok) return builder.ToString().TrimEnd();

            builder.Append("verify : OK - two plates at their measured sizes, one plate and its lit twin");
            return builder.ToString();
        }

        /// <summary>The two plates, for callers that bind them.</summary>
        public static Sprite Resting()
        {
            return AssetDatabase.LoadAssetAtPath<Sprite>(OutputFolder + "/AddSquadTab.png");
        }

        public static Sprite Lit()
        {
            return AssetDatabase.LoadAssetAtPath<Sprite>(OutputFolder + "/AddSquadTab_Selected.png");
        }
    }
}
