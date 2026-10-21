// ExportHoodieToFbx.cs
// Export UMA's stock MaleHoodie - the only garment that renders correctly - out of Unity as a BINARY FBX.
//
// STATUS: this is the version that WORKS. It is deliberately free of any skeleton-closure attempt.
//
// WHAT THIS PRODUCES, verified in Blender: mesh 2893 verts, 31 vertex groups, 2893/2893 weighted, UVSet0,
// arriving as THREE armatures (LowerBack 42, LeftUpLeg 2, RightUpLeg 2) because Unity writes only deforming
// bones. Left unjoined, the hoodie imports and renders correctly and deforms (LeftArm 0.83 m for 0.6 rad).
//
// WHY IT MUST NOT JOIN THOSE ARMATURES: each armature carries its own object transform and the mesh has one
// armature modifier per armature. Joining them collapses those transforms and the mesh comes apart -
// measured as a mangled blob detached from the skeleton.
//
// THE ONE PIECE OF UNFINISHED WORK is closing the skeleton so it arrives single-rooted. UmaRaceBodyExporter
// .EnsureSingleSkeletonRoot is the project's implementation (private, race-body only). Its rule is: APPEND
// missing ancestors, never insert. It could not be used here directly:
//   * invoking it by reflection made Unity's exporter throw (null dictionary key), because it also appends
//     the avatar ROOT node as a bone;
//   * reimplementing it by computing new bindposes DESTROYED the skinning - the exported FBX came back with
//     groups=0, weighted=0/2893;
//   * copying the mesh first broke it the same way, because assigning a copied mesh re-binds against the
//     renderer's bone list.
//
// The mesh ships 31 renderer bones against 53 mesh BINDPOSES, which is the clue for the closure: the mesh
// already carries bindposes for the FULL skeleton, so the fix is to EXTEND renderer.bones to match those 53
// - not to recompute bindposes. That is the next step, and it should be done deliberately rather than
// bolted onto a working export.
//
// Run:
//   unity command run_script --file AgentScripts/ExportHoodieToFbx.cs --entry ExportHoodieToFbx.Run --project-path A:\Zombera

using System.IO;
using UnityEditor;
using UnityEditor.Formats.Fbx.Exporter;
using UnityEngine;

public static class ExportHoodieToFbx
{
    private const string PrefabPath =
        "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Skinned.prefab";

    private const string OutDirectory = @"A:\Zombera\hoodie-roundtrip";
    private const string OutPath = @"A:\Zombera\hoodie-roundtrip\MaleHoodie_Unity.fbx";

    public static string Run()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
            return "refused: missing " + PrefabPath;

        var renderer = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (renderer == null || renderer.sharedMesh == null)
            return "refused: prefab has no skinned mesh";

        Directory.CreateDirectory(OutDirectory);

        var options = new ExportModelOptions
        {
            ExportFormat = ExportFormat.Binary,
            UseMayaCompatibleNames = false,
            ObjectPosition = ObjectPosition.WorldAbsolute,
            AnimateSkinnedMesh = false,
            EmbedTextures = false,
        };

        var instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
        if (instance == null)
            return "refused: could not instantiate " + PrefabPath;

        string written;
        try
        {
            written = ModelExporter.ExportObject(OutPath, instance, options);
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }

        if (!File.Exists(OutPath))
            return "FAILED: exporter wrote nothing to " + OutPath;

        var info = new FileInfo(OutPath);
        var header = new byte[18];
        using (var stream = File.OpenRead(OutPath))
            stream.Read(header, 0, header.Length);

        return "exported " + written +
               "\n  bytes=" + info.Length + "  binaryHeader=" + (header[0] == (byte)'K') +
               "\n  source mesh verts=" + renderer.sharedMesh.vertexCount +
               "  rendererBones=" + (renderer.bones == null ? 0 : renderer.bones.Length) +
               "  meshBindposes=" + renderer.sharedMesh.bindposes.Length;
    }
}
