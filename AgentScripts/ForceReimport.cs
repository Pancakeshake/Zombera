using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Re-imports the generator source BY NAME and reports whether the assembly actually moved.
/// </summary>
/// <remarks>
///     <c>AssetDatabase.Refresh(ForceUpdate | ForceSynchronousImport)</c> did NOT rebuild after a source edit
///     made outside the Editor, and <c>unity recompile</c> reported success eight times without touching the
///     assembly. This uses the narrower API — an explicit <c>ImportAsset</c> of the one file — which forces
///     the source importer to re-run instead of relying on Refresh's change detection.
/// </remarks>
public static class ForceReimport
{
    private const string SourcePath = "Assets/Editor/ModularSingleLevelHouseGeneratorTool.Ledger.cs";
    private const string AssemblyPath = "Library/ScriptAssemblies/Zombera.Editor.dll";

    public static void Run()
    {
        var before = Stamp(AssemblyPath);
        var hashBefore = AssetDatabase.GetAssetDependencyHash(SourcePath).ToString();

        AssetDatabase.ImportAsset(SourcePath,
            ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);

        var hashAfter = AssetDatabase.GetAssetDependencyHash(SourcePath).ToString();
        var after = Stamp(AssemblyPath);

        Debug.Log("[ForceReimport] hashBefore=" + hashBefore + " hashAfter=" + hashAfter
                  + " assembly before=" + before + " after=" + after
                  + " changed=" + (before != after)
                  + " isCompiling=" + EditorApplication.isCompiling);
    }

    private static string Stamp(string relativePath)
    {
        var info = new FileInfo(Path.Combine(Directory.GetCurrentDirectory(), relativePath));
        return info.Exists ? info.LastWriteTime.ToString("HH:mm:ss.fff") : "(missing)";
    }
}
