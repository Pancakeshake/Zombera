// RepointBuildingCatalog.cs — makes ONE catalog authoritative for the world build.
//
// Repoints CityAreaRuntimeConfig.buildingCatalog (all copies) at the generated
// Assets/Resources/World/StreamedCityCatalog.asset, then retires the dead
// Assets/02_Shared/ScriptableObjects/StreamedCityCatalog.asset by copying it OUT of Assets/ (recoverable) and
// deleting the project copy, so nothing can be wired into a catalog whose building references no longer resolve.
//
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.City;

public static class RepointBuildingCatalog
{
    private const string NewCatalogPath = "Assets/Resources/World/StreamedCityCatalog.asset";
    private const string StaleCatalogPath = "Assets/02_Shared/ScriptableObjects/StreamedCityCatalog.asset";
    private const string BackupFolder = "artifacts/backup";

    private static readonly string[] ConfigPaths =
    {
        "Assets/02_Shared/ScriptableObjects/World/City/CityAreaRuntimeConfig.asset",
        "Assets/02_Shared/ScriptableObjects/CityAreaRuntimeConfig.asset",
        "Assets/Resources/World/CityAreaRuntimeConfig.asset"
    };

    public static object Run()
    {
        var builder = new StringBuilder();

        var newCatalog = AssetDatabase.LoadAssetAtPath<StreamedCityCatalog>(NewCatalogPath);
        if (newCatalog == null)
        {
            builder.AppendLine("ABORT: new catalog not found at " + NewCatalogPath);
            return builder.ToString();
        }

        builder.AppendLine("authoritative catalog: " + NewCatalogPath +
                           " entries=" + newCatalog.Entries.Count);
        builder.AppendLine();

        var changed = 0;

        for (var i = 0; i < ConfigPaths.Length; i++)
        {
            var path = ConfigPaths[i];
            var config = AssetDatabase.LoadAssetAtPath<CityAreaRuntimeConfig>(path);
            if (config == null)
            {
                builder.AppendLine("  MISSING config: " + path);
                continue;
            }

            var serialized = new SerializedObject(config);
            var property = serialized.FindProperty("buildingCatalog");
            if (property == null)
            {
                builder.AppendLine("  no 'buildingCatalog' field on " + path);
                continue;
            }

            var current = property.objectReferenceValue;
            var currentPath = current != null ? AssetDatabase.GetAssetPath(current) : "(null)";

            if (currentPath == NewCatalogPath)
            {
                builder.AppendLine("  already correct: " + path);
                continue;
            }

            property.objectReferenceValue = newCatalog;
            serialized.ApplyModifiedProperties();
            EditorUtility.SetDirty(config);

            changed++;
            builder.AppendLine("  repointed: " + path + "\n      from " + currentPath + "\n      to   " + NewCatalogPath);
        }

        AssetDatabase.SaveAssets();

        builder.AppendLine();
        builder.AppendLine("changed=" + changed);

        // Verify by reloading, so the report is what is ON DISK rather than what was in memory.
        builder.AppendLine("--- verification ---");
        var anyStillStale = false;

        for (var i = 0; i < ConfigPaths.Length; i++)
        {
            var config = AssetDatabase.LoadAssetAtPath<CityAreaRuntimeConfig>(ConfigPaths[i]);
            if (config == null) continue;

            var reference = new SerializedObject(config).FindProperty("buildingCatalog")?.objectReferenceValue;
            var resolvedPath = reference != null ? AssetDatabase.GetAssetPath(reference) : "(null)";

            builder.AppendLine("  " + Path.GetFileName(ConfigPaths[i]) + " [" +
                               Path.GetDirectoryName(ConfigPaths[i]) + "] -> " + resolvedPath);

            if (resolvedPath == StaleCatalogPath)
                anyStillStale = true;
        }

        if (anyStillStale)
        {
            builder.AppendLine("NOT retiring the stale catalog: a config still references it.");
            return builder.ToString();
        }

        builder.AppendLine();
        builder.AppendLine(RetireStaleCatalog());
        return builder.ToString();
    }

    /// <summary>
    ///     Removes the dead catalog from the project, keeping a copy under artifacts/ so this is reversible.
    /// </summary>
    /// <remarks>
    ///     DELETED RATHER THAN LEFT IN PLACE, because a catalog whose every building reference is dangling can
    ///     only mislead: running any tool against it succeeds, reports numbers, and wires nothing that can be
    ///     placed. The copy is taken first so the action is recoverable without a VCS round trip.
    /// </remarks>
    private static string RetireStaleCatalog()
    {
        if (AssetDatabase.LoadAssetAtPath<StreamedCityCatalog>(StaleCatalogPath) == null)
            return "stale catalog already absent";

        try
        {
            var root = Directory.GetParent(Application.dataPath);
            var basePath = root != null ? root.FullName : Application.dataPath;
            var folder = Path.Combine(basePath, BackupFolder.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(folder);

            var source = Path.Combine(basePath, StaleCatalogPath.Replace('/', Path.DirectorySeparatorChar));
            var destination = Path.Combine(folder,
                Path.GetFileNameWithoutExtension(StaleCatalogPath) + "-retired-" +
                DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".asset");

            File.Copy(source, destination, false);

            if (!AssetDatabase.DeleteAsset(StaleCatalogPath))
                return "backed up to " + destination + " but DeleteAsset FAILED";

            return "stale catalog retired; backup at " + destination;
        }
        catch (Exception exception)
        {
            return "could not retire stale catalog: " + exception.GetType().Name + ": " + exception.Message;
        }
    }
}
