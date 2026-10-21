// ShipGarmentQueue.cs
// Ship the exported garments through the clothing pipeline ONE AT A TIME, driven by AgentScripts/garments.txt.
//
// WHY A QUEUE AND NOT A LOOP. `EditorJobQueue` REFUSES a second job rather than queueing it, so shipping
// five items cannot be one call that fires five QueueClothing invocations - four would be rejected and the
// caller would see one success and four silent no-ops. Each call here ships exactly one item, records it
// with a marker file, and returns; the caller loops until "ALL SHIPPED", waiting on the job file between
// calls. That keeps the one-job-at-a-time contract intact and makes progress observable from the filesystem.
//
// Config format, one line per item:  itemName|wardrobeSlot|exportFbxAbsolutePath|textureDir
//
// Run:
//   unity command run_script --file AgentScripts/ShipGarmentQueue.cs --entry ShipGarmentQueue.Run --project-path A:\Zombera
//   unity command run_script --file AgentScripts/ShipGarmentQueue.cs --entry ShipGarmentQueue.Reset --project-path A:\Zombera

using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ShipGarmentQueue
{
    private const string ConfigPath = @"A:\Zombera\AgentScripts\garments.txt";
    private const string MarkerFolder = @"A:\Zombera\AgentScripts\.shipped";
    private const string SourceRace = "HumanMale";

    public static string Reset()
    {
        if (Directory.Exists(MarkerFolder))
            Directory.Delete(MarkerFolder, true);
        return "markers cleared";
    }

    public static string Run()
    {
        if (!File.Exists(ConfigPath))
            return "refused: missing " + ConfigPath;

        var lines = File.ReadAllLines(ConfigPath);
        var all = new System.Collections.Generic.List<string[]>();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("#"))
                continue;
            var parts = line.Split('|');
            if (parts.Length < 4)
                return "refused: bad config line " + (i + 1) + ": " + line;
            all.Add(parts);
        }

        Directory.CreateDirectory(MarkerFolder);

        for (var i = 0; i < all.Count; i++)
        {
            var item = all[i][0];
            var slot = all[i][1];
            var export = all[i][2];
            var textures = all[i][3];
            var marker = Path.Combine(MarkerFolder, item + ".done");

            if (File.Exists(marker))
                continue;

            return Ship(item, slot, export, textures, marker, i + 1, all.Count);
        }

        return "ALL SHIPPED (" + all.Count + " item(s))";
    }

    private static string Ship(string item, string slot, string export, string textures, string marker,
        int index, int total)
    {
        if (!File.Exists(export))
            return "refused: export not found for " + item + ": " + export;

        var projectRoot = Path.GetDirectoryName(Application.dataPath);
        if (string.IsNullOrEmpty(projectRoot))
            return "refused: no project root";

        var inboxRelative = "Assets/00_Inbox/Models/" + item + "/" + item + ".fbx";
        var absoluteInbox = Path.Combine(projectRoot, inboxRelative.Replace('/', Path.DirectorySeparatorChar));
        var inboxFolder = Path.GetDirectoryName(absoluteInbox);
        if (!string.IsNullOrEmpty(inboxFolder))
            Directory.CreateDirectory(inboxFolder);
        File.Copy(export, absoluteInbox, true);
        var bytes = new FileInfo(absoluteInbox).Length;

        var modelFolder = UmaContentPipelineRegistry.ClothingItemFolder(slot, item) + "/Model";
        var absoluteModel = Path.Combine(projectRoot, modelFolder.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(absoluteModel);

        var copied = 0;
        if (!string.IsNullOrEmpty(textures) && Directory.Exists(textures))
        {
            var files = Directory.GetFiles(textures, "*.png", SearchOption.TopDirectoryOnly);
            System.Array.Sort(files, System.StringComparer.OrdinalIgnoreCase);
            for (var f = 0; f < files.Length; f++)
            {
                File.Copy(files[f], Path.Combine(absoluteModel, Path.GetFileName(files[f])), true);
                if (!string.IsNullOrEmpty(inboxFolder))
                    File.Copy(files[f], Path.Combine(inboxFolder, Path.GetFileName(files[f])), true);
                copied++;
            }
        }

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var queued = UmaContentPipelineRunner.QueueClothing(inboxRelative, slot, item, SourceRace, "Verify");
        File.WriteAllText(marker, queued);

        return "QUEUED " + item + " " + index + "/" + total + "  slot=" + slot
               + "  fbx=" + bytes + " bytes  textures=" + copied + "\n  " + queued;
    }
}
