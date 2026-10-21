// ExportSlotAsFbx.cs
// Rebuild a rigged FBX from UMA's own stock MaleHoodie SLOT, so the item pipeline can be tested against a mesh
// that is known to be correct.
//
// WHY NOT JUST EXPORT THE PREFAB. Tried first, and it is impossible: Unity's ModelExporter writes
// Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Skinned.prefab out as STATIC geometry - re-imported it gives
// `skinnedMeshes=0 meshFilters=1`, `verts=3594 bindposes=0 boneWeights=0`. The cause is the defect this project
// already recorded: that mesh carries 53 BINDPOSES against a 31-bone renderer, and a skin whose bindpose count
// does not equal its bone count is dropped. Unity's own hoodie has therefore never been able to round-trip,
// which is why no control experiment was possible before now.
//
// WHAT THIS DOES INSTEAD. The prefab's skeleton is fine - it is the race rest pose, all 158 nodes - and the SLOT's
// mesh data is self-consistent (31 bindposes, 31 bone name hashes, 51 umaBones). So: instantiate the prefab,
// REPLACE its skinned mesh with one built from the slot, and point the renderer at the 31 bone transforms the
// slot names. The bindpose/bone mismatch disappears and the export carries a real skin.
//
// REPLACING THE MESH IS THE WHOLE POINT, and note the earlier attempt at this failed for a different reason:
// there, a copy of the PREFAB's mesh was assigned, which re-bound against the renderer's bone list and lost the
// weights. Here the mesh is built from the slot's own ManagedBoneWeights / ManagedBonesPerVertex / bindPoses, so
// it is consistent with the bone list by construction.
//
// Output: hoodie-roundtrip/MaleHoodie_Control.fbx, then build it as an item and compare its worn render with
// UMA's own hoodie.
//
// Run:
//   unity command run_script --file AgentScripts/ExportSlotAsFbx.cs --entry ExportSlotAsFbx.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEditor.Formats.Fbx.Exporter;
using UnityEngine;

public static class ExportSlotAsFbx
{
    private const string SlotPath = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Slot.asset";
    private const string PrefabPath = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Skinned.prefab";
    private const string OutDirectory = @"A:\Zombera\hoodie-roundtrip";
    private const string OutPath = @"A:\Zombera\hoodie-roundtrip\MaleHoodie_Control.fbx";

    public static string Run()
    {
        var report = new StringBuilder();

        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(SlotPath);
        var data = slot != null ? slot.meshData : null;
        if (data == null)
        {
            return report.AppendLine("refused: no meshData on " + SlotPath).ToString();
        }

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
        {
            return report.AppendLine("refused: missing " + PrefabPath).ToString();
        }

        report.AppendLine("slot '" + slot.slotName + "' verts=" + data.vertices.Length
                          + " bindposes=" + data.bindPoses.Length
                          + " boneNameHashes=" + data.boneNameHashes.Length
                          + " influences=" + (data.ManagedBoneWeights != null ? data.ManagedBoneWeights.Length : -1)
                          + " bonesPerVertex=" + (data.ManagedBonesPerVertex != null
                              ? data.ManagedBonesPerVertex.Length
                              : -1));

        var instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
        if (instance == null)
        {
            return report.AppendLine("refused: could not instantiate the prefab").ToString();
        }

        try
        {
            var renderer = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (renderer == null)
            {
                return report.AppendLine("refused: prefab has no SkinnedMeshRenderer").ToString();
            }

            report.AppendLine("prefab skeleton: transforms="
                              + instance.GetComponentsInChildren<Transform>(true).Length
                              + " rendererBones=" + (renderer.bones != null ? renderer.bones.Length : 0)
                              + " meshBindposes=" + renderer.sharedMesh.bindposes.Length
                              + "  <-- the mismatch that breaks export");

            var transforms = instance.GetComponentsInChildren<Transform>(true);
            var byHash = new Dictionary<int, Transform>();
            foreach (var t in transforms)
            {
                byHash[UMAUtils.StringToHash(t.name)] = t;
            }

            var bones = new Transform[data.boneNameHashes.Length];
            var missing = 0;
            for (var i = 0; i < bones.Length; i++)
            {
                if (byHash.TryGetValue(data.boneNameHashes[i], out var t))
                {
                    bones[i] = t;
                }
                else
                {
                    missing++;
                }
            }

            if (missing > 0)
            {
                return report.AppendLine("refused: " + missing + " of " + bones.Length
                                         + " slot bones are not in the prefab skeleton").ToString();
            }

            var mesh = new Mesh { name = "hoodie_blue_control" };
            mesh.vertices = data.vertices;
            if (data.normals != null && data.normals.Length == data.vertices.Length)
            {
                mesh.normals = data.normals;
            }
            else
            {
                mesh.RecalculateNormals();
            }

            if (data.uv != null && data.uv.Length == data.vertices.Length)
            {
                mesh.uv = data.uv;
            }

            var triangles = data.submeshes != null && data.submeshes.Length > 0
                ? data.submeshes[0].getBaseTriangles()
                : null;
            if (triangles == null || triangles.Length == 0)
            {
                return report.AppendLine("refused: the slot has no triangles").ToString();
            }

            mesh.triangles = triangles;

            var bonesPerVertex = new Unity.Collections.NativeArray<byte>(data.ManagedBonesPerVertex,
                Unity.Collections.Allocator.Temp);
            var weights = new Unity.Collections.NativeArray<BoneWeight1>(data.ManagedBoneWeights,
                Unity.Collections.Allocator.Temp);
            try
            {
                mesh.SetBoneWeights(bonesPerVertex, weights);
            }
            finally
            {
                bonesPerVertex.Dispose();
                weights.Dispose();
            }

            mesh.bindposes = data.bindPoses;
            mesh.RecalculateBounds();

            renderer.sharedMesh = mesh;
            renderer.bones = bones;

            report.AppendLine("rebuilt mesh verts=" + mesh.vertexCount + " tris=" + (triangles.Length / 3)
                              + " bindposes=" + mesh.bindposes.Length + " bones=" + renderer.bones.Length
                              + "  <-- now matched");

            // COMPENSATE FOR THE UNIT-SCALE CONVENTION, or the control arrives 100x too big.
            //
            // Unity's ModelExporter writes this FBX in CENTIMETRES (UnitScaleFactor 100). The garment pipeline
            // forces `useFileScale = false` because every real garment comes from Blender configured to emit
            // metres, so measured directly the control re-imports at 134.14 x 46.21 x 78.27 instead of
            // 1.3414 x 0.4621 x 0.7827 - and the first build showed it, with `worstPositionDeltaBefore=103.62 m`
            // against a race skeleton that is 1.9 m tall.
            //
            // Setting the prefab instance's own localScale has no effect (measured: the re-imported bounds were
            // identical), so the shrink goes on a PARENT holder, which the exporter does bake.
            var holder = new GameObject("MaleHoodie_Control_Root");
            instance.transform.SetParent(holder.transform, false);
            holder.transform.localScale = Vector3.one * 0.01f;

            try
            {
                Directory.CreateDirectory(OutDirectory);
                var options = new ExportModelOptions
                {
                    ExportFormat = ExportFormat.Binary,
                    UseMayaCompatibleNames = false,
                    ObjectPosition = ObjectPosition.WorldAbsolute,
                    AnimateSkinnedMesh = false,
                    EmbedTextures = false,
                };

                report.AppendLine("exported " + ModelExporter.ExportObject(OutPath, holder, options));
                report.AppendLine("bytes=" + (File.Exists(OutPath) ? new FileInfo(OutPath).Length : -1));
                return report.ToString();
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }
}
