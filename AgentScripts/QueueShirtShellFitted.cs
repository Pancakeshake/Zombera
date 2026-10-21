// QueueShirtShellFitted.cs
// Runs the FITTED-GARMENT family on the bare mesh: PrepMeshSource -> DecimateMesh -> FitToBody ->
// TransferWeights -> BuildFittedSlot -> overlays/recipe/register/verify.
//
// WHY THIS FAMILY. Binding our Blender rig to UMA's race skeleton produced a non-uniform deformation
// (measured 1.17x taller, 0.82x narrower than authored, while the body stayed 1:1), because this rig's rest
// pose is not UMA's - the pipeline itself logs worstPositionDeltaBefore=1.040478 m. The fitted family solves
// placement and weights AGAINST THE RACE BODY in Unity (UmaWeightTransfer samples the nearest body surface
// triangle), so the Blender rig never enters the bind.
//
// triangleBudget: 0 = keep as authored. DecimateMesh treats <=0 as "no decimation", which preserves the 4794
// vertices AND the UV layout that was verified separately (115 islands, 1.22 texel-density spread).

using UnityEditor;
using Zombera.Editor;

public static class QueueShirtShellFitted
{
    private const string InboxPath = "Assets/00_Inbox/Models/Shirt_Shell_Fit/Shirt_Shell_Fit.fbx";

    public static string Clothing()
    {
        // The FBX was written to disk by Blender, so it is not a known asset until Unity imports it.
        // PrepMeshSource copies it with AssetDatabase.CopyAsset, which fails on an unknown source - measured:
        // "could not copy ... to .../Model/Shirt_Shell_Fit.fbx" on the first attempt.
        AssetDatabase.ImportAsset(InboxPath, ImportAssetOptions.ForceSynchronousImport);
        if (AssetImporter.GetAtPath(InboxPath) == null)
            return "inbox FBX still not imported: " + InboxPath;

        return UmaContentPipelineRunner.QueueFittedGarment(
            InboxPath,
            wardrobeSlot: "Chest",
            itemName: "Shirt_Shell_Fit",
            sourceRace: "HumanMale",
            triangleBudget: 0,
            targetStage: "Verify");
    }
}
