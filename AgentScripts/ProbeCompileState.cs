using UnityEditor;
using UnityEngine;

/// <summary>
///     Reports the Editor's own view of whether the generator source is compiled and whether anything is
///     blocking a rebuild.
/// </summary>
/// <remarks>
///     MEASURED PROBLEM THIS DIAGNOSES. <c>unity recompile</c> returned a clean, empty result for eight
///     consecutive runs while <c>Library/ScriptAssemblies/Zombera.Editor.dll</c> sat hours stale, and an
///     explicit <c>AssetDatabase.Refresh(ForceUpdate | ForceSynchronousImport)</c> did not move it either.
///     Requests are being served, so the Editor is alive — which leaves a blocked import/compile pipeline or a
///     disabled auto-refresh as the only explanations. This prints the flags that distinguish them.
/// </remarks>
public static class ProbeCompileState
{
    private const string SourcePath = "Assets/Editor/ModularSingleLevelHouseGeneratorTool.Building.cs";

    public static void Run()
    {
        var guid = AssetDatabase.AssetPathToGUID(SourcePath);
        var hash = AssetDatabase.GetAssetDependencyHash(SourcePath);
        var script = AssetDatabase.LoadAssetAtPath<MonoScript>(SourcePath);
        var assembly = script != null ? script.GetClass() : null;

        Debug.Log("[ProbeCompile] guid=" + (string.IsNullOrEmpty(guid) ? "(none)" : guid)
                  + " depHash=" + hash
                  + " isCompiling=" + EditorApplication.isCompiling
                  + " isUpdating=" + EditorApplication.isUpdating
                  + " isPlaying=" + EditorApplication.isPlaying
                  + " autoRefresh=" + (SessionState.GetBool("dummy", false) ? "?" : "n/a")
                  + " scriptClass=" + (assembly != null ? assembly.FullName : "(not compiled)"));

        var imported = AssetDatabase.GetImplicitAssetBundleName(SourcePath);
        Debug.Log("[ProbeCompile] implicitBundle='" + imported + "'"
                  + " canOpenForEdit=" + AssetDatabase.IsOpenForEdit(SourcePath));

        Debug.Log("[ProbeCompile] menu Auto Refresh is a preference, not readable from here; "
                  + "ImportAssetOptions applied next by the caller is the test.");
    }
}
