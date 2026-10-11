using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>Persists PreferOpenPlan on the 1-bedroom template.</summary>
public static class ProbeEnableOpenPlan
{
    private const string TemplatePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Templates/Residential/Residential_1BR.asset";

    public static void Run()
    {
        var template = AssetDatabase.LoadAssetAtPath<ResidentialHouseTemplate>(TemplatePath);
        if (template == null)
        {
            Debug.LogError("ProbeEnableOpenPlan: template not found");
            return;
        }

        template.PreferOpenPlan = true;
        EditorUtility.SetDirty(template);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        var check = AssetDatabase.LoadAssetAtPath<ResidentialHouseTemplate>(TemplatePath);
        Debug.Log("ProbeEnableOpenPlan: PreferOpenPlan is now " + check.PreferOpenPlan);
    }
}
