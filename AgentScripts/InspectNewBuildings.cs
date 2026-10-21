// InspectNewBuildings.cs — measures the shape of freshly generated buildings and their proxies.
//
// WHAT "SHAPE" HAS TO ANSWER. A building that will work as a streamed placement needs: structure present
// (floors/rooms), a proxy baked, that proxy collapsed to one shell renderer (+ optional interior), exactly one
// box collider for the shell blocker, and an interior-cull LOD. A proxy that is 12 KB but has no mesh, or a
// building with no colliders at all, is the kind of thing that looks fine in the Project window and fails in play.
//
// Prefabs are small, so this loads them directly rather than scanning a scene - no main-thread budget risk.
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class InspectNewBuildings
{
    private static readonly string[] BuildingNames =
    {
        "Residential_1_Bedroom_4x3",
        "Residential_1_Bedroom_5x3",
        "Residential_1_Bedroom_4x4",
        "Residential_1_Bedroom_4x6",
        "Residential_1_Bedroom_5x3_2"
    };

    public static object Run()
    {
        var builder = new StringBuilder();

        for (var i = 0; i < BuildingNames.Length; i++)
            AppendPair(builder, BuildingNames[i]);

        return builder.ToString();
    }

    private static void AppendPair(StringBuilder builder, string buildingName)
    {
        builder.AppendLine("==================================================");
        builder.AppendLine(buildingName);

        var building = FindPrefab(buildingName);
        if (building == null)
        {
            builder.AppendLine("  BUILDING PREFAB NOT FOUND");
            return;
        }

        AppendHierarchyShape(builder, building, "  building");

        var proxy = FindPrefabByNameContaining(buildingName + "_", "_Proxy");
        if (proxy == null)
        {
            builder.AppendLine("  PROXY NOT FOUND  <-- placements would use the FULL building");
            return;
        }

        builder.AppendLine("  proxy: " + AssetDatabase.GetAssetPath(proxy));
        AppendHierarchyShape(builder, proxy, "  proxy");
        AppendProxyChecks(builder, proxy);
    }

    private static void AppendHierarchyShape(StringBuilder builder, GameObject root, string label)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        var colliders = root.GetComponentsInChildren<Collider>(true);
        var lodGroups = root.GetComponentsInChildren<LODGroup>(true);
        var behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
        var meshFilters = root.GetComponentsInChildren<MeshFilter>(true);

        var vertices = 0;
        for (var i = 0; i < meshFilters.Length; i++)
            if (meshFilters[i] != null && meshFilters[i].sharedMesh != null)
                vertices += meshFilters[i].sharedMesh.vertexCount;

        var bounds = MeasureBounds(renderers);

        builder.AppendLine(label + ": renderers=" + renderers.Length +
                           " colliders=" + colliders.Length +
                           " lodGroups=" + lodGroups.Length +
                           " meshFilters=" + meshFilters.Length +
                           " verts=" + vertices +
                           " behaviours=" + behaviours.Length);
        builder.AppendLine(label + " bounds: " +
                           bounds.size.x.ToString("F2") + " x " +
                           bounds.size.y.ToString("F2") + " x " +
                           bounds.size.z.ToString("F2") + " m");

        // Top-level groups are the authored structure (Ground Floor / Ceilings / Roof / rooms).
        var children = new List<string>();
        for (var i = 0; i < root.transform.childCount; i++)
            children.Add(root.transform.GetChild(i).name);

        builder.AppendLine(label + " top-level groups (" + children.Count + "): " +
                           string.Join(", ", children.ToArray()));
    }

    private static void AppendProxyChecks(StringBuilder builder, GameObject proxy)
    {
        var colliders = proxy.GetComponentsInChildren<Collider>(true);
        var boxCount = 0;
        for (var i = 0; i < colliders.Length; i++)
            if (colliders[i] is BoxCollider)
                boxCount++;

        var hasShell = false;
        var hasInterior = false;
        var rendererNames = new List<string>();

        var renderers = proxy.GetComponentsInChildren<Renderer>(true);
        for (var i = 0; i < renderers.Length; i++)
        {
            var name = renderers[i].name;
            rendererNames.Add(name);

            if (name.IndexOf("Shell", StringComparison.OrdinalIgnoreCase) >= 0) hasShell = true;
            if (name.IndexOf("Interior", StringComparison.OrdinalIgnoreCase) >= 0) hasInterior = true;
        }

        builder.AppendLine("  -> shell renderer=" + hasShell +
                           "  interior renderer=" + hasInterior +
                           "  colliders=" + colliders.Length + " (box=" + boxCount + ")");
        builder.AppendLine("  -> renderer names: " + string.Join(", ", rendererNames.ToArray()));

        // The two failure shapes worth naming, because both look fine as an asset.
        if (colliders.Length != 1 || boxCount != 1)
            builder.AppendLine("  !! expected exactly ONE BoxCollider for the shell blocker");

        if (!hasShell)
            builder.AppendLine("  !! no renderer named Shell - the proxy may be invisible");
    }

    private static Bounds MeasureBounds(Renderer[] renderers)
    {
        var has = false;
        var bounds = new Bounds(Vector3.zero, Vector3.zero);

        for (var i = 0; i < renderers.Length; i++)
        {
            var renderer = renderers[i];
            if (renderer == null) continue;

            if (!has)
            {
                bounds = renderer.bounds;
                has = true;
                continue;
            }

            bounds.Encapsulate(renderer.bounds);
        }

        return bounds;
    }

    private static GameObject FindPrefab(string exactName)
    {
        var guids = AssetDatabase.FindAssets(exactName + " t:Prefab",
            new[] { "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete" });

        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (System.IO.Path.GetFileNameWithoutExtension(path) == exactName)
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        return null;
    }

    private static GameObject FindPrefabByNameContaining(string prefix, string suffix)
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/02_Shared/Proxies/Buildings_Complete" });

        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var name = System.IO.Path.GetFileNameWithoutExtension(path);

            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;

            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        return null;
    }
}
