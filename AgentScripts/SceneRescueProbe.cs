// SceneRescueProbe.cs
// NON-DESTRUCTIVE check before a play run: is the open dirty scene actually holding changes that are
// not already on disk?
//
// It writes a COPY of each dirty open scene to artifacts/scene-backup/ and compares its SHA-256 with the
// scene asset on disk. Identical hashes mean the dirty flag holds nothing that would be lost, so clearing
// it in memory costs nothing. Different hashes mean real unsaved work exists and the copy IS the backup.
//
// It never saves an open scene in place and never changes a scene's path.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class SceneRescueProbe
{
    private const string BackupFolder = "artifacts/scene-backup";

    /// <summary>Writes a copy of every dirty open scene and reports whether it differs from the asset on disk.</summary>
    public static string BackupDirtyScenes()
    {
        var report = new StringBuilder();
        report.AppendLine("OPEN-SCENE DIRTINESS CHECK");
        report.AppendLine("utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        report.AppendLine("isPlaying=" + Application.isPlaying);
        report.AppendLine();

        var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        var backupRoot = Path.Combine(projectRoot, BackupFolder);
        Directory.CreateDirectory(backupRoot);

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var seen = new List<string>();

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.IsValid()) continue;

            report.AppendLine("scene '" + scene.name + "' path='" + scene.path + "' dirty=" + scene.isDirty +
                              " roots=" + (scene.isLoaded ? scene.rootCount : 0));

            seen.Add(scene.path);

            if (!scene.isDirty || string.IsNullOrEmpty(scene.path))
            {
                report.AppendLine("  skipped (clean, or has no asset path)");
                continue;
            }

            AppendComparison(report, scene, backupRoot, stamp);
        }

        report.AppendLine();
        report.AppendLine("active='" + SceneManager.GetActiveScene().name + "'");

        var notes = Path.Combine(backupRoot, "latest.txt");
        File.WriteAllText(notes, report.ToString(), new UTF8Encoding(false));

        return report.ToString();
    }

    private static void AppendComparison(StringBuilder report, Scene scene, string backupRoot, string stamp)
    {
        var assetPath = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), scene.path);
        var safeName = scene.name.Replace(' ', '-');
        var backupPath = Path.Combine(backupRoot, safeName + "-" + stamp + ".unity");

        bool saved;
        string error = null;

        try
        {
            // saveAsCopy: true writes the copy WITHOUT reassigning the scene's own path and without clearing
            // its dirty flag - so an open scene is left exactly as it was found.
            saved = EditorSceneManager.SaveScene(scene, backupPath, true);
        }
        catch (Exception exception)
        {
            saved = false;
            error = exception.GetType().Name + ": " + exception.Message;
        }

        if (!saved)
        {
            report.AppendLine("  BACKUP FAILED: " + (error ?? "SaveScene returned false"));
            report.AppendLine("  => treat this scene as holding unsaved work that could NOT be backed up.");
            return;
        }

        var backupHash = Hash(backupPath);
        var diskHash = File.Exists(assetPath) ? Hash(assetPath) : "<file missing>";
        var identical = string.Equals(backupHash, diskHash, StringComparison.Ordinal);

        report.AppendLine("  backup=" + backupPath);
        report.AppendLine("  backupSha256=" + backupHash);
        report.AppendLine("  diskSha256  =" + diskHash);
        report.AppendLine("  identicalToDisk=" + identical);
        report.AppendLine(identical
            ? "  => the dirty flag holds NO delta; discarding it in memory loses nothing."
            : "  => REAL unsaved delta. The backup above is the only copy of it.");
    }

    private static string Hash(string path)
    {
        if (!File.Exists(path)) return "<missing>";

        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();

        var hash = sha.ComputeHash(stream);
        var text = new StringBuilder(hash.Length * 2);

        foreach (var value in hash) text.Append(value.ToString("x2", CultureInfo.InvariantCulture));

        return text.ToString();
    }

    /// <summary>Leaves play mode, then clears dirty flags in memory and opens Boot single-mode.</summary>
    public static string StopPlayAndOpenBoot()
    {
        if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;

        return "isPlaying=" + EditorApplication.isPlaying + " | " + ClearDirtinessAndOpenBoot();
    }

    /// <summary>
    ///     Clears the dirty flag IN MEMORY (never saves) on every open scene and opens Boot single-mode, so
    ///     PlayTestHarness can arm.
    /// </summary>
    /// <remarks>
    ///     Clearing the flag is not what discards the unsaved changes - opening Boot in Single mode is, because
    ///     it unloads the other scenes. Do not call this unless a copy of every dirty scene already exists on
    ///     disk; run BackupDirtyScenes first and check identicalToDisk.
    /// </remarks>
    public static string ClearDirtinessAndOpenBoot()
    {
        const string bootPath = "Assets/00_Scenes/00_Game/Boot.unity";

        var cleared = SceneDirtiness.ClearForTests("region-phase2: play runs (dirty scenes backed up first)");

        var boot = EditorSceneManager.OpenScene(bootPath, OpenSceneMode.Single);
        if (!boot.IsValid()) return "FAILED: could not open " + bootPath;

        return "dirtyFlagsCleared=" + cleared + " openScenes=" + SceneManager.sceneCount +
               " active='" + SceneManager.GetActiveScene().name + "' dirty=" + boot.isDirty;
    }
}
