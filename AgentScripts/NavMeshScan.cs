// NavMeshScan.cs — reports what NavMesh actually exists in the open scene(s), and which
// StreamingNavMeshTileService instance WorldManager holds, because HasMissingNavMeshTileService()
// stays true forever when that field points at a DISABLED duplicate.
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Zombera.World;

public static class NavMeshScan
{
    public static object Run()
    {
        var builder = new StringBuilder();

        builder.AppendLine("isPlaying=" + Application.isPlaying + "  sceneCount=" + SceneManager.sceneCount);
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            builder.AppendLine("  scene[" + i + "] '" + scene.name + "' loaded=" + scene.isLoaded +
                               " roots=" + scene.rootCount + " path=" + scene.path);
        }

        // What NavMesh is loaded right now. Zero in edit mode is expected: the baked cache is applied at
        // runtime by StreamingNavMeshTileService, not stored in the scene.
        var triangulation = NavMesh.CalculateTriangulation();
        builder.AppendLine();
        builder.AppendLine("ACTIVE NavMesh: triangles=" + (triangulation.indices.Length / 3) +
                           " vertices=" + triangulation.vertices.Length +
                           " areas=" + triangulation.areas.Length);

        var surfaceType = ResolveType("NavMeshSurface");
        if (surfaceType == null)
        {
            builder.AppendLine("NavMeshSurface: type not loaded in this project (package absent or unloaded)");
        }
        else
        {
            builder.AppendLine("NavMeshSurface components=" + FindAll(surfaceType).Length);
        }

        builder.AppendLine();
        var services = UnityEngine.Object.FindObjectsByType<StreamingNavMeshTileService>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        builder.AppendLine("StreamingNavMeshTileService instances=" + services.Length);
        for (var i = 0; i < services.Length; i++)
        {
            var service = services[i];
            builder.AppendLine("  [" + i + "] " + HierarchyPath(service.transform) +
                               "  enabled=" + service.enabled +
                               "  activeInHierarchy=" + service.gameObject.activeInHierarchy +
                               "  isActiveAndEnabled=" + service.isActiveAndEnabled +
                               "  IsDriving=" + service.IsDrivingRuntimeNavMesh);
        }

        builder.AppendLine();
        var worldManagerType = typeof(WorldManager);
        var field = worldManagerType.GetField("navMeshTileService",
            BindingFlags.Instance | BindingFlags.NonPublic);
        builder.AppendLine("WorldManager.navMeshTileService field found=" + (field != null));

        var managers = UnityEngine.Object.FindObjectsByType<WorldManager>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        builder.AppendLine("WorldManager instances=" + managers.Length);

        for (var i = 0; i < managers.Length; i++)
        {
            var manager = managers[i];
            builder.AppendLine("  [" + i + "] " + HierarchyPath(manager.transform));

            if (field == null) continue;

            var bound = field.GetValue(manager) as StreamingNavMeshTileService;
            if (bound == null)
            {
                builder.AppendLine("      bound service = NULL");
                continue;
            }

            builder.AppendLine("      bound service = '" + HierarchyPath(bound.transform) + "'" +
                               " enabled=" + bound.enabled +
                               " isActiveAndEnabled=" + bound.isActiveAndEnabled +
                               " IsDriving=" + bound.IsDrivingRuntimeNavMesh);
            builder.AppendLine("      => HasMissingNavMeshTileService() would be " +
                               (!bound.isActiveAndEnabled));
        }

        return builder.ToString();
    }

    private static Type ResolveType(string simpleName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException partial)
            {
                types = partial.Types;
            }
            catch (Exception)
            {
                continue;
            }

            if (types == null) continue;

            for (var i = 0; i < types.Length; i++)
                if (types[i] != null && types[i].Name == simpleName && typeof(Component).IsAssignableFrom(types[i]))
                    return types[i];
        }

        return null;
    }

    private static Array FindAll(Type type)
    {
        try
        {
            return UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include,
                FindObjectsSortMode.None);
        }
        catch (Exception)
        {
            return Array.Empty<UnityEngine.Object>();
        }
    }

    private static string HierarchyPath(Transform transform)
    {
        if (transform == null) return "<null>";

        var builder = new StringBuilder(96);
        Build(transform, builder);
        return builder.ToString();
    }

    private static void Build(Transform transform, StringBuilder builder)
    {
        if (transform.parent != null)
        {
            Build(transform.parent, builder);
            builder.Append('/');
        }

        builder.Append(transform.name);
    }
}
