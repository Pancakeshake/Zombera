// QueueShirtShellUma.cs - the garment bound to UMA's OWN rest skeleton.
//
// This is the test of the root-cause fix: if the exported bindposes really are the race's, UmaAlignBindPoses has
// nothing to correct, so its log must show worstBindPoseDelta ~0 and worstPositionDeltaBefore ~0 instead of
// 3.113153 / 1.040478. The worn mesh should then be the authored mesh rather than a rescaled version of it.

using UnityEditor;
using Zombera.Editor;

public static class QueueShirtShellUma2
{
    private const string InboxPath = "Assets/00_Inbox/Models/Shirt_Shell_Uma2/Shirt_Shell_Uma2.fbx";

    public static string Clothing()
    {
        AssetDatabase.ImportAsset(InboxPath, ImportAssetOptions.ForceSynchronousImport);
        if (AssetImporter.GetAtPath(InboxPath) == null)
            return "inbox FBX not imported: " + InboxPath;

        return UmaContentPipelineRunner.QueueClothing(
            InboxPath,
            wardrobeSlot: "Chest",
            itemName: "Shirt_Shell_Uma2",
            sourceRace: "HumanMale",
            targetStage: "Verify");
    }
}

