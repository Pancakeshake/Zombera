using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Systems;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>
    ///     Cuts the five quick-formation plates, in both of their states, out of <c>formationcontrols.png</c>.
    /// </summary>
    /// <remarks>
    ///     ITS OWN RECT TABLE, NOT <see cref="UiSheetSlicer" />, AND THE SHEET'S AXES ARE WHY. That slicer models a
    ///     sheet as N columns of two rows: a COLUMN is a thing and the two rows are its resting and lit states, so
    ///     names are assigned per column. This sheet is the transpose - five variants run DOWN the rows and the two
    ///     states run ACROSS the columns - so driving it through that spec would ask for five names where the sheet
    ///     has two lanes, and would have to be handed the sheet rotated to say anything true about it.
    ///     <para>
    ///         THE RECTS ARE WRITTEN OUT BECAUSE THE SHEET IS NOT A GRID. Every other sheet cut in this folder is
    ///         regular enough to measure, but here the plates differ: the top one is 242 px tall where the middle
    ///         three are 249-250, and the bottom one runs to 257 because the glows of neighbouring plates meet in
    ///         the gutters and each plate's band ends where its neighbour's begins. A single computed cell would
    ///         crop one plate's rim and pull the next plate's glow into another. Ten measured rects cannot do that.
    ///     </para>
    ///     <para>
    ///         NOTHING IS KEYED. Unlike <c>Squadbar.png</c> this sheet is 32bpp with REAL alpha - its border is
    ///         genuinely transparent - so the plates are cropped rather than cut out, and there is no backdrop to
    ///         test for and no checkerboard to bake away.
    ///     </para>
    /// </remarks>
    public static partial class WorldHudFormationArt
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/formationcontrols.png";

        /// <summary>Where the ten plates are written. Not a sheet - ten ordinary sprite assets.</summary>
        public const string OutputFolder = "Assets/02_Shared/Art/UI/HUD";

        private const string JobName = "hud-formation-art-extract";

        /// <summary>
        ///     A plate is expected to be nearly solid; a crop that is mostly transparent landed on a gutter.
        /// </summary>
        private const float MinOpaqueFraction = 0.90f;

        /// <summary>
        ///     The two states of one plate are the same shape in different colours, so their coverage agrees. This is
        ///     the check that catches a rect pointing at the wrong row - which otherwise looks entirely plausible.
        /// </summary>
        private const float MaxStateCoverageDrift = 0.06f;

        [MenuItem("Tools/World/HUD — Extract Formation Plates", priority = -494)]
        public static void ExtractFromMenu()
        {
            var report = Extract(out var ok);
            if (ok) Debug.Log("[WorldHudFormationArt] " + report);
            else Debug.LogError("[WorldHudFormationArt] " + report);
        }

        /// <summary>
        ///     MCP entry point. QUEUED, not inline: it decodes a 1.5M-pixel sheet, writes ten PNGs and reimports every
        ///     one of them, which AGENTS.md section 9 keeps off the MCP request thread.
        /// </summary>
        /// <remarks>
        ///     IDEMPOTENT. The rects are constants and each run rewrites the same ten files from the same source, so a
        ///     duplicated request does the same thing twice rather than producing two of anything.
        /// </remarks>
        public static string QueueExtract()
        {
            return EditorJobQueue.TryBegin(
                JobName,
                () =>
                {
                    var report = Extract(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("formation plate extraction or its verification failed", report);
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
            report.AppendLine("sheet   : " + SheetPath + "  " + width + "x" + height + "  32bpp, real alpha");
            report.AppendLine("plates  : " + Table.Length + " rects, written out rather than measured");

            Directory.CreateDirectory(OutputFolder);

            var coverage = new List<PlateCoverage>(Table.Length);

            foreach (var entry in Table)
            {
                if (!TryWritePlate(pixels, width, height, entry, report, out var fraction, out error)) return error;

                coverage.Add(new PlateCoverage(entry, fraction));
            }

            AssetDatabase.Refresh();
            foreach (var entry in Table) ConfigureImporter(entry.AssetPath);

            report.AppendLine("sprites : " + Table.Length + " assets in " + OutputFolder);
            report.AppendLine(Verify(coverage, out ok));
            return report.ToString().TrimEnd();
        }

        // ── The rect table ────────────────────────────────────────────────────
        // X and Y are in IMAGE coordinates - the origin is the TOP-LEFT corner, which is how the sheet reads in any
        // viewer and how it was measured. Unity's Color32[] runs bottom-up, so the conversion happens once, in
        // TryWritePlate. Getting that backwards mirrors the whole sheet while every individual plate still looks
        // like a plate, which is the failure UiSheetSlicer's remarks already record for this project.

        private static readonly PlateRect[] Table =
        {
            new(FormationType.DefaultMovement, "DEF", false, 294, 10, 288, 242),
            new(FormationType.DefaultMovement, "DEF", true, 591, 10, 286, 241),

            new(FormationType.Spread, "SPR", false, 291, 253, 291, 250),
            new(FormationType.Spread, "SPR", true, 591, 253, 290, 249),

            new(FormationType.Wedge, "WDG", false, 291, 506, 291, 250),
            new(FormationType.Wedge, "WDG", true, 591, 506, 289, 248),

            new(FormationType.DefensiveCircle, "CIR", false, 292, 759, 290, 249),
            new(FormationType.DefensiveCircle, "CIR", true, 591, 759, 289, 248),

            new(FormationType.SpearWall, "SPW", false, 292, 1010, 290, 257),
            new(FormationType.SpearWall, "SPW", true, 591, 1010, 289, 257)
        };

        /// <summary>One plate: which formation, which state, and where it sits on the sheet.</summary>
        private readonly struct PlateRect
        {
            public readonly FormationType Type;
            public readonly bool Selected;
            public readonly int X;
            public readonly int Y;
            public readonly int W;
            public readonly int H;

            public PlateRect(FormationType type, string label, bool selected, int x, int y, int w, int h)
            {
                Type = type;
                Selected = selected;
                X = x;
                Y = y;
                W = w;
                H = h;
                AssetPath = OutputFolder + "/Formation_" + label + (selected ? "_Selected" : "") + ".png";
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
                error = "no sheet at " + full + " - put the art there, or fix WorldHudFormationArt.";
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
        ///     Every rect has to sit inside the sheet, and the two states of a plate have to agree about its size.
        /// </summary>
        /// <remarks>
        ///     A RECT THAT HANGS OFF THE SHEET IS THE ONE MISTAKE THIS TABLE CAN MAKE that would otherwise be silent:
        ///     the crop is clamped, the plate comes out with a slice missing, and it still renders as a button. The
        ///     state check catches a row that has drifted, which is what a re-export would do to this table.
        /// </remarks>
        private static bool TryValidateRects(int width, int height, out string error)
        {
            error = null;

            if (Table.Length != 10)
            {
                error = "the rect table holds " + Table.Length + " entries; ten are expected (five plates x two states).";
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

            for (var i = 0; i < Table.Length; i += 2)
            {
                var resting = Table[i];
                var selected = Table[i + 1];
                if (resting.Type != selected.Type)
                {
                    error = "the table pairs " + resting.Type + " with " + selected.Type
                            + "; each plate needs its two states adjacent.";
                    return false;
                }

                var drift = Mathf.Abs(resting.Aspect - selected.Aspect) / resting.Aspect;
                if (drift > MaxStateCoverageDrift)
                {
                    error = resting.Type + "'s two states are different shapes (" + resting.W + "x" + resting.H + " and "
                            + selected.W + "x" + selected.H + "), so the plate would jump when the formation changes.";
                    return false;
                }
            }

            return true;
        }

        // ── Writing ───────────────────────────────────────────────────────────

        private static bool TryWritePlate(Color32[] pixels, int sheetWidth, int sheetHeight, PlateRect rect,
            StringBuilder report, out float opaqueFraction, out string error)
        {
            error = null;
            opaqueFraction = 0f;

            var cropped = new Color32[rect.W * rect.H];

            // THE ONE COORDINATE CONVERSION IN THIS FILE. The table's Y counts down from the top of the sheet; the
            // pixel array counts up from the bottom. Both the source row and the destination row advance upwards
            // from there, so the plate is copied the right way up without a flip anywhere.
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
        ///     MIPMAPS ON, and the arithmetic is the reason: a plate comes out around 290x250 and draws at 44x38, a
        ///     reduction of about 6.6x. With mipmaps off that is bilinear sampling of a handful of texels per output
        ///     pixel, which shimmers on the rim as the row resizes. The top bar's button sheets run nearer 1.4x and
        ///     do not need them.
        /// </remarks>
        private static void ConfigureImporter(string path)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer))
            {
                Debug.LogWarning("[WorldHudFormationArt] no TextureImporter for " + path);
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

        /// <summary>
        ///     Re-reads the ten files from disk and reports what actually landed there.
        /// </summary>
        /// <remarks>
        ///     IT READS THE ASSETS, NOT THE ARRAYS IT JUST BUILT. A crop that was sized wrong, written to the wrong
        ///     path or imported without alpha still produces a sprite that draws - as a squashed plate or a plate on a
        ///     black box - and neither is visible from the in-memory copy. This is the same rule the rest of the HUD
        ///     tooling follows: prove the write, and prove it from the far end.
        /// </remarks>
        private static string Verify(List<PlateCoverage> coverage, out bool ok)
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

            for (var i = 0; i < coverage.Count; i += 2)
            {
                var resting = coverage[i];
                if (i + 1 >= coverage.Count) break;

                var selected = coverage[i + 1];

                if (resting.Fraction < MinOpaqueFraction || selected.Fraction < MinOpaqueFraction)
                {
                    builder.AppendLine("verify FAIL: " + resting.Entry.Type + " has a mostly transparent state ("
                                       + (resting.Fraction * 100f).ToString("0.0") + "% / "
                                       + (selected.Fraction * 100f).ToString("0.0")
                                       + "% opaque), so a rect is sitting on a gutter");
                    problems++;
                    continue;
                }

                if (Mathf.Abs(resting.Fraction - selected.Fraction) <= MaxStateCoverageDrift) continue;

                builder.AppendLine("verify FAIL: " + resting.Entry.Type + "'s two states cover "
                                   + (resting.Fraction * 100f).ToString("0.0") + "% and "
                                   + (selected.Fraction * 100f).ToString("0.0")
                                   + "% of their rects, further apart than two colours of one plate should be");
                problems++;
            }

            ok = problems == 0;
            if (!ok) return builder.ToString().TrimEnd();

            builder.Append("verify  : OK - ten plates at their measured sizes, both states agreeing");
            return builder.ToString();
        }

        /// <summary>How much of one crop was opaque, kept so the two states can be compared.</summary>
        private readonly struct PlateCoverage
        {
            public readonly PlateRect Entry;
            public readonly float Fraction;

            public PlateCoverage(PlateRect entry, float fraction)
            {
                Entry = entry;
                Fraction = fraction;
            }
        }
    }
}
