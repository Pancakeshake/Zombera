// QueueRoundtripHoodie.cs
// Step 3 of the round-trip control: build an ITEM from the hoodie that has been Unity -> binary FBX ->
// Blender -> FBX, using the SAME pipeline entry point our own garments use.
//
// If this round-tripped hoodie equips correctly, the export path and the pipeline are both cleared, and the
// fault is in the master's garment data. If it breaks, the path is implicated.
//
// CAVEAT worth remembering when reading the result: the Blender import of a Unity-exported skinned mesh
// arrives as THREE armatures (LowerBack / LeftUpLeg / RightUpLeg), because SkinnedMeshRenderer.bones holds
// only deforming bones and the non-deforming spine above them is absent, so each orphan is promoted to a
// root. That is a documented condition in docs/uma-clothing-pipeline.md, and our own exports do NOT have it
// (they carry one armature). So a failure here is not automatically the export's fault - but a SUCCESS is
// strong evidence the pipeline is fine.
//
// Run:
//   unity command run_script --file AgentScripts/QueueRoundtripHoodie.cs --entry QueueRoundtripHoodie.Run --project-path A:\Zombera

using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class QueueRoundtripHoodie
{
    private const string SourceFbx = @"A:\Zombera\hoodie-roundtrip\MaleHoodie_Blender.fbx";
    private const string InboxFbx = "Assets/00_Inbox/Models/Hoodie_RoundTrip/Hoodie_RoundTrip.fbx";
    private const string WardrobeSlot = "Chest";
    private const string ItemName = "Hoodie_RoundTrip";
    private const string SourceRace = "HumanMale";

    public static string Run()
    {
        if (!File.Exists(SourceFbx))
            return "refused: round-tripped FBX not found: " + SourceFbx;

        var projectRoot = Path.GetDirectoryName(Application.dataPath);
        if (string.IsNullOrEmpty(projectRoot))
            return "refused: no project root";

        var absolute = Path.Combine(projectRoot, InboxFbx.Replace('/', Path.DirectorySeparatorChar));
        var directory = Path.GetDirectoryName(absolute);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.Copy(SourceFbx, absolute, overwrite: true);
        AssetDatabase.Refresh();

        var queued = UmaContentPipelineRunner.QueueClothing(
            InboxFbx, WardrobeSlot, ItemName, SourceRace, "Verify");

        return "copied " + new FileInfo(absolute).Length + " bytes -> " + InboxFbx +
               "\nQueueClothing(" + ItemName + ") -> " + queued;
    }
}
