// SceneCensus.cs — counts the objects in the OPEN scene so the load regression can be attributed to
// content volume rather than guessed at. Baseline to compare against: 73,182 colliders measured at 15:04
// on 2026-10-17 (artifacts/playtest/collider-census.txt), before World.unity grew by 321 MB.
//
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2) so running it triggers no project recompile.
// Each FindObjectsByType is a full-scene walk, so the count set is deliberately small.

using System;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class SceneCensus
{
    public static object Run()
    {
        var builder = new StringBuilder();

        builder.AppendLine("isPlaying=" + Application.isPlaying);
        builder.AppendLine("sceneCount=" + SceneManager.sceneCount);

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            builder.AppendLine("  scene[" + i + "] '" + scene.name + "' roots=" + scene.rootCount +
                               " loaded=" + scene.isLoaded + " path=" + scene.path);
        }

        var active = SceneManager.GetActiveScene();
        builder.AppendLine("active='" + active.name + "' roots=" + active.rootCount);

        builder.AppendLine("colliders=" + Count(typeof(Collider)));
        builder.AppendLine("meshRenderers=" + Count(typeof(MeshRenderer)));
        builder.AppendLine("skinnedRenderers=" + Count(typeof(SkinnedMeshRenderer)));
        builder.AppendLine("gameObjects=" + Count(typeof(Transform)));

        // The UMA question, answered by component TYPE rather than by guessing at names.
        builder.AppendLine("DynamicCharacterAvatar=" + CountByName("DynamicCharacterAvatar"));
        builder.AppendLine("UMAData=" + CountByName("UMAData"));
        builder.AppendLine("SurvivorController=" + CountByName("SurvivorController"));
        builder.AppendLine("CityPrefabRoadNetworkBuilder=" + CountByName("CityPrefabRoadNetworkBuilder"));

        return builder.ToString();
    }

    private static int Count(Type type) => Object.FindObjectsByType(type, FindObjectsSortMode.None).Length;

    private static string CountByName(string simpleName)
    {
        var type = ResolveType(simpleName);
        if (type == null)
            return "TYPE-NOT-LOADED";

        try
        {
            return Count(type).ToString();
        }
        catch (Exception exception)
        {
            return "THREW: " + exception.GetType().Name;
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
            catch (ReflectionTypeLoadException partial)
            {
                types = partial.Types;
            }
            catch (Exception)
            {
                continue;
            }

            if (types == null)
                continue;

            for (var i = 0; i < types.Length; i++)
            {
                var type = types[i];
                if (type != null && type.Name == simpleName && typeof(Component).IsAssignableFrom(type))
                    return type;
            }
        }

        return null;
    }
}
