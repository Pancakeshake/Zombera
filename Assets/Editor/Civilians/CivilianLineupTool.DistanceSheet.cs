#if UNITY_EDITOR
// CivilianLineupTool.DistanceSheet.cs
// THE SAME ROSTER, PHOTOGRAPHED FROM A GAME CAMERA INSTEAD OF A PORTRAIT CAMERA - and with it a different
// question: not "does this tier still look like a civilian at arm's length", but "how many pixels is it on a
// player's screen, and can a player tell the tiers apart at that size".
//
// WHY A SECOND MODE AND NOT A CHANGE TO THE FIRST. The portraits are framed at a 35 degree FOV and pulled
// close (FieldOfView in CivilianLineupTool.cs), which flatters the model. In game the same civilian is 186 px
// tall at 10 m, 62 px at 30 m, 31 px at 60 m and 15.5 px at 120 m, and a tier that is visibly worse at arm's
// length can be indistinguishable there. Both sets of images are true; they answer different questions, so
// the portrait path is NOT edited by this file - it calls BuildSlot, CleanupSlots and SaveRigIfChanged exactly
// as Run does, which is also what keeps the rig scene byte-identical between the two modes.
//
// THE CAMERA IS DELIBERATELY UNFLATTERING, and every choice is a reason rather than a taste:
//   * vertical FOV 60 - a third-person game FOV, against the portraits' 35;
//   * no pitch at all, at bounds.center.y - a straight horizontal look, so nothing is foreshortened away;
//   * on +Z, the character's front (+Z is the front: the reference rig's "front(+Z)" render is the one facing
//     the camera);
//   * centred horizontally on the MEASURED bounds, and that centring is asserted, not assumed;
//   * 1920x1080, so a pixel count is a number a player would actually see;
//   * the same flat green background, so the same non-background test measures it.
// The distance is CAMERA TO THE BOUNDS CENTRE - the body's middle - because measured from the model's surface
// it would differ per tier, and "10 m" has to mean one thing.
//
// THE EXPECTED HEIGHT IS COMPUTED AND THE MEASURED ONE IS REPORTED. They can disagree, and when they do the
// measurement is the truth: expected = screenHeight * worldHeight / (2 * distance * tan(fov/2)). The box is
// measured off the rendered pixels, and the run ASSERTS it is one character (no neighbour leaked in), that it
// is centred, and that it is within 0.5..1.8 of the expected height. A wrong number here is a failed run, not
// a number with a caveat - the same discipline the portrait path applies to its label.
//
// THE CONTROL FRAME STILL GATES THE RUN, and it runs through THIS camera at THIS resolution: the portrait
// tool's control frame is a different camera and cannot vouch for this one. Every slot is deactivated, exactly
// 0 non-background pixels are required, and only then is any model rendered. Neighbours are kept out by
// ACTIVATION, never by the layer: at 10 m this camera's frame is 20.5 m wide and comfortably contains the
// slots 2 m either side, which is finding 3 of CivilianLineupTool.cs restated for a wider lens.
//
// THE CROPS ARE NEAREST-NEIGHBOUR, BY WRITING PIXELS - see CivilianScreenPixels.cs. A bilinear scale would
// average neighbouring screen pixels and hide the aliasing that "is the decimation visible at this size" is a
// question about. The integer factor is picked per distance to land the crop around 500 px tall, and the factor
// and the crop size are reported rather than assumed.
//
// NOTHING IS WRITTEN EXCEPT THE RIG SCENE AND THE ARTEFACTS, and the scene only when this run changed it. The
// run's distance camera is TRANSIENT: it is destroyed before the before/after descriptions are compared, so an
// identical re-run writes nothing. Persisting it would put a camera at whichever distance ran last into
// NpcCreator.unity, which would be a lie for the next reader - that scene is a portrait rig.
//
// WHAT LANDS ON DISK: distance-sheet.png (rows = tiers, columns = distances, every cell a nearest-neighbour
// crop), distance-<tier>-<Nm>.png (one cell on its own), distance-<tier>-<Nm>-frame.png (the true-size
// 1920x1080 frame, i.e. what a player sees), and distance-sheet.txt (the table mapping cell -> tier ->
// distance -> pixel height, with the objective difference from Complete at the same distance).
//
// THIS FILE HOLDS THE RUN AND THE CAPTURE. The montage is in CivilianLineupTool.DistanceMontage.cs and the
// pixel arithmetic is in CivilianScreenPixels.cs, so no file here approaches AGENTS.md section 2's 500 lines.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    public static partial class CivilianLineupTool
    {
        /// <summary>A third-person game FOV. The portraits use 35, which is why they flatter the model.</summary>
        private const float DistanceFieldOfView = 60f;

        /// <summary>A player's frame. The pixel heights in the report are relative to THIS height.</summary>
        private const int DistanceWidth = 1920;
        private const int DistanceHeight = 1080;

        /// <summary>The crop's target height, and the clamps that keep one cell a sane PNG.</summary>
        private const int CropTargetHeight = 500;
        private const int CropMinScale = 1;
        private const int CropMaxScale = 32;
        private const int CropMarginMin = 2;
        private const int CropMarginMax = 8;

        /// <summary>Fixed name, so a camera left behind by a crashed run is adopted by name and removed.</summary>
        private const string DistanceCameraName = "DistanceCamera";

        private const string DistanceSheetName = "distance-sheet";
        private const string DistanceReportName = "distance-sheet.txt";

        /// <summary>The sampled distances, in metres, camera to bounds centre. Columns of the sheet, in order.</summary>
        private static readonly float[] Distances = { 10f, 30f, 60f, 120f };

        /// <summary>
        ///     The clear colour as the bytes the render target holds, so the measurement compares like with like:
        ///     the portrait path measures against exactly this value through CivilianScreenPixels.
        /// </summary>
        private static Color32 BackgroundBytes => (Color32)Background;

        /// <summary>
        ///     One (tier, distance) pair: what was rendered, what was measured, and the crop the sheet is built
        ///     from. <see cref="Crop" /> is kept in memory until the montage has placed it.
        /// </summary>
        private sealed class DistanceCell
        {
            public int Row, Column;
            public Slot Slot;
            public float Distance;

            /// <summary>The subject's box in GetPixels32 space (bottom-up), from the rendered frame.</summary>
            public RectInt Bounds;

            public int PixelCount, PixelHeight;
            public float ExpectedHeight;
            public string FullPath, CropPath;

            /// <summary>Objective difference from Complete at the same distance, as text for the table.</summary>
            public string Diff;

            public int Scale, CropWidth, CropHeight;
            public Color32[] Crop;
        }

        /// <summary>Everything one run owns, so the capture helpers need no out-parameters.</summary>
        private sealed class DistanceRun
        {
            public Scene Scene;
            public string Before = "";
            public int Layer;
            public GameObject CameraObject;
            public Camera Camera;

            // CivilianLineupTool.Slots and Distances are QUALIFIED because this type declares its own Slots: an
            // unqualified Slots here resolves to the instance field below and a field initializer cannot read one.
            public readonly List<Slot> Slots = new(CivilianLineupTool.Slots.Length);
            public readonly List<DistanceCell> Cells = new(CivilianLineupTool.Slots.Length * Distances.Length);

            /// <summary>Row 0's frame per distance - the baseline every other row is compared against.</summary>
            public readonly Color32[][] Baseline = new Color32[Distances.Length][];
        }

        /// <summary>
        ///     Queues the distance sheet: rows = tiers, columns = 10/30/60/120 m, through a 60 degree camera at
        ///     1920x1080. Returns "queued", or "refused: ..." when a job is already running.
        /// </summary>
        public static string QueueDistanceSheet() =>
            EditorJobQueue.TryBegin("civilian-distance-sheet", RunDistanceSheet, out var error)
                ? "queued"
                : "refused: " + error;

        private static EditorJobResult RunDistanceSheet()
        {
            var log = new StringBuilder();
            var run = new DistanceRun();
            var priorMode = RenderSettings.ambientMode;
            var priorLight = RenderSettings.ambientLight;
            log.AppendLine("CIVILIAN DISTANCE SHEET (game camera: " + DistanceFieldOfView + " deg vertical FOV, " +
                           DistanceWidth + "x" + DistanceHeight + ")");
            log.AppendLine("scene=" + ScenePath + " (additive; the active scene is never touched)");
            log.AppendLine("distance is camera to the character's bounds centre; row = tier, column = distance");
            try
            {
                var refusal = BeginDistanceRun(run, log);
                if (refusal != null) return Finish(log, refusal);

                var control = RunDistanceControlFrame(run, log);
                if (control != 0)
                    return Finish(log, "FAILED: the control frame is not empty (" + control +
                                       " non-background pixels through the " + DistanceFieldOfView +
                                       " deg camera). Something outside this tool is on layer " + run.Layer +
                                       ", so every size in this sheet would be measured against it.");

                CaptureAll(run, log);
                ComposeSheet(run, log); // a montage that cannot be built is logged, never fatal
                CleanupDistanceCamera(run);
                CleanupSlots(run.Slots);
                var saved = SaveRigIfChanged(run.Scene, run.Before, log);
                return DistanceVerdict(run, saved, log);
            }
            catch (Exception exception)
            {
                log.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                log.AppendLine(exception.StackTrace ?? "(no stack)");
                log.AppendLine("rig scene: NOT saved by a failed run, so a half-built rig cannot land on disk");
                return EditorJobResult.Failure(exception.Message, log.ToString());
            }
            finally
            {
                CleanupSlots(run.Slots); // idempotent; on the success path the models are already gone
                CleanupDistanceCamera(run);
                RenderSettings.ambientMode = priorMode;
                RenderSettings.ambientLight = priorLight;
                if (run.Scene.IsValid() && run.Scene.isLoaded) EditorSceneManager.CloseScene(run.Scene, true);
                WriteArtifact(DistanceReportName, new UTF8Encoding(false).GetBytes(log.ToString()));
            }
        }

        /// <summary>
        ///     Opens the rig scene and builds the roster exactly as the portrait run does - same slots, same
        ///     labels, same lights - then adds this run's distance camera. Returns a refusal string, or null when
        ///     the rig is ready to photograph.
        /// </summary>
        private static string BeginDistanceRun(DistanceRun run, StringBuilder log)
        {
            var busy = RefuseIfScenesBusy();
            if (busy != null) return busy;

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null) return "FAILED: no LegacyRuntime font, so the slot labels would be invisible.";

            run.Scene = OpenOrCreateScene(log);
            // BEFORE the first write to the scene: only a difference between this description and the one taken
            // after the characters are destroyed makes this run save anything. Same rule as the portrait path.
            run.Before = DescribeRig(run.Scene);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.6f, 0.6f, 0.6f);

            run.Layer = ResolveIsolationLayer(log);
            var rig = FindOrCreate(run.Scene, null, "PreviewRig");
            ConfigureLight(run.Scene, rig, "PreviewKey", new Color(1f, 0.97f, 0.92f), 1.4f, 20f, run.Layer);
            ConfigureLight(run.Scene, rig, "PreviewFill", new Color(0.75f, 0.82f, 1f), 0.45f, 210f, run.Layer);
            log.AppendLine("rig: the portrait rig (one camera and one label per slot, 2 lights), layer " + run.Layer);
            log.AppendLine("     the per-slot cameras are built but NOT rendered by this mode\n");

            for (var i = 0; i < Slots.Length; i++)
            {
                // Registered BEFORE it is built, so a slot that throws on its way up is still cleaned up by the
                // finally above instead of leaving a model in a scene that may be about to be saved.
                var slot = new Slot { Spec = Slots[i] };
                run.Slots.Add(slot);
                BuildSlot(slot, i, run.Scene, rig, run.Layer, font, log);
            }

            CreateDistanceCamera(run, log);
            return null;
        }

        /// <summary>
        ///     Mirrors the portrait run's guard DELIBERATELY rather than editing the proven path, and it fails
        ///     closed for the same two reasons: a dirty scene would be dirtied further, and an already-open rig
        ///     scene would be a SECOND copy of the roster, each of which would photograph the other's model.
        /// </summary>
        private static string RefuseIfScenesBusy()
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var open = SceneManager.GetSceneAt(i);
                if (open.isDirty) return "REFUSED: scene '" + open.name + "' is dirty.";
                if (open.path == ScenePath) return "REFUSED: the rig scene is already open.";
            }

            return null;
        }

        /// <summary>
        ///     THE ISOLATION. Exactly one slot's model is active and every label is off. Labels are off because a
        ///     label above the head would be measured as character pixels - and at 10 m it is bigger than the
        ///     character. Passing null deactivates everything, which is the control-frame state.
        /// </summary>
        private static void ActivateOnly(List<Slot> slots, Slot active)
        {
            for (var i = 0; i < slots.Count; i++)
            {
                slots[i].Subject.gameObject.SetActive(slots[i] == active);
                slots[i].Label.gameObject.SetActive(false);
            }
        }

        /// <summary>One frame per (tier, distance), in roster order then ascending distance.</summary>
        private static void CaptureAll(DistanceRun run, StringBuilder log)
        {
            for (var row = 0; row < run.Slots.Count; row++)
            {
                for (var column = 0; column < Distances.Length; column++)
                {
                    var cell = new DistanceCell
                    {
                        Row = row,
                        Column = column,
                        Slot = run.Slots[row],
                        Distance = Distances[column]
                    };
                    CaptureCell(run, cell, log);
                    run.Cells.Add(cell);
                }
            }

            // The baseline frames were only needed until the last row was photographed; the montage wants ~20 MB
            // of its own and PNG encoding wants more, so they are released before either runs.
            Array.Clear(run.Baseline, 0, run.Baseline.Length);
        }

        /// <summary>
        ///     Photographs ONE (tier, distance) pair: only that slot's model is active, the camera is aimed for
        ///     that distance, and the frame is MEASURED and asserted before anything is written to disk.
        /// </summary>
        private static void CaptureCell(DistanceRun run, DistanceCell cell, StringBuilder log)
        {
            ActivateOnly(run.Slots, cell.Slot);
            AimAt(run.Camera, cell.Slot.Bounds.center, cell.Distance);
            var pixels = RenderDistanceFrame(run.Camera);
            ActivateOnly(run.Slots, null);

            cell.ExpectedHeight = ExpectedPixelHeight(cell.Slot.Bounds.size.y, cell.Distance);
            if (!CivilianScreenPixels.TryMeasure(pixels, DistanceWidth, DistanceHeight, BackgroundBytes,
                    out var bounds, out var count))
                throw new InvalidOperationException(CellName(cell) + " drew nothing, so there is no size to report");

            cell.Bounds = bounds;
            cell.PixelCount = count;
            cell.PixelHeight = bounds.height;
            AssertOneCharacter(cell);

            cell.FullPath = WritePng(CellName(cell) + "-frame.png", pixels, DistanceWidth, DistanceHeight);
            WriteCrop(cell, pixels);
            MeasureDifference(run, cell, pixels);
            log.AppendLine(CellText(cell));
        }

        /// <summary>The projected height: a 1080 px screen and a VERTICAL field of view, which is what Unity takes.</summary>
        private static float ExpectedPixelHeight(float worldHeight, float distance) =>
            DistanceHeight * worldHeight / (2f * distance * Mathf.Tan(DistanceFieldOfView * 0.5f * Mathf.Deg2Rad));

        /// <summary>
        ///     Fails the run rather than reporting a number that is not one character: a box more than a quarter of
        ///     the frame wide means a neighbour got in, an off-centre box means the camera aim is wrong, and a
        ///     height far from the projection means the frame is not the size it claims to be.
        /// </summary>
        private static void AssertOneCharacter(DistanceCell cell)
        {
            var name = CellName(cell);
            if (cell.Bounds.width > DistanceWidth / 4)
                throw new InvalidOperationException(name + ": " + cell.Bounds.width +
                                                    " px wide, so more than one character is in the frame");

            var centreError = Mathf.Abs(cell.Bounds.center.x - DistanceWidth * 0.5f);
            if (centreError > DistanceWidth * 0.03f)
                throw new InvalidOperationException(name + ": the subject's centre is " +
                                                    centreError.ToString("F1") + " px off the frame centre");

            var ratio = cell.Bounds.height / cell.ExpectedHeight;
            if (ratio < 0.5f || ratio > 1.8f)
                throw new InvalidOperationException(name + ": measured " + cell.Bounds.height +
                                                    " px tall against an expected " +
                                                    cell.ExpectedHeight.ToString("F1") + " px");
        }

        /// <summary>
        ///     Crops the measured box with a small margin and upscales it by an INTEGER factor chosen so the crop
        ///     lands around <see cref="CropTargetHeight" /> tall. Nearest-neighbour by construction - see
        ///     CivilianScreenPixels.CropAndUpscale - so the pixels judged are the pixels rendered.
        /// </summary>
        private static void WriteCrop(DistanceCell cell, Color32[] pixels)
        {
            var margin = Mathf.Clamp(cell.Bounds.height / 20, CropMarginMin, CropMarginMax);
            var region = CivilianScreenPixels.Expand(cell.Bounds, margin, DistanceWidth, DistanceHeight);
            cell.Scale = Mathf.Clamp(Mathf.RoundToInt(CropTargetHeight / (float)region.height), CropMinScale,
                CropMaxScale);
            cell.Crop = CivilianScreenPixels.CropAndUpscale(pixels, DistanceWidth, region, cell.Scale,
                out var width, out var height);
            cell.CropWidth = width;
            cell.CropHeight = height;
            cell.CropPath = WritePng(CellName(cell) + ".png", cell.Crop, cell.CropWidth, cell.CropHeight);
            if (cell.CropPath == null) throw new InvalidOperationException(CellName(cell) + ": no crop was written");
        }

        /// <summary>
        ///     The objective half of "is the decimation visible at this size": how many of the subject's pixels
        ///     differ from Complete's frame at the SAME distance. Sub-pixel framing is included - each tier is
        ///     centred on its own measured bounds, which differ by millimetres - so this is an upper bound on what
        ///     a player would notice, not a lower one, and the table says so.
        /// </summary>
        private static void MeasureDifference(DistanceRun run, DistanceCell cell, Color32[] pixels)
        {
            if (cell.Row == 0)
            {
                run.Baseline[cell.Column] = pixels;
                cell.Diff = "baseline";
                return;
            }

            cell.Diff = CivilianScreenPixels.TryCompare(pixels, run.Baseline[cell.Column], BackgroundBytes,
                out var differing, out var union, out var maxDelta)
                ? differing + "/" + union + " px = " + PercentOf(differing, union) + ", max channel delta " + maxDelta
                : "NOT COMPARED (frame sizes differ)";
        }

        /// <summary>Composes the sheet, and never fails the run: the individual crops exist and are deliverable.</summary>
        private static void ComposeSheet(DistanceRun run, StringBuilder log)
        {
            var path = TryComposeDistanceSheet(run.Cells, run.Slots.Count, Distances.Length, out var error);
            log.AppendLine(path != null
                ? "\nsheet: " + path + " (rows = tiers, columns = distances, nearest-neighbour crops)"
                : "\nsheet: NOT COMPOSED (" + error +
                  ") - the individual distance-*.png crops are written and are the deliverable");
        }

        /// <summary>Safe as a file name and unambiguous as a mapping: distance-Decimated-1000-t-120m.png.</summary>
        private static string CellName(DistanceCell cell) =>
            DistanceSheetName + "-" + Sanitize(cell.Slot.Spec.Label) + "-" + (int)cell.Distance + "m";

        private static string CellText(DistanceCell cell) =>
            "  " + CellName(cell) + ": measured " + cell.PixelHeight + " px tall (" +
            cell.ExpectedHeight.ToString("F1") + " px expected, " +
            PercentOf(cell.PixelHeight, DistanceHeight) + " of " + DistanceHeight + "), covered " + cell.PixelCount +
            " px in a bbox " + cell.Bounds.width + "x" + cell.Bounds.height + " at " +
            cell.Bounds.center.x.ToString("F0") + "," + cell.Bounds.center.y.ToString("F0") + ", crop x" +
            cell.Scale + " -> " + cell.CropWidth + "x" + cell.CropHeight + ", " + cell.Diff;

        /// <summary>The table row: cell -> tier -> distance -> pixel height, plus the files that show it.</summary>
        private static string CellRow(DistanceCell cell) =>
            "cell(" + cell.Row + "," + cell.Column + ") | " + cell.Slot.Spec.Label + " | " + cell.Slot.Vertices +
            " v | " + cell.Slot.Triangles + " t | " + (int)cell.Distance + " m | " + cell.PixelHeight + " px | " +
            PercentOf(cell.PixelHeight, DistanceHeight) + " | " + cell.ExpectedHeight.ToString("F1") + " px | x" +
            cell.Scale + " | " + cell.CropWidth + "x" + cell.CropHeight + " | " +
            (cell.CropPath != null ? Path.GetFileName(cell.CropPath) : "NO CROP") + " | " +
            (cell.FullPath != null ? Path.GetFileName(cell.FullPath) : "NO FRAME") + " | " + cell.Diff;

        private static string PercentOf(int part, int whole) =>
            whole == 0 ? "0.0%" : (100f * part / whole).ToString("F1") + "%";

        /// <summary>The report's own table. Written even by a failed run, which is why it is in the finally path.</summary>
        private static EditorJobResult DistanceVerdict(DistanceRun run, bool saved, StringBuilder log)
        {
            log.AppendLine("\n--- distance sheet ---");
            log.AppendLine("layout: rows = tiers in roster order (" + string.Join(", ", Labels()) + ")");
            log.AppendLine("        columns = distances (" + string.Join(", ", DistanceTags()) + ")");
            log.AppendLine("screenPx = the subject's measured height in the 1920x1080 frame; % = of " + DistanceHeight);
            log.AppendLine("diff = pixels differing from Complete at the same distance, over the union of the two " +
                           "subjects' pixels (sub-pixel framing differences are included, so it is an upper bound)");
            log.AppendLine("cell(r,c) | tier | verts | tris | distance | screenPx | % | expected | cropScale | cropPx | crop | frame | diff");
            for (var i = 0; i < run.Cells.Count; i++) log.AppendLine(CellRow(run.Cells[i]));

            log.AppendLine("\nverdict: read ACROSS a row to follow one tier at every distance, and DOWN a column to " +
                           "compare the tiers at one distance - the nearest-neighbour crops are what the sizes look " +
                           "like, and the diff column is the objective upper bound on how much they differ.");
            log.AppendLine(saved
                ? "rigSceneSaved=" + ScenePath + " (open it to inspect the portrait rig in 3D)"
                : "rigSceneSaved=no (the rig already matched this roster, so nothing was written)");
            return Finish(log, "OK: control clean and " + run.Cells.Count + " captures written. Read " +
                               DistanceSheetName + ".png and " + DistanceReportName + ".", success: true);
        }

        private static string[] Labels()
        {
            var labels = new string[Slots.Length];
            for (var i = 0; i < Slots.Length; i++) labels[i] = Slots[i].Label;
            return labels;
        }

        private static string[] DistanceTags()
        {
            var tags = new string[Distances.Length];
            for (var i = 0; i < Distances.Length; i++) tags[i] = (int)Distances[i] + " m";
            return tags;
        }

        [MenuItem("Zombera/Content/Render Civilian Distance Sheet (60 deg game camera, 10/30/60/120 m)",
            priority = 1106)]
        private static void MenuDistanceSheet()
        {
            if (QueueDistanceSheet() == "queued") return;

            Debug.LogWarning("[CivilianLineupTool] refused; another job is running.");
        }
    }
}
#endif
