// InspectBuilders.cs — the scene has TWO resolver/materializer stacks (WorldBuilder and WorldBuilderStack).
// This reports which CityPrefabRoadNetworkBuilder each resolver points at, because a null or stale _builder
// loads no catalog and the archetype resolver then silently falls back to full prefabs.
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class InspectBuilders
{
    public static object Run()
    {
        var builder = new StringBuilder();

        ReportWithField(builder, "EditorAssembledBuildingArchetypeResolver", "_builder");
        ReportWithField(builder, "StreamedCityCatalogArchetypeResolver", "_builder");
        ReportWithField(builder, "WorldBuildingMaterializer", "_archetypeResolverSource");
        ReportWithField(builder, "WorldBuildingMaterializer", "_resolver");
        ReportWithField(builder, "WorldBuildingMaterializer", "_stateManager");
        ReportWithField(builder, "WorldBuildingMaterializer", "_tileStream");
        ReportWithField(builder, "WorldBuildingMaterializer", "_viewRegistry");

        ReportInstances(builder, "CityPrefabRoadNetworkBuilder");
        ReportInstances(builder, "WorldBuilderService");
        ReportInstances(builder, "WorldStreamedCityBuilder");

        return builder.ToString();
    }

    private static void ReportWithField(StringBuilder builder, string typeName, string fieldName)
    {
        var type = ResolveType(typeName);
        if (type == null)
        {
            builder.AppendLine(typeName + ": TYPE NOT LOADED");
            return;
        }

        var instances = FindInLoadedScenes(type);
        builder.AppendLine("=== " + typeName + " (" + instances.Count + ")  field '" + fieldName + "' ===");

        for (var i = 0; i < instances.Count; i++)
        {
            var component = instances[i];
            if (component == null) continue;

            var field = FindField(type, fieldName);
            var value = "<no such field>";

            if (field != null)
            {
                try
                {
                    var raw = field.GetValue(component);
                    value = raw == null ? "NULL" : raw.ToString();
                    if (raw is Object unityObject && unityObject == null) value = "NULL (destroyed)";
                }
                catch (Exception exception)
                {
                    value = "<threw " + exception.GetType().Name + ">";
                }
            }

            builder.AppendLine("  " + Path(component.transform) + "  ->  " + value);
        }

        builder.AppendLine();
    }

    private static void ReportInstances(StringBuilder builder, string typeName)
    {
        var type = ResolveType(typeName);
        if (type == null)
        {
            builder.AppendLine(typeName + ": TYPE NOT LOADED");
            return;
        }

        var instances = FindInLoadedScenes(type);
        builder.AppendLine("=== " + typeName + " (" + instances.Count + ") ===");

        for (var i = 0; i < instances.Count; i++)
            if (instances[i] != null)
                builder.AppendLine("  " + Path(instances[i].transform));

        builder.AppendLine();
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
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException partial) { types = partial.Types; }
            catch (Exception) { continue; }

            if (types == null) continue;

            for (var i = 0; i < types.Length; i++)
                if (types[i] != null && types[i].Name == simpleName && typeof(Component).IsAssignableFrom(types[i]))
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
