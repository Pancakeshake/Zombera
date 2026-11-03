#if UNITY_EDITOR
// UmaOutfitSetRunner.cs
// Ship a MATCHED set of garments - the same outfit on both playable races - through the clothing
// pipeline in ONE editor job.
//
// WHY THIS EXISTS AT ALL, GIVEN QueueClothing AND ItemPipelineBatch.
//
// `QueueClothing` handles exactly one item per job, and `EditorJobQueue.TryBegin` REFUSES a second job
// rather than queueing it. Looping QueueClothing over a dozen garments therefore runs the first one and
// silently refuses the other eleven - the caller sees one success and eleven no-ops. `ItemPipelineBatch`
// solves that but routes by PRESET, and a wardrobe slot is not a preset: one inbox of eight garments
// needs six different categories (Chest, Legs, Feet, Helmet, Cape, Shoulders), and a preset carries one.
//
// So the category has to come from the manifest. That makes the manifest the unit of work, which is the
// right shape for this anyway: a male and a female garment are NOT two variants of one item, they are two
// items. The recipe's `Hides` are resolved against a specific race's base-recipe slot names, and the slot's
// bindposes are the race skeleton's, so `White_Shirt_M` and `White_Shirt_F` must be built separately with
// `sourceRace` set per row. Passing one race for the whole set would build female garments against the
// male skeleton and they would render at the wrong scale in the wrong place.
//
// MANIFEST FORMAT, one row per item, `#` for comments:
//     item|wardrobeSlot|sourceRace|absolutePathToFbx|absoluteTextureDirectory
//
// The same file is written by `scripts/blender/ExportOutfitSet.ps1`, so the Blender arguments and the
// pipeline inputs cannot drift apart - they come from one table.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Runs a manifest of clothing items through the pipeline inside a single editor job.</summary>
    public static class UmaOutfitSetRunner
    {
        public const string JobName = "uma-outfit-set";

        public const string ReportRelativePath = "artifacts/uma-content/outfit-set.txt";

        /// <summary>Where every item's model is copied before the pipeline reads it.</summary>
        public const string InboxRoot = "Assets/00_Inbox/Models";

        private const char FieldSeparator = '|';

        /// <summary>One manifest row, already validated. Nothing is re-read inside the job.</summary>
        private sealed class OutfitRow
        {
            public string Item;
            public string Slot;
            public string Race;
            public string ModelPath;
            public string TextureDirectory;
            public string InboxRelative;
        }

        /// <summary>
        ///     MCP/console entry point. Parses and validates the manifest BEFORE queueing, so a typo is
        ///     reported immediately instead of surfacing as a failed job several minutes later.
        /// </summary>
        public static string Queue(string manifestPath)
        {
            var rows = ReadManifest(manifestPath, out var problem);
            if (problem != null)
                return "refused: " + problem;

            var captured = rows;
            return EditorJobQueue.TryBegin(JobName, () => Run(captured), out var error)
                ? "queued: " + captured.Count + " item(s) from " + manifestPath
                : "refused: " + error;
        }

        /// <summary>Reads the last set report, returning an explanatory line rather than null when absent.</summary>
        public static string LastReport()
        {
            var path = UmaFolderUtility.ToAbsolute(ReportRelativePath);
            return File.Exists(path) ? File.ReadAllText(path) : "(no run yet - " + ReportRelativePath + ")";
        }

        // ------------------------------------------------------------------ manifest

        private static List<OutfitRow> ReadManifest(string manifestPath, out string problem)
        {
            problem = null;
            var rows = new List<OutfitRow>();

            if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath))
            {
                problem = "manifest not found: " + manifestPath;
                return rows;
            }

            var lines = File.ReadAllLines(manifestPath);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#')
                    continue;

                var parts = line.Split(FieldSeparator);
                if (parts.Length < 5)
                {
                    problem = "manifest line " + (i + 1) + " needs 5 fields (item|slot|race|fbx|textures): " + line;
                    return rows;
                }

                var row = new OutfitRow
                {
                    Item = parts[0].Trim(),
                    Slot = parts[1].Trim(),
                    Race = parts[2].Trim(),
                    ModelPath = parts[3].Trim(),
                    TextureDirectory = parts[4].Trim()
                };

                if (!File.Exists(row.ModelPath))
                {
                    problem = "line " + (i + 1) + ": model not found: " + row.ModelPath;
                    return rows;
                }

                if (!UmaContentPipelineRegistry.IsWardrobeSlotOnAllRaces(row.Slot, out var reason))
                {
                    problem = "line " + (i + 1) + ": wardrobe slot '" + row.Slot + "' " + reason;
                    return rows;
                }

                if (Array.IndexOf(UmaContentPipelineRegistry.PlayableRaces, row.Race) < 0)
                {
                    problem = "line " + (i + 1) + ": unknown race '" + row.Race + "'. Known: " +
                              string.Join(", ", UmaContentPipelineRegistry.PlayableRaces);
                    return rows;
                }

                // THE FIFTH FIELD GETS THE SAME REFUSAL AS THE MODEL PATH. Stage guards its copy with
                // Directory.Exists and falls through, so a typo'd directory stages the FBX, copies no textures and
                // still prints "staged ... textures=0" - then ImportSourceTextures finds no map and the garment
                // builds from generated flats on a green job. A field the output depends on must be checked where
                // the typo can still be reported as a refusal.
                if (string.IsNullOrEmpty(row.TextureDirectory) || !Directory.Exists(row.TextureDirectory))
                {
                    problem = "line " + (i + 1) + ": texture directory not found: '" + row.TextureDirectory + "'";
                    return rows;
                }

                if (Directory.GetFiles(row.TextureDirectory, "*.png", SearchOption.TopDirectoryOnly).Length == 0)
                {
                    problem = "line " + (i + 1) + ": texture directory holds no .png: " + row.TextureDirectory;
                    return rows;
                }

                row.InboxRelative = InboxRoot + "/" + row.Item + "/" + row.Item + ".fbx";
                rows.Add(row);
            }

            if (rows.Count == 0)
                problem = "manifest holds no items: " + manifestPath;

            return rows;
        }

        // ------------------------------------------------------------------ the job

        private static EditorJobResult Run(List<OutfitRow> rows)
        {
            var report = new StringBuilder();
            report.AppendLine("=== Outfit Set ===");
            report.AppendLine("items=" + rows.Count);
            report.AppendLine();

            // REFUSE IN PLAY MODE, for the same reason ItemPipelineBatch does: the slot builder saves a
            // temporary skinned prefab, which play mode blocks, and UMA reports that as 'CreateSlotData
            // returned null' - a message that names neither play mode nor the asset operation.
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                report.AppendLine("REFUSED: the editor is in play mode.");
                WriteReport(report.ToString());
                return EditorJobResult.Failure("refused: the editor is in play mode.", report.ToString());
            }

            var staged = Stage(rows, report);
            if (staged == 0)
            {
                WriteReport(report.ToString());
                return EditorJobResult.Failure("refused: no model could be staged into the inbox.",
                    report.ToString());
            }

            // ONE REFRESH FOR THE WHOLE SET, not one per item. Every copy above is a raw file write, so
            // nothing under Assets/ exists to the AssetDatabase until this call, and the Ingest stage's
            // LoadAssetAtPath would return null for all twelve.
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            report.AppendLine("AssetDatabase refreshed");
            report.AppendLine();

            var ok = 0;
            var failed = 0;
            var failures = new List<string>();

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                report.AppendLine("--- " + row.Slot + "/" + row.Item + " (" + row.Race + ") ---");

                // The whole point of one job: a single bad garment must not hide the eleven good ones
                // behind it, so a failure is recorded and the loop continues.
                var result = UmaContentPipelineRunner.RunOneItem(
                    UmaContentKind.Clothing, row.InboxRelative, row.Slot, row.Item, row.Race,
                    UmaContentStageId.Verify);

                if (result.Ok)
                {
                    ok++;
                    report.AppendLine("OK   " + result.Summary);
                    report.AppendLine("     folder=" + result.ItemFolder);
                }
                else
                {
                    failed++;
                    failures.Add(row.Item + ": " + result.Error);
                    report.AppendLine("FAILED " + result.Error);
                }

                report.AppendLine(result.Report);
            }

            report.AppendLine();
            report.AppendLine("=== summary ===");
            report.AppendLine("items=" + rows.Count + " ok=" + ok + " failed=" + failed);
            for (var i = 0; i < failures.Count; i++)
                report.AppendLine("  " + failures[i]);

            WriteReport(report.ToString());

            return failed == 0
                ? EditorJobResult.Success("outfit set: " + ok + " of " + rows.Count + " item(s) built")
                : EditorJobResult.Failure(failed + " of " + rows.Count + " item(s) failed.", report.ToString());
        }

        /// <summary>
        ///     Copies every model, its textures and its body-hide mask into the inbox.
        ///     <para>
        ///     TEXTURES GO TO TWO PLACES, and that is not belt-and-braces. <c>UmaOverlayTextures
        ///     .ImportSourceTextures</c> reads the INBOX folder only when <c>MeshSourcePath</c> is set, and
        ///     for a rigged clothing build it is deliberately null - so the resolver falls back to
        ///     <c>&lt;ItemFolder&gt;/Model</c>, which is where Ingest puts the mesh. Staging into the inbox
        ///     alone produced twelve garments with flat GENERATED albedo: measured in the build report, every
        ///     overlay read <c>[0] _BaseMap &lt;- generated '&lt;Item&gt;_Albedo_Mask'</c> while the 2048²
        ///     authored camo maps sat unused in the inbox. Both folders are written here so neither path can
        ///     be the one that was missed.
        ///     </para>
        ///     <para>
        ///     The body-hide mask follows the same two-folder rule for the same reason: the stage reads it
        ///     from <c>&lt;ItemFolder&gt;/Model</c>, and a manifest run that left it in the inbox alone would
        ///     make the item look listed-but-missing on the very next build.
        ///     </para>
        /// </summary>
        private static int Stage(List<OutfitRow> rows, StringBuilder report)
        {
            var projectRoot = Path.GetDirectoryName(Application.dataPath);
            if (string.IsNullOrEmpty(projectRoot))
            {
                report.AppendLine("no project root - Application.dataPath resolved to nothing");
                return 0;
            }

            var staged = 0;
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var absoluteInbox = Path.Combine(projectRoot,
                    row.InboxRelative.Replace('/', Path.DirectorySeparatorChar));
                var inboxFolder = Path.GetDirectoryName(absoluteInbox);
                if (string.IsNullOrEmpty(inboxFolder))
                    continue;

                Directory.CreateDirectory(inboxFolder);
                File.Copy(row.ModelPath, absoluteInbox, true);

                var modelRelative = UmaContentPipelineRegistry.ClothingItemFolder(row.Slot, row.Item) + "/Model";
                var absoluteModel = Path.Combine(projectRoot,
                    modelRelative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(absoluteModel);

                var textures = 0;
                if (!string.IsNullOrEmpty(row.TextureDirectory) && Directory.Exists(row.TextureDirectory))
                {
                    var files = Directory.GetFiles(row.TextureDirectory, "*.png", SearchOption.TopDirectoryOnly);
                    // Sorted, because ImportSourceTextures treats the first non-_normal/_metallic/_roughness
                    // file it meets as the albedo. Folder enumeration order is not guaranteed, so an
                    // unsorted copy makes which texture becomes the albedo depend on the filesystem.
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                    for (var f = 0; f < files.Length; f++)
                    {
                        var name = Path.GetFileName(files[f]);
                        File.Copy(files[f], Path.Combine(inboxFolder, name), true);
                        File.Copy(files[f], Path.Combine(absoluteModel, name), true);
                        textures++;
                    }
                }

                var bodyHide = UmaOutfitStaging.CopyBodyHide(
                    row.TextureDirectory, row.Item, inboxFolder, absoluteModel);

                report.AppendLine("staged " + row.Item + "  fbx=" + new FileInfo(absoluteInbox).Length
                                  + " bytes  textures=" + textures + "  bodyhide="
                                  + (bodyHide > 0 ? row.Item + UmaOutfitStaging.BodyHideSuffix : "(none)")
                                  + "  (inbox + " + modelRelative + ")");
                staged++;
            }

            return staged;
        }

        private static void WriteReport(string text)
        {
            try
            {
                var path = UmaFolderUtility.ToAbsolute(ReportRelativePath);
                var folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder))
                    Directory.CreateDirectory(folder);
                File.WriteAllText(path, text ?? string.Empty, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaOutfitSetRunner] could not write report: " + exception.Message);
            }
        }
    }
}
#endif
