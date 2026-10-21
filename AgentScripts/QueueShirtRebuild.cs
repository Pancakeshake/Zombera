// QueueShirtRebuild.cs
// Runs the UMA content pipeline for Shirt_White alone, from the freshly re-exported FBX.
//
// One item, target Verify, so the whole 11-stage clothing closure runs for the shirt and nothing else - a batch
// would mix it with items that were built from a different export and make the result unattributable.
//
// The pipeline queues its own EditorJobQueue job, so this returns immediately by design (AGENTS.md section 9).
using Zombera.Editor;

public static class QueueShirtRebuild
{
    private const string Inbox = "Assets/00_Inbox/Models/Shirt_White/Shirt_White.fbx";
    private const string WardrobeSlot = "Chest";
    private const string ItemName = "Shirt_White";
    private const string Race = "HumanMale";

    public static string Run() =>
        UmaContentPipelineRunner.QueueClothing(Inbox, WardrobeSlot, ItemName, Race, "Verify");
}
