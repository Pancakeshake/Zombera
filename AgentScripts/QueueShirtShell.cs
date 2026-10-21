// QueueShirtShell.cs
// Queues the Unity-side ingest of the exported Shirt_Shell garment, stopping at BuildRecipe.
//
// Target stage Verify, NOT BuildRecipe. MEASURED: stopping at BuildRecipe produces a valid slot and recipe,
// but the worn preview cannot show it - UMA resolves a wardrobe recipe THROUGH ITS INDEX, so an unregistered
// recipe logs "Unable to find slot or recipe for Slotname Chest Recipename Shirt_Shell_Recipe" and the dressed
// avatar is byte-identical to the bare one (bare and worn bounds both size=(0.551, 2.031, 0.842), growth
// 0.000). Register is what puts the slot/overlay/recipe into the index (§4: without ForceSave they resolve
// this session then vanish), so the visual proof needs the full chain.
//
// Queues and returns - the work runs as an EditorJobQueue job because it imports assets and generates UMA
// avatars, which must not happen inside a tool call (AGENTS.md section 9).

using Zombera.Editor;

public static class QueueShirtShell
{
    private const string InboxPath = "Assets/00_Inbox/Models/Shirt_Shell/Shirt_Shell.fbx";

    public static string Clothing()
    {
        return UmaContentPipelineRunner.QueueClothing(
            InboxPath,
            wardrobeSlot: "Chest",
            itemName: "Shirt_Shell",
            sourceRace: "HumanMale",
            targetStage: TargetStage);
    }

    // MEASURED: the garment is skinned 1.19x taller and 0.82x narrower than authored while the body is 1:1,
    // so something between the export and the slot applies a non-uniform transform. AlignBindPoses is the
    // suspect because it REPLACES our 21 bindposes with the race's; stopping at BuildSlot keeps ours and shows
    // whether the distortion arrives with that replacement.
    private const string TargetStage = "Verify";
}
