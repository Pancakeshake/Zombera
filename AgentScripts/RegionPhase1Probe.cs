// RegionPhase1Probe.cs
// EMPIRICAL MEASUREMENT of the region/civilian subsystem, run through `unity command run_script`.
//
// Outside Assets/ on purpose (AGENTS.md section 8 rule 2): a file under Assets/ is imported as project
// source and triggers a real recompile, which is the cost run_script exists to avoid.
//
// Everything is resolved BY NAME through reflection. That is deliberate: the probe must keep compiling
// even if a type is renamed, and a compile error in a probe is indistinguishable from "the subsystem is
// missing" when read from a CLI transcript. Nothing here mutates the scene except OpenBoot(), which
// refuses unless every open scene is clean.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class RegionPhase1Probe
{
    private static readonly string[] Interesting =
    {
        "RegionManager",
        "RegionZombieMaterializer",
        "SurvivorSpawner",
        "WorldSimulationManager",
        "SurvivorManager",
        "HordeManager",
        "WorldEventSystem",
        "WorldManager",
        "WorldStateSimulationBridge",
        "ZombieManager",
        "AITickManager",
        "SurvivorController",
        "ZombieController"
    };

    // ---------------------------------------------------------------- edit mode: scene inventory

    public static string Scenes()
    {
        var report = new StringBuilder();
        report.AppendLine("=== open scenes ===");
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            report.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "  [{0}] '{1}' path='{2}' loaded={3} dirty={4} roots={5}",
                i, scene.name, scene.path, scene.isLoaded, scene.isDirty, scene.isLoaded ? scene.rootCount : 0));
        }

        var active = SceneManager.GetActiveScene();
        report.AppendLine("active='" + active.name + "' path='" + active.path + "'");
        report.AppendLine("isPlaying=" + Application.isPlaying);
        return report.ToString();
    }

    /// <summary>Opens Boot single, but only when no open scene has unsaved changes.</summary>
    public static string OpenBoot()
    {
        const string bootPath = "Assets/00_Scenes/00_Game/Boot.unity";

        var dirty = new List<string>();
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.isDirty) dirty.Add(scene.name);
        }

        if (dirty.Count > 0)
            return "REFUSED: dirty scene(s) " + string.Join(", ", dirty) + " - not discarding unsaved work.";

        var previous = SceneManager.GetActiveScene().name;
        var boot = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
            bootPath, UnityEditor.SceneManagement.OpenSceneMode.Single);

        if (!boot.IsValid())
            return "FAILED: could not open " + bootPath;

        return "OK: was='" + previous + "' now active='" + SceneManager.GetActiveScene().name +
               "' dirty=" + SceneManager.GetActiveScene().isDirty;
    }

    // ---------------------------------------------------------------- play mode: the measurement

    /// <summary>
    ///     Puts the session back into GameState.Playing. WorldManager's simulation tick advances on
    ///     scaled deltaTime, so a paused session cannot accumulate a tick and would report the region graph
    ///     as present-but-never-driven.
    /// </summary>
    public static string Resume()
    {
        var type = FindType("GameManager");
        var instance = All(type).FirstOrDefault();
        if (instance == null) return "no GameManager";

        var setter = type.GetMethod("SetGameState",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (setter == null) return "GameManager has no SetGameState";

        var stateType = setter.GetParameters()[0].ParameterType;
        var playing = Enum.Parse(stateType, "Playing");
        setter.Invoke(instance, new[] { playing });

        return "CurrentState=" + ReadMember(instance, "CurrentState");
    }

    public static string PlayState()
    {
        var report = new StringBuilder();
        report.AppendLine("REGION SUBSYSTEM - PLAY MODE MEASUREMENT");
        report.AppendLine("utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        report.AppendLine("isPlaying=" + Application.isPlaying);
        report.AppendLine();

        AppendScenes(report);
        AppendGameManagerState(report);
        AppendCounts(report);
        AppendRuntimeRoot(report);
        AppendRegionManagers(report);
        AppendSimulationManagers(report);
        AppendMaterializers(report);

        var text = report.ToString();
        return Persist("play-state", text);
    }

    private static void AppendScenes(StringBuilder report)
    {
        report.AppendLine("--- loaded scenes ---");
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            report.AppendLine("  '" + scene.name + "' loaded=" + scene.isLoaded + " roots=" + scene.rootCount);
        }

        report.AppendLine("  sceneCount=" + SceneManager.sceneCount + " (DontDestroyOnLoad does not appear here)");
        report.AppendLine();
    }

    private static void AppendGameManagerState(StringBuilder report)
    {
        report.AppendLine("--- GameManager ---");
        var managerType = FindType("GameManager");
        if (managerType == null)
        {
            report.AppendLine("  type GameManager NOT FOUND");
            report.AppendLine();
            return;
        }

        foreach (var instance in All(managerType))
        {
            report.AppendLine("  " + Describe(instance));
            report.AppendLine("    CurrentState=" + ReadMember(instance, "CurrentState"));
        }

        report.AppendLine();
    }

    private static void AppendCounts(StringBuilder report)
    {
        report.AppendLine("--- component counts (FindObjectsByType, inactive included) ---");
        foreach (var name in Interesting)
        {
            var type = FindType(name);
            if (type == null)
            {
                report.AppendLine("  " + name + ": TYPE NOT FOUND");
                continue;
            }

            var instances = All(type);
            report.AppendLine("  " + name + ": " + instances.Count);
        }

        report.AppendLine();
        AppendCharacterCounts(report);
    }

    /// <summary>
    ///     SurvivorController / ZombieController need an ACTIVE vs INACTIVE split. SurvivorSpawner.Awake
    ///     prewarms a pool by instantiating its prefab and deactivating the copies, so a plain count of
    ///     SurvivorController objects reports the POOL SIZE, not how many survivors the region path
    ///     materialised. Reporting only the total would turn a pooled prefab into a fake "it works".
    /// </summary>
    private static void AppendCharacterCounts(StringBuilder report)
    {
        foreach (var name in new[] { "SurvivorController", "ZombieController" })
        {
            var type = FindType(name);
            if (type == null)
            {
                report.AppendLine("--- " + name + " --- TYPE NOT FOUND");
                continue;
            }

            var instances = All(type);
            var active = 0;
            var inactive = 0;
            var byScene = new Dictionary<string, int>(StringComparer.Ordinal);
            var byParent = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var component in instances)
            {
                if (component.gameObject.activeInHierarchy) active++;
                else inactive++;

                var scene = SceneOf(component);
                byScene[scene] = byScene.TryGetValue(scene, out var sceneCount) ? sceneCount + 1 : 1;

                var parent = component.transform.parent;
                var parentName = parent == null ? "<root>" : parent.name;
                byParent[parentName] = byParent.TryGetValue(parentName, out var parentCount)
                    ? parentCount + 1
                    : 1;
            }

            report.AppendLine("--- " + name + " ---");
            report.AppendLine("  total=" + instances.Count + " activeInHierarchy=" + active + " inactive=" + inactive);

            foreach (var pair in byScene) report.AppendLine("    scene '" + pair.Key + "': " + pair.Value);
            foreach (var pair in byParent) report.AppendLine("    parent '" + pair.Key + "': " + pair.Value);
        }

        report.AppendLine();
    }

    private static void AppendRuntimeRoot(StringBuilder report)
    {
        report.AppendLine("--- RuntimeWorldSystems root ---");
        var root = GameObject.Find("RuntimeWorldSystems");
        if (root == null)
        {
            report.AppendLine("  GameObject 'RuntimeWorldSystems' NOT FOUND (destroyed or never loaded)");
        }
        else
        {
            report.AppendLine("  found in scene '" + root.scene.name + "' activeInHierarchy=" + root.activeInHierarchy);
            foreach (var component in root.GetComponents<Component>())
                report.AppendLine("    component: " + (component == null ? "<missing script>" : component.GetType().FullName));
        }

        report.AppendLine();
    }

    private static void AppendRegionManagers(StringBuilder report)
    {
        report.AppendLine("--- RegionManager instances ---");
        var type = FindType("RegionManager");
        var instances = type == null ? new List<Component>() : All(type);
        report.AppendLine("  count=" + instances.Count);

        foreach (var instance in instances)
        {
            report.AppendLine("  " + Describe(instance) + " enabled=" + ((Behaviour)instance).enabled);
            AppendFieldValues(report, instance, "    ");
            AppendRegions(report, instance);
        }

        report.AppendLine();
    }

    private static void AppendRegions(StringBuilder report, Component regionManager)
    {
        var regions = ReadMember(regionManager, "Regions") as IEnumerable;
        if (regions == null)
        {
            report.AppendLine("    Regions=<unreadable>");
            return;
        }

        var index = 0;
        foreach (var region in regions)
        {
            if (region == null) continue;

            report.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "    region[{0}] id={1} layer={2} materialized={3} zombies={4} survivorGroups={5} runtimeZombies={6} runtimeSurvivors={7}",
                index++,
                ReadMember(region, "regionId"),
                ReadMember(region, "ActiveLayer"),
                ReadMember(region, "RuntimeMaterialized"),
                ReadMember(region, "zombiePopulation"),
                CountOf(ReadMember(region, "survivorGroups")),
                CountOf(ReadMember(region, "RuntimeZombies")),
                CountOf(ReadMember(region, "RuntimeSurvivors"))));
        }

        if (index == 0) report.AppendLine("    (Regions is empty)");
    }

    private static void AppendSimulationManagers(StringBuilder report)
    {
        report.AppendLine("--- WorldSimulationManager instances ---");
        var type = FindType("WorldSimulationManager");
        var instances = type == null ? new List<Component>() : All(type);
        report.AppendLine("  count=" + instances.Count);

        foreach (var instance in instances)
        {
            report.AppendLine("  " + Describe(instance) + " enabled=" + ((Behaviour)instance).enabled);
            AppendFieldValues(report, instance, "    ");
        }

        report.AppendLine();
    }

    private static void AppendMaterializers(StringBuilder report)
    {
        foreach (var name in new[] { "RegionZombieMaterializer", "SurvivorSpawner" })
        {
            report.AppendLine("--- " + name + " instances ---");
            var type = FindType(name);
            var instances = type == null ? new List<Component>() : All(type);
            report.AppendLine("  count=" + instances.Count);

            foreach (var instance in instances)
            {
                report.AppendLine("  " + Describe(instance) + " enabled=" + ((Behaviour)instance).enabled);
                AppendFieldValues(report, instance, "    ");
            }

            report.AppendLine();
        }
    }

    // ---------------------------------------------------------------- reflection plumbing

    /// <summary>
    ///     Prints every serialized-looking field: Unity object references by value (or &lt;NULL&gt;), collections
    ///     by count, primitives by value. A null reference is the answer this probe exists to produce, so it is
    ///     printed explicitly instead of being omitted.
    /// </summary>
    private static void AppendFieldValues(StringBuilder report, object target, string indent)
    {
        var type = target.GetType();

        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (field.IsDefined(typeof(NonSerializedAttribute), false)) continue;

            object value;
            try
            {
                value = field.GetValue(target);
            }
            catch (Exception exception)
            {
                report.AppendLine(indent + field.Name + " = <threw " + exception.GetType().Name + ">");
                continue;
            }

            report.AppendLine(indent + field.Name + " = " + Format(value));
        }
    }

    private static string Format(object value)
    {
        if (value == null) return "<NULL>";

        if (value is UnityEngine.Object unityObject)
            return unityObject == null
                ? "<NULL (destroyed)>"
                : unityObject.GetType().Name + " '" + unityObject.name + "' scene='" + SceneOf(unityObject) + "'";

        if (value is string text) return "\"" + text + "\"";

        if (value is IEnumerable enumerable and not string)
            return value.GetType().Name + " count=" + CountOf(enumerable);

        if (value is bool || value is int || value is float || value is double || value is Vector2 || value is Vector3)
            return Convert.ToString(value, CultureInfo.InvariantCulture);

        return value.GetType().Name;
    }

    private static int CountOf(object value)
    {
        if (value is not IEnumerable enumerable || value is string) return -1;

        var count = 0;
        foreach (var _ in enumerable) count++;
        return count;
    }

    private static string Describe(Component component)
    {
        if (component == null) return "<destroyed component>";
        return component.GetType().FullName + " on '" + component.gameObject.name +
               "' scene='" + SceneOf(component) + "'";
    }

    private static string SceneOf(UnityEngine.Object unityObject)
    {
        if (unityObject == null) return "<none>";

        return unityObject switch
        {
            GameObject gameObject => gameObject.scene.name,
            Component component => component.gameObject.scene.name,
            _ => "<asset>"
        };
    }

    private static object ReadMember(object target, string memberName)
    {
        if (target == null) return null;

        var type = target.GetType();
        var property = type.GetProperty(memberName,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (property != null && property.CanRead)
        {
            try
            {
                return property.GetValue(target);
            }
            catch (Exception)
            {
                return "<threw>";
            }
        }

        var field = type.GetField(memberName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (field == null) return "<no member " + memberName + ">";

        try
        {
            return field.GetValue(target);
        }
        catch (Exception)
        {
            return "<threw>";
        }
    }

    private static List<Component> All(Type type)
    {
        var objects = UnityEngine.Object.FindObjectsByType(
            type, FindObjectsInactive.Include, FindObjectsSortMode.None);
        return objects.OfType<Component>().Where(component => component != null).ToList();
    }

    /// <summary>Resolves a type by SIMPLE name without guessing its namespace.</summary>
    private static Type FindType(string simpleName)
    {
        if (string.IsNullOrEmpty(simpleName)) return null;

        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        var suffix = "." + simpleName;
        Type simpleMatch = null;

        foreach (var assembly in assemblies)
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (Exception)
            {
                continue;
            }

            foreach (var type in types)
            {
                if (type.FullName == null) continue;
                if (type.FullName.EndsWith(suffix, StringComparison.Ordinal)) return type;
                if (type.Name == simpleName) simpleMatch ??= type;
            }
        }

        return simpleMatch;
    }

    private static string Persist(string stem, string text)
    {
        var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        var directory = Path.Combine(projectRoot, "artifacts", "region-phase1");
        Directory.CreateDirectory(directory);

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(directory, stem + "-" + stamp + ".txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));

        var latest = Path.Combine(directory, stem + "-latest.txt");
        File.WriteAllText(latest, text, new UTF8Encoding(false));

        return "writtenTo=" + latest + Environment.NewLine + text;
    }
}
