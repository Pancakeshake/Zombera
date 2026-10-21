// RestoreAuthoredBindPoses.cs
// EXPERIMENT: put the garment's OWN bindposes back into the slot, overriding what
// UmaAlignBindPosesStage wrote, and leave everything else alone.
//
// WHY. UmaAlignBindPosesStage replaces data.bindPoses[i] with the RACE's bindpose for that bone
// (measured on this garment: worstBindPoseDelta before=3.113152, after=0.000000). It also aligns
// data.umaBones to the race rest pose. Both are justified by the comment in that stage - a garment is
// bound to the RACE skeleton, not to whatever bind the DCC emitted - but every structural measurement on
// this garment now comes back clean, so the override itself is the one untested lever left.
//
// THIS ONLY TOUCHES bindPoses. umaBones keeps the aligned values, so if the result changes we will know
// the bindpose half is load-bearing; if nothing changes, the hypothesis is dead.
//
// REVERSIBLE: re-running RebuildShirtShellItem regenerates the slot from the source FBX.
//
// Run:
//   unity command run_script --file AgentScripts/RestoreAuthoredBindPoses.cs --entry RestoreAuthoredBindPoses.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class RestoreAuthoredBindPoses
{
    private const string ModelPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/Model/Shirt_Shell.fbx";

    private const string SlotPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_slot.asset";

    public static string Run()
    {
        var report = new StringBuilder();

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (prefab == null)
            return "refused: model not found: " + ModelPath;

        var renderer = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (renderer == null)
            return "refused: no SkinnedMeshRenderer in " + ModelPath;

        var mesh = renderer.sharedMesh;
        var authoredBindposes = mesh.bindposes;
        var rendererBones = renderer.bones;

        var authoredByName = new Dictionary<string, Matrix4x4>();
        var count = Mathf.Min(rendererBones.Length, authoredBindposes.Length);
        for (var i = 0; i < count; i++)
        {
            if (rendererBones[i] == null)
                continue;
            authoredByName[rendererBones[i].name] = authoredBindposes[i];
        }

        report.AppendLine("model bones=" + rendererBones.Length +
                          " bindposes=" + authoredBindposes.Length +
                          " named=" + authoredByName.Count);

        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(SlotPath);
        if (slot == null)
            return report + "\nrefused: slot not found: " + SlotPath;

        var data = slot.meshData;
        if (data.boneNameHashes == null || data.bindPoses == null)
            return report + "\nrefused: slot has no boneNameHashes/bindPoses";

        // The slot carries hashes, so recover names from its own umaBones to do the lookup.
        var nameByHash = new Dictionary<int, string>();
        if (data.umaBones != null)
        {
            for (var i = 0; i < data.umaBones.Length; i++)
            {
                var bone = data.umaBones[i];
                if (bone == null || string.IsNullOrEmpty(bone.name))
                    continue;
                nameByHash[UMAUtils.StringToHash(bone.name)] = bone.name;
            }
        }

        var replaced = 0;
        var missing = 0;
        var poses = data.bindPoses;

        for (var i = 0; i < data.boneNameHashes.Length; i++)
        {
            var hash = data.boneNameHashes[i];
            if (!nameByHash.TryGetValue(hash, out var boneName) || boneName == null)
            {
                missing++;
                continue;
            }
            if (!authoredByName.TryGetValue(boneName, out var authored))
            {
                missing++;
                continue;
            }

            poses[i] = authored;
            replaced++;
        }

        data.bindPoses = poses;
        EditorUtility.SetDirty(slot);
        AssetDatabase.SaveAssets();

        report.AppendLine("slot boneNameHashes=" + data.boneNameHashes.Length +
                          " bindposes=" + poses.Length + " umaBones=" +
                          (data.umaBones == null ? 0 : data.umaBones.Length));
        report.AppendLine("replaced " + replaced + " bindpose(s) with the authored ones; missing=" + missing);
        report.AppendLine(replaced > 0
            ? "OK - slot now carries the garment's own bindposes. Re-render to compare."
            : "NOTHING REPLACED - names did not match; experiment did not run.");

        return report.ToString();
    }
}
