// RestoreHoodieMesh.cs
// Discard an unsaved in-memory modification to the hoodie's mesh and reload it from disk.
//
// WHAT HAPPENED. An experiment that rewrote `mesh.bindposes` on the SHARED mesh marked
// Assets/UMA/Content/Contrib/MaleHoodie/hoodie_blue.asset dirty in the running Editor. The file on disk was
// never saved (git reports it unmodified), but every export afterwards carried the mutated skinning and came
// out with no weights at all (groups=0, weighted=0/2893).
//
// Run:
//   unity command run_script --file AgentScripts/RestoreHoodieMesh.cs --entry RestoreHoodieMesh.Run --project-path A:\Zombera

using System.Text;
using UnityEditor;
using UnityEngine;

public static class RestoreHoodieMesh
{
    private const string MeshPath = "Assets/UMA/Content/Contrib/MaleHoodie/hoodie_blue.asset";

    public static string Run()
    {
        var report = new StringBuilder();

        var before = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if (before == null)
            return "refused: no Mesh at " + MeshPath;

        report.AppendLine("before: bindposes=" + before.bindposes.Length +
                          " isDirty=" + EditorUtility.IsDirty(before));

        // Reload from disk. ForceSynchronousImport so the result is observable in this same call.
        AssetDatabase.ImportAsset(MeshPath,
            ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);

        var after = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if (after == null)
            return report + "\nrefused: mesh unloadable after reimport";

        report.AppendLine("after : bindposes=" + after.bindposes.Length +
                          " isDirty=" + EditorUtility.IsDirty(after) +
                          " verts=" + after.vertexCount +
                          " isReadable=" + after.isReadable);

        report.AppendLine(after.bindposes.Length == 31
            ? "RESTORED - bindposes are back to the on-disk 31"
            : "STILL MODIFIED - a reimport did not discard the in-memory change; restart the Editor" +
              " (scripts\\Restart-Unity.ps1) to reload it from disk");

        return report.ToString();
    }
}
