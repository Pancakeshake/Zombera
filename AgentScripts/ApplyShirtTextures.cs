// ApplyShirtTextures.cs
// Ship Shirt_Shell's export - mesh AND any textures beside it - then rebuild the item.
//
// WHY A SIBLING OF ApplyPantsTextures RATHER THAN A FLAG ON IT. The two items differ in exactly two
// constants (wardrobe slot and folder) and the rest is the same chain: copy the FBX into the inbox, copy
// the staged PNGs beside it and into <ItemFolder>/Model, refresh, queue. Generalising the pair into one
// parameterised script is the right eventual shape; duplicating it once, with the shared reasoning already
// recorded on the pants side, is what keeps this change small and reviewable.
//
// The Shirt_White material currently has NO image texture nodes, so the export stages nothing and this
// copies zero PNGs - which is correct, not a failure. The script reports the count either way.
//
// Run:
//   unity command run_script --file AgentScripts/ApplyShirtTextures.cs --entry ApplyShirtTextures.Run --project-path A:\Zombera

using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ApplyShirtTextures
{
    private const string PathFile = @"A:\Zombera\AgentScripts\shirt-textures.path";
    private const string WardrobeSlot = "Chest";
    private const string ItemName = "Shirt_Shell";
    private const string SourceRace = "HumanMale";
    private const string InboxFbx = "Assets/00_Inbox/Models/Shirt_Shell/Shirt_Shell.fbx";
    private const string NewFbx = @"A:\Zombera\master-shirt-export\Shirt_Shell.fbx";

    public static string Run()
    {
        if (!File.Exists(NewFbx))
            return "refused: export not found: " + NewFbx;

        var projectRoot = Path.GetDirectoryName(Application.dataPath);
        if (string.IsNullOrEmpty(projectRoot))
            return "refused: no project root";

        var absoluteInbox = Path.Combine(projectRoot, InboxFbx.Replace('/', Path.DirectorySeparatorChar));
        var inboxFolder = Path.GetDirectoryName(absoluteInbox);
        if (!string.IsNullOrEmpty(inboxFolder))
            Directory.CreateDirectory(inboxFolder);
        File.Copy(NewFbx, absoluteInbox, true);
        var fbxBytes = new FileInfo(absoluteInbox).Length;

        var itemFolder = UmaContentPipelineRegistry.ClothingItemFolder(WardrobeSlot, ItemName);
        var modelFolder = itemFolder + "/Model";
        var absoluteModel = Path.Combine(projectRoot, modelFolder.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(absoluteModel);

        var copied = 0;
        var textures = string.Empty;
        if (File.Exists(PathFile))
        {
            textures = File.ReadAllText(PathFile).Trim();
        }

        if (!string.IsNullOrEmpty(textures) && Directory.Exists(textures))
        {
            var files = Directory.GetFiles(textures, "*.png", SearchOption.TopDirectoryOnly);
            System.Array.Sort(files, System.StringComparer.OrdinalIgnoreCase);
            var destinations = new[] { absoluteModel, inboxFolder };
            for (var i = 0; i < files.Length; i++)
            {
                for (var d = 0; d < destinations.Length; d++)
                {
                    if (string.IsNullOrEmpty(destinations[d]))
                        continue;
                    File.Copy(files[i], Path.Combine(destinations[d], Path.GetFileName(files[i])), true);
                    copied++;
                }
            }
        }

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var queued = UmaContentPipelineRunner.QueueClothing(
            InboxFbx, WardrobeSlot, ItemName, SourceRace, "Verify");

        return "copied " + fbxBytes + " bytes -> " + InboxFbx
               + "\n copied " + copied + " texture file(s)"
               + "\nQueueClothing(" + ItemName + ", " + WardrobeSlot + ") -> " + queued;
    }
}
