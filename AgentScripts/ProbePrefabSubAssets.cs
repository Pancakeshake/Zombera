// Checks that a generated prefab's BAKED SUB-ASSETS are properly linked inside the prefab file.
//
// The build saves the prefab, adds the baked room-visual meshes and materials as sub-assets of that same
// file, then re-saves. That second full write costs ~800 ms and exists only to write references to objects
// that did not exist in the asset during the first write. If AssetDatabase.SaveAssetIfDirty can carry those
// references on its own, the second save is redundant — but only if the links actually resolve afterwards,
// which is what this measures.
//
// Baseline (with the second save): every RoomVis mesh and material is a sub-asset of the prefab.
// The test fails loudly if a mesh comes back null or lives in a DIFFERENT asset, which is what a broken
// reference looks like from the outside.
//
// Read-only. Writes artifacts/prefab-subassets.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbePrefabSubAssets
{
    private const string Folder = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x3";

    public static string Run()
    {
        var path = NewestPrefab();
        if (path == null)
            return "no prefab under " + Folder;

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
            return "prefab did not load: " + path;

        var sb = new StringBuilder(2048);
        sb.AppendLine("prefab: " + path);
        sb.AppendLine();

        var meshes = new List<Mesh>();
        var materials = new List<Material>();
        var missingMesh = 0;
        var foreignMesh = 0;
        var missingMaterial = 0;
        var foreignMaterial = 0;

        // ONLY THE BAKED MESHES MUST BE SUB-ASSETS. Most MeshFilters in a generated building come from kit
        // prefab instances — walls, floors, roofs — whose meshes correctly live in the kit's own model assets.
        // The ones this checks are the room-visual meshes the build creates and attaches to the prefab file.
        var roomVis = prefab.GetComponentsInChildren<Transform>(true);
        var visCount = 0;

        for (var i = 0; i < roomVis.Length; i++)
        {
            if (!roomVis[i].name.StartsWith("RoomVis_"))
                continue;

            visCount++;

            var filter = roomVis[i].GetComponent<MeshFilter>();
            var mesh = filter == null ? null : filter.sharedMesh;
            if (mesh == null)
            {
                missingMesh++;
                sb.AppendLine($"  !! {roomVis[i].name}: MeshFilter mesh is NULL");
                continue;
            }

            meshes.Add(mesh);

            // A sub-asset of THIS prefab resolves to this path. Anything else — an empty path, or the path of
            // a different asset — means the reference did not survive the save.
            var meshPath = AssetDatabase.GetAssetPath(mesh);
            if (meshPath != path)
            {
                foreignMesh++;
                sb.AppendLine($"  !! {roomVis[i].name}: mesh '{mesh.name}' lives at " +
                              $"'{meshPath}', not inside the prefab");
            }

            var renderer = roomVis[i].GetComponent<MeshRenderer>();
            var mat = renderer == null ? null : renderer.sharedMaterial;
            if (mat == null)
            {
                missingMaterial++;
                sb.AppendLine($"  !! {roomVis[i].name}: MeshRenderer material is NULL");
                continue;
            }

            materials.Add(mat);

            var matPath = AssetDatabase.GetAssetPath(mat);
            if (matPath != path)
            {
                foreignMaterial++;
                sb.AppendLine($"  !! {roomVis[i].name}: material '{mat.name}' lives at " +
                              $"'{matPath}', not inside the prefab");
            }
        }

        sb.AppendLine($"RoomVis objects        : {visCount}");
        sb.AppendLine($"baked meshes           : {meshes.Count}  NULL {missingMesh}  NOT a sub-asset {foreignMesh}");
        sb.AppendLine($"baked materials        : {materials.Count}  NULL {missingMaterial}  NOT a sub-asset {foreignMaterial}");
        sb.AppendLine();

        var ok = visCount > 0 && missingMesh == 0 && foreignMesh == 0 &&
                 missingMaterial == 0 && foreignMaterial == 0;
        sb.AppendLine(ok
            ? "PASS: every baked sub-asset reference resolves inside the prefab."
            : "FAIL: a baked reference did not survive the save.");

        var text = sb.ToString();
        File.WriteAllText("artifacts/prefab-subassets.txt", text);
        return text;
    }

    private static string NewestPrefab()
    {
        var best = (string)null;
        var bestTime = System.DateTime.MinValue;

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var written = File.GetLastWriteTime(path);
            if (written <= bestTime)
                continue;

            bestTime = written;
            best = path;
        }

        return best;
    }
}
