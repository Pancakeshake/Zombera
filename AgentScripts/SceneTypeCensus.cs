// SceneTypeCensus.cs — histograms every MonoBehaviour in the open scene by type name.
//
// WHY: the ~400 s blocking load is Unity scene integration, which runs each component's Awake/OnEnable with no
// frame in between, so no timer can attribute it. What CAN be measured is the scene's COMPOSITION: if the load
// regressed ~10x per object, the usual cause is a component type that exploded in count and does real work in
// Awake. This finds that type instead of guessing at systems.
//
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SceneTypeCensus
{
    public static object Run()
    {
        var builder = new StringBuilder();
        var scene = SceneManager.GetActiveScene();
        builder.AppendLine("activeScene='" + scene.name + "' roots=" + scene.rootCount +
                           " isPlaying=" + Application.isPlaying);

        var behaviours = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        builder.AppendLine("MonoBehaviours total=" + behaviours.Length);

        var counts = new Dictionary<string, int>(256);
        var disabled = new Dictionary<string, int>(256);
        var nullScripts = 0;

        for (var i = 0; i < behaviours.Length; i++)
        {
            var behaviour = behaviours[i];
            if (behaviour == null)
            {
                nullScripts++;
                continue;
            }

            string name;
            try
            {
                name = behaviour.GetType().Name;
            }
            catch (Exception)
            {
                name = "<GetType threw>";
            }

            counts.TryGetValue(name, out var count);
            counts[name] = count + 1;

            if (!behaviour.enabled)
            {
                disabled.TryGetValue(name, out var off);
                disabled[name] = off + 1;
            }
        }

        if (nullScripts > 0)
            builder.AppendLine("null (missing script) entries=" + nullScripts);

        builder.AppendLine();
        builder.AppendLine("=== top 30 MonoBehaviour types by count ===");

        var ordered = new List<KeyValuePair<string, int>>(counts);
        ordered.Sort((a, b) => b.Value.CompareTo(a.Value));

        var limit = Mathf.Min(30, ordered.Count);
        for (var i = 0; i < limit; i++)
        {
            var pair = ordered[i];
            disabled.TryGetValue(pair.Key, out var off);
            builder.AppendLine("  " + pair.Value.ToString().PadLeft(7) + "  " + pair.Key +
                               (off > 0 ? "   (disabled=" + off + ")" : string.Empty));
        }

        builder.AppendLine();
        builder.AppendLine("distinct types=" + ordered.Count);

        // Renderers and LOD groups are the other half of per-object activation cost.
        builder.AppendLine("renderers=" + Count(typeof(Renderer)));
        builder.AppendLine("LODGroups=" + Count(typeof(LODGroup)));
        builder.AppendLine("colliders=" + Count(typeof(Collider)));
        builder.AppendLine("transforms=" + Count(typeof(Transform)));

        var lodGroupType = ResolveType("LODGroup");
        if (lodGroupType != null)
            builder.AppendLine("LODGroup confirmed=" + Count(lodGroupType));

        return builder.ToString();
    }

    private static int Count(Type type)
    {
        try
        {
            return UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include,
                FindObjectsSortMode.None).Length;
        }
        catch (Exception)
        {
            return -1;
        }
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
            catch (System.Reflection.ReflectionTypeLoadException partial)
            {
                types = partial.Types;
            }
            catch (Exception)
            {
                continue;
            }

            if (types == null) continue;

            for (var i = 0; i < types.Length; i++)
                if (types[i] != null && types[i].Name == simpleName)
                    return types[i];
        }

        return null;
    }
}
