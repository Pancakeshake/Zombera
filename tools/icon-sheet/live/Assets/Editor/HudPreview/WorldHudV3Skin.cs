#if UNITY_EDITOR
// WorldHudV3Skin.cs
//
// Applies the approved v3 HUD skin to the ONE prefab that owns the live world HUD. Nothing here touches a
// scene instance: World.unity and Quick Play.unity must never be opened or saved by this tool.
//
// TWO ENTRY POINTS, ONE CODE PATH. DryRun() loads the prefab in memory, computes every change and writes a
// report, then UnloadPrefabContents DISCARDS the edit. Apply() runs the same mapping, refuses to save if any
// sprite or node is missing, backs up the prefab TEXT first, and only then calls SaveAsPrefabAsset.
//
// IDEMPOTENT BY CONSTRUCTION. Every helper writes only when the value actually differs, so a second Apply
// reports zero changes and does not rewrite the asset. New nodes are found by name before they are created.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

namespace Zombera.Editor.HudPreview
{
    /// <summary>Rewires the existing WorldHUDCanvas nodes to the v3 sprites and layout.</summary>
    public static partial class WorldHudV3Skin
    {
        public const string PrefabPath = "Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab";
        public const string LayoutPath = "tools/icon-sheet/hud_layout.json";
        public const string SpriteFolder = "Assets/02_Shared/Art/UI/HudPreview/Sprites";
        public const string ArtifactFolder = "artifacts/icon-sheet/live";
        public const string DryRunFile = ArtifactFolder + "/dryrun_unity.txt";
        public const string ApplyFile = ArtifactFolder + "/apply.txt";
        public const string BackupFile = ArtifactFolder + "/WorldHUDCanvas.prefab.bak";

        /// <summary>Computes and reports the patch without saving anything.</summary>
        public static string DryRun()
        {
            return Run(save: false);
        }

        /// <summary>Applies the patch, backing up the prefab text first.</summary>
        public static string Apply()
        {
            return Run(save: true);
        }

        private static string Run(bool save)
        {
            var spec = WorldHudV3Layout.Load(Full(LayoutPath));
            if (spec == null)
                return Fail("could not read the v3 spec at " + LayoutPath, save);

            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            if (root == null)
                return Fail("could not load prefab at " + PrefabPath, save);

            try
            {
                var context = new PatchContext(root, spec);
                MapAll(context);

                var report = (save ? "MODE: APPLY\n" : "MODE: DRY RUN (not saved)\n") + BuildReport(context);
                if (!save)
                {
                    Write(DryRunFile, report);
                    return report;
                }

                if (context.Errors.Count > 0)
                {
                    report += "\nREFUSED TO SAVE: " + context.Errors.Count + " error(s) listed above.\n";
                    Write(ApplyFile, report);
                    return report;
                }

                if (context.Changes.Count == 0)
                {
                    report += "\nNo changes: the prefab already matches v3, so it was not rewritten.\n";
                    Write(ApplyFile, report);
                    return report;
                }

                BackupPrefab();
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out var saved);
                if (!saved)
                {
                    report += "\nERROR: PrefabUtility.SaveAsPrefabAsset reported failure.\n";
                    Write(ApplyFile, report);
                    return report;
                }

                report += "\n" + VerifySavedPrefab(context) + "\n";
                Write(ApplyFile, report);
                return report;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static string Fail(string message, bool save)
        {
            var text = "WorldHudV3Skin — FAILED\n" + message + "\n";
            Write(save ? ApplyFile : DryRunFile, text);
            return text;
        }

        private static string BuildReport(PatchContext context)
        {
            var builder = new StringBuilder(8192);
            builder.AppendLine("WorldHudV3Skin — " + (context.Changes.Count > 0 ? "changes" : "no changes"));
            builder.AppendLine("prefab: " + PrefabPath);
            builder.AppendLine("design: 1672x940 -> canvas 1920x1080 (sx=" + context.ScaleX.ToString("0.000000")
                               + ", sy=" + context.ScaleY.ToString("0.000000") + ")");
            builder.AppendLine("CanvasScaler: " + ScalerText(context) + " -> UNCHANGED");
            builder.AppendLine("changes: " + context.Changes.Count + "  created: " + context.Created.Count
                               + "  errors: " + context.Errors.Count + "  notes: " + context.Notes.Count);
            builder.AppendLine();
            builder.AppendLine("--- changes ---");
            foreach (var change in context.Changes) builder.AppendLine(change);
            if (context.Changes.Count == 0) builder.AppendLine("(none)");

            builder.AppendLine();
            builder.AppendLine("--- errors (block Apply) ---");
            if (context.Errors.Count == 0) builder.AppendLine("(none)");
            foreach (var error in context.Errors) builder.AppendLine(error);

            builder.AppendLine();
            builder.AppendLine("--- open items (do not block Apply) ---");
            if (context.Notes.Count == 0) builder.AppendLine("(none)");
            foreach (var note in context.Notes) builder.AppendLine(note);
            return builder.ToString();
        }

        private static string ScalerText(PatchContext context)
        {
            var scaler = context.Root.GetComponent<CanvasScaler>();
            return scaler == null
                ? "missing"
                : scaler.referenceResolution.x.ToString("0") + "x" + scaler.referenceResolution.y.ToString("0")
                  + " match " + scaler.matchWidthOrHeight.ToString("0.0");
        }

        private static void BackupPrefab()
        {
            var source = Full(PrefabPath);
            var destination = Full(BackupFile);
            Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? Full(ArtifactFolder));
            var text = File.ReadAllText(source);
            File.WriteAllText(destination, text, new UTF8Encoding(false));
        }

        internal static void Write(string projectRelative, string text)
        {
            var full = Full(projectRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(full) ?? Full(ArtifactFolder));
            File.WriteAllText(full, text, new UTF8Encoding(false));
        }

        internal static string Full(string projectRelative)
        {
            var root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            return Path.Combine(root, projectRelative.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
#endif
