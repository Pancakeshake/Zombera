// DiscoverTorsoSources.cs - what can this project actually offer as the anatomical reference?
using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class DiscoverTorsoSources
{
    public static string Run()
    {
        var text = new StringBuilder();

        var skeletonOk = UmaRaceSkeleton.TryLoad("HumanMale", out var skeleton, out var reason);
        text.AppendLine("UmaRaceSkeleton.TryLoad ok=" + skeletonOk + " reason=" + reason);
        if (skeletonOk)
            text.AppendLine("  body slots=" + string.Join(", ", skeleton.BodySlotNames)
                            + "  bindPoses=" + skeleton.BindPosesByBoneHash.Count);

        var guids = AssetDatabase.FindAssets("t:SlotDataAsset");
        text.AppendLine("SlotDataAsset count=" + guids.Length);
        var withVerts = 0;
        var shown = 0;
        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
            if (slot == null) continue;
            var data = slot.meshData;
            var count = data?.vertices?.Length ?? -1;
            if (count > 0) withVerts++;
            var isTorso = path.IndexOf("Torso", System.StringComparison.OrdinalIgnoreCase) >= 0;
            if ((isTorso || count > 0) && shown < 25)
            {
                text.AppendLine("  " + slot.slotName + "  path=" + path + "  verts=" + count
                                + "  meshData=" + (data != null));
                shown++;
            }
        }

        text.AppendLine("slots with vertices=" + withVerts + " of " + guids.Length);
        text.AppendLine("DONE_DISCOVER");

        var root = System.IO.Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
        var report = System.IO.Path.Combine(root, "artifacts/uma-export/torso-discovery.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(report) ?? root);
        System.IO.File.WriteAllText(report, text.ToString());
        return text.ToString();
    }
}
