// QueueTshirttestBuild.cs
// Runs the UMA content pipeline for the new T-Shirttest export, alone, to Verify.
//
// One item only, so the result is attributable: a batch would mix it with garments built from different exports.
// The pipeline queues its own EditorJobQueue job and returns immediately (AGENTS.md section 9).
using Zombera.Editor;

public static class QueueTshirttestBuild
{
    private const string Inbox = "Assets/00_Inbox/Models/T-Shirttest/T-Shirttest.fbx";
    private const string WardrobeSlot = "Chest";
    private const string ItemName = "T-Shirttest";
    private const string Race = "HumanMale";

    public static string Run() =>
        UmaContentPipelineRunner.QueueClothing(Inbox, WardrobeSlot, ItemName, Race, "Verify");
}
