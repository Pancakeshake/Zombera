// READ-ONLY probe #5: name the bones where TPose and umaBones disagree in rotation, and confirm the
// weighted-bone vocabulary per slot (what a weights-only bone array would contain).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class FitMeshReviewProbe5
{
    private const string OutFile = "artifacts/fit-review-probe5.txt";

    public static string Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var outPath = Path.Combine(projectRoot, OutFile.Replace('/', Path.DirectorySeparatorChar));
        try
        {
            var race = AssetDatabase.LoadAssetAtPath<RaceData>(
                "Assets/UMA/Content/Core/HumanMale/RaceData/Human Male.asset");
            var tp = race.TPose;
            tp.DeSerialize();
            var tposeByName = new Dictionary<string, SkeletonBone>();
            for (var i = 0; i < tp.boneInfo.Length; i++)
                if (!tposeByName.ContainsKey(tp.boneInfo[i].name)) tposeByName[tp.boneInfo[i].name] = tp.boneInfo[i];

            var recipe = new UMAData.UMARecipe();
            race.baseRaceRecipe.Load(recipe, UMAContextBase.Instance);

            var rows = new List<string>();
            var perSlot = new List<string>();
            for (var i = 0; i < recipe.slotDataList.Length; i++)
            {
                var a = recipe.slotDataList[i] != null ? recipe.slotDataList[i].asset : null;
                if (a == null || a.meshData == null) continue;
                var d = a.meshData;
                perSlot.Add("  " + a.slotName.PadRight(20) + " weightedBones=" + d.boneNameHashes.Length +
                            "  umaBones(incl. ancestors)=" + d.umaBones.Length);
                for (var b = 0; b < d.umaBones.Length; b++)
                {
                    var u = d.umaBones[b];
                    if (u == null) continue;
                    SkeletonBone sbT;
                    if (!tposeByName.TryGetValue(u.name, out sbT)) continue;
                    var ang = Quaternion.Angle(sbT.rotation, u.rotation);
                    if (ang > 1f)
                        rows.Add("   " + u.name.PadRight(24) + " deltaDeg=" + ang.ToString("F3") +
                                 "  tposeRot=" + sbT.rotation.eulerAngles + "  umaBonesRot=" + u.rotation.eulerAngles);
                }
            }

            sb.AppendLine("per-slot weighted-bone vocabulary (what 'bones = only those carrying weight' yields):");
            foreach (var line in perSlot) sb.AppendLine(line);
            sb.AppendLine();
            sb.AppendLine("bones where TPose.rotation and umaBones.rotation disagree by >1 degree (" + rows.Count + "):");
            foreach (var line in rows) sb.AppendLine(line);
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION " + ex);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outPath) ?? ".");
        File.WriteAllText(outPath, sb.ToString());
        return "wrote " + OutFile + " (" + sb.Length + " chars)";
    }
}
