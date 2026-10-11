using UnityEditor;
using UnityEngine;

/// <summary>Deletes the superseded OpenPlan partial via the AssetDatabase.</summary>
public static class ProbeDeleteOpenPlan
{
    private const string Path = "Assets/Editor/ModularSingleLevelHouseGeneratorTool.OpenPlan.cs";

    public static void Run()
    {
        var gone = AssetDatabase.DeleteAsset(Path);
        AssetDatabase.Refresh();
        Debug.Log("ProbeDeleteOpenPlan: DeleteAsset(" + Path + ") = " + gone);
    }
}
