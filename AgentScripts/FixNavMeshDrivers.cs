// FixNavMeshDrivers.cs — normalises StreamingNavMeshTileService.driveRuntimeNavMesh on the OPEN scene so exactly
// one service drives the runtime NavMesh: the one hosted with a WorldManager. The bake provider under the
// WorldBuilder stack is switched to bake-only.
//
// The scene is marked DIRTY, not saved. World.unity is ~2.1 GB and this project has been burned by scene saves,
// so persisting is left as the author's decision (or a provisioner re-run, which now enforces the same rule).
//
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.World;

public static class FixNavMeshDrivers
{
    private const string FieldName = "driveRuntimeNavMesh";

    public static object Run()
    {
        try
        {
            return RunCore();
        }
        catch (System.Exception exception)
        {
            return "EXCEPTION: " + exception.GetType().Name + ": " + exception.Message +
                   "\n" + exception.StackTrace;
        }
    }

    private static object RunCore()
    {
        var builder = new StringBuilder();
        var services = Object.FindObjectsByType<StreamingNavMeshTileService>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        builder.AppendLine("services found=" + services.Length);

        var changed = 0;

        for (var i = 0; i < services.Length; i++)
        {
            var service = services[i];
            var runtimeHosted = IsRuntimeHosted(service);
            var path = Path(service.transform);

            builder.AppendLine();
            builder.AppendLine("[" + i + "] " + path);
            builder.AppendLine("    runtimeHosted=" + runtimeHosted +
                               "  driveFlag=" + ReadFlag(service) +
                               "  IsDriving=" + service.IsDrivingRuntimeNavMesh);

            if (runtimeHosted)
            {
                builder.AppendLine("    KEEP: this is the runtime loader.");
                continue;
            }

            if (!WriteFlag(service, false))
            {
                builder.AppendLine("    already bake-only.");
                continue;
            }

            changed++;
            builder.AppendLine("    -> driveRuntimeNavMesh set FALSE (bake only). IsDriving now=" +
                               service.IsDrivingRuntimeNavMesh);
        }

        if (changed > 0)
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && !string.IsNullOrEmpty(scene.path))
                    EditorSceneManager.MarkSceneDirty(scene);
            }
        }

        builder.AppendLine();
        builder.AppendLine("changed=" + changed + "  (scene marked dirty, NOT saved)");
        return builder.ToString();
    }

    /// <summary>True when this service is the one that belongs with the world's runtime host.</summary>
    private static bool IsRuntimeHosted(StreamingNavMeshTileService service)
    {
        if (service.GetComponent<WorldManager>() != null) return true;
        if (service.GetComponentInParent<WorldManager>() != null) return true;

        return false;
    }

    private static bool ReadFlag(StreamingNavMeshTileService service)
    {
        var property = new SerializedObject(service).FindProperty(FieldName);
        return property != null && property.boolValue;
    }

    private static bool WriteFlag(StreamingNavMeshTileService service, bool value)
    {
        var serialized = new SerializedObject(service);
        var property = serialized.FindProperty(FieldName);
        if (property == null || property.boolValue == value)
            return false;

        property.boolValue = value;
        serialized.ApplyModifiedProperties();
        return true;
    }

    private static string Path(Transform transform)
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
