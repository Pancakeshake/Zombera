// RebuildPantsShellItem.cs
// Build Pants_Shell (exported from Master_with_UMA.blend) as a Legs wardrobe item.
//
// WHY Legs AND NOT Chest: the wardrobe slot decides two things beyond the folder - the equipment mapping,
// and which body slots get hidden. `UmaContentPipelineRegistry.BodySlotFragmentsToHide("Legs")` returns
// ["Legs"], which resolves to MaleLegs, and that is correct for trousers in a way it never was for a
// shirt: trousers genuinely replace the legs, so the body underneath must not be drawn. UMA's own MaleJeans
// and MalePants do exactly this.
//
// WHY QueueClothing: the same reason as the shirt - this mesh arrives already rigged to the 153-bone UMA
// skeleton, already in metre space with an identity transform, and already UV'd. QueueFittedGarment would
// refuse it by design (PrepMeshSource rejects rigged input).
//
// Run:
//   unity command run_script --file AgentScripts/RebuildPantsShellItem.cs --entry RebuildPantsShellItem.Run --project-path A:\Zombera

using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RebuildPantsShellItem
{
    private const string NewFbx = @"A:\Zombera\master-shirt-export\Pants_Shell.fbx";
    private const string InboxFbx = "Assets/00_Inbox/Models/Pants_Shell/Pants_Shell.fbx";
    private const string WardrobeSlot = "Legs";
    private const string ItemName = "Pants_Shell";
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

        var queued = UmaContentPipelineRunner.QueueClothing(
            InboxFbx, WardrobeSlot, ItemName, SourceRace, "Verify");

        return "copied " + bytes + " bytes -> " + InboxFbx
               + " (previous file present=" + hadMeta + ", meta preserved)"
               + "\nQueueClothing(" + ItemName + ", " + WardrobeSlot + ", " + SourceRace + ") -> " + queued;
    }
}
