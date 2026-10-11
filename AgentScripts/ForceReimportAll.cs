using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Forces a full script reimport when an explicit single-file ImportAsset did not produce an assembly.
/// </summary>
public static class ForceReimportAll
{
    private const string AssemblyPath = "Library/ScriptAssemblies/Zombera.Editor.dll";

    public static void Run()
    {
        var before = Stamp();
        AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        Debug.Log("[ForceReimportAll] assembly before=" + before + " after=" + Stamp()
                  + " isCompiling=" + EditorApplication.isCompiling
                  + " isUpdating=" + EditorApplication.isUpdating);
    }

    private static string Stamp()
    {
        var info = new FileInfo(Path.Combine(Directory.GetCurrentDirectory(), AssemblyPath));
        return info.Exists ? info.LastWriteTime.ToString("HH:mm:ss.fff") : "(missing)";
    }
}
