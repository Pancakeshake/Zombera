// RebuildShirtShellItem.cs
// Replace the inbox Shirt_Shell.fbx with the newly exported master garment, then build the ITEM.
//
// WHY QueueClothing AND NOT QueueFittedGarment.
//   These are two different stage sets, not two settings on one.
//     Clothing      : Ingest -> ValidateRig -> EnsureFolderLayout -> BuildSlot -> AlignBindPoses
//                     -> BuildOverlay -> BuildRecipe -> BuildItem -> IconCapture -> Register -> Verify
//     FittedGarment : ... PrepMeshSource -> DecimateMesh -> FitToBody -> TransferWeights -> BuildFittedSlot ...
//   The second set IS the adjust/fitting pipeline, and it would REFUSE this input anyway: PrepMeshSource
//   rejects a rigged mesh by design ("two weighting paths for one asset is how the stale-weight failure
//   gets reintroduced"). Our shell arrives already rigged to the 153-bone UMA skeleton, already in metre
//   space with an identity transform, and already UV'd, so every job the fitting stages do is done.
//
// WHY OVERWRITE THE INBOX FILE IN PLACE.
//   Ingest copies the inbox file to <ItemFolder>/Model/<name>, so the inbox copy is only a staging area.
//   Writing the same PATH keeps the existing .meta, and therefore the GUID, so the already-registered
//   Shirt_Shell slot/overlay/recipe keep their identities and nothing that references them breaks.
//
// Run (queues an EditorJobQueue job; returns immediately):
//   unity command run_script --file AgentScripts/RebuildShirtShellItem.cs --entry RebuildShirtShellItem.Run --project-path A:\Zombera

using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RebuildShirtShellItem
{
    /// <summary>The garment exported from Master_with_UMA.blend (see docs/uma-shirt-shell-export.md).</summary>
    private const string NewFbx = @"A:\Zombera\master-shirt-export\Shirt_Shell.fbx";

    /// <summary>Where Ingest reads from. Overwriting this path preserves the .meta and its GUID.</summary>
    private const string InboxFbx = "Assets/00_Inbox/Models/Shirt_Shell/Shirt_Shell.fbx";

    private const string WardrobeSlot = "Chest";
    private const string ItemName = "Shirt_Shell";
    private const string SourceRace = "HumanMale";

    public static string Run()
    {
        if (!File.Exists(NewFbx))
            return "refused: new export not found: " + NewFbx;

        var projectRoot = Path.GetDirectoryName(Application.dataPath);
        if (string.IsNullOrEmpty(projectRoot))
            return "refused: could not resolve the project root from Application.dataPath";

        var inboxAbsolute = Path.Combine(projectRoot, InboxFbx.Replace('/', Path.DirectorySeparatorChar));
        var inboxDirectory = Path.GetDirectoryName(inboxAbsolute);
        if (!string.IsNullOrEmpty(inboxDirectory))
            Directory.CreateDirectory(inboxDirectory);

        var hadMeta = File.Exists(inboxAbsolute);
        File.Copy(NewFbx, inboxAbsolute, overwrite: true);
        AssetDatabase.Refresh();

        var bytes = new FileInfo(inboxAbsolute).Length;

        // QueueClothing validates wardrobeSlot/race/targetStage itself and refuses with a reason.
        var queued = UmaContentPipelineRunner.QueueClothing(
            InboxFbx, WardrobeSlot, ItemName, SourceRace, "Verify");

        return "copied " + bytes + " bytes -> " + InboxFbx
               + " (previous file present=" + hadMeta + ", meta preserved)"
               + "\nQueueClothing(" + ItemName + ", " + WardrobeSlot + ", " + SourceRace + ") -> " + queued;
    }
}
