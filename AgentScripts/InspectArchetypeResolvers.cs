// InspectArchetypeResolvers.cs — reports the scene components that decide proxy-vs-full at placement time.
//
// WHY: the catalog is wired (48/48) and StreamedCityBuildingProxySwap count is ZERO in the built scene, so the
// build placed full prefabs. The deciding code is:
//   EditorAssembledBuildingArchetypeResolver  usesProxy = _preferProxyPrefabs && entry.proxyPrefab != null
//   StreamedCityCatalogArchetypeResolver      usesProxy = _preferProxyPrefabs && entry.useProxySwap && proxy != null
// plus CityBuildConfig / CityAreaRuntimeConfig.useProxyPrefabs. If a resolver's serialized catalog reference went
// null - which is exactly what deleting the 02_Shared catalog would do to a scene that referenced it - the choice
// silently falls back. This reads those fields instead of guessing.
//
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class InspectArchetypeResolvers
{
    private static readonly string[] TypeNames =
    {
        "EditorAssembledBuildingArchetypeResolver",
        "StreamedCityCatalogArchetypeResolver",
        "CityBuildConfig",
        "CityAreaRuntimeConfig",
        "WorldStreamedCityBuilder",
        "WorldBuildingMaterializer"
    };

    private static readonly string[] FieldNames =
    {
        "_catalog", "_preferProxyPrefabs", "_proxySwapDistanceMeters",
        "useProxyPrefabs", "buildingCatalog", "useProxySwap"
    };

    public static object Run()
    {
        var builder = new StringBuilder();
        builder.AppendLine("isPlaying=" + Application.isPlaying);

        for (var i = 0; i < TypeNames.Length; i++)
        {
            var type = ResolveType(TypeNames[i]);
            if (type == null)
            {
                builder.AppendLine();
                builder.AppendLine(TypeNames[i] + ": TYPE NOT LOADED");
                continue;
            }

            var instances = FindInLoadedScenes(type);
            builder.AppendLine();
            builder.AppendLine("=== " + TypeNames[i] + " (" + instances.Count + " in scene) ===");

            for (var n = 0; n < instances.Count; n++)
            {
                var component = instances[n];
                if (component == null) continue;

                builder.AppendLine("  " + Path(component.transform) +
                                   "  enabled=" + ((component is Behaviour b) ? b.enabled.ToString() : "n/a"));

                AppendFields(builder, component);
            }
        }

        return builder.ToString();
    }

    private static void AppendFields(StringBuilder builder, Component component)
    {
        var type = component.GetType();

        for (var f = 0; f < FieldNames.Length; f++)
        {
            var field = FindField(type, FieldNames[f]);
            if (field == null) continue;

            string value;
            try
            {
                var raw = field.GetValue(component);
                value = Describe(raw);
            }
            catch (Exception exception)
            {
                value = "<threw " + exception.GetType().Name + ">";
            }

            builder.AppendLine("      " + field.Name + " = " + value);
        }
    }

    private static string Describe(object raw)
    {
        if (raw == null) return "NULL";

        if (raw is Object unityObject)
        {
            if (unityObject == null) return "NULL (destroyed or missing asset)";
            var path = AssetDatabase.GetAssetPath(unityObject);
            return string.IsNullOrEmpty(path) ? unityObject.name : path;
        }

        return raw.ToString();
    }

    private static FieldInfo FindField(Type type, string name)
    {
        while (type != null)
        {
            var field = type.GetField(name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

            if (field != null) return field;
            type = type.BaseType;
        }

        return null;
    }

    private static List<Component> FindInLoadedScenes(Type type)
    {
        var found = new List<Component>(8);

        for (var s = 0; s < SceneManager.sceneCount; s++)
        {
            var scene = SceneManager.GetSceneAt(s);
            if (!scene.isLoaded) continue;

            var roots = scene.GetRootGameObjects();
            for (var r = 0; r < roots.Length; r++)
            {
                if (roots[r] == null) continue;
                found.AddRange(roots[r].GetComponentsInChildren(type, true));
            }
        }

        return found;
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
                if (types[i] != null && types[i].Name == simpleName &&
                    typeof(Component).IsAssignableFrom(types[i]))
                    return types[i];
        }

        return null;
    }

    private static string Path(Transform transform)
    {
        if (transform == null) return "<null>";

        var builder = new StringBuilder(128);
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
