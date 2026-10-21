#if UNITY_EDITOR
// SurvivorSceneWiring.cs
// Authors the region-materialisation graph into Boot.unity so survivors can actually spawn.
//
// THE BUG, VERIFIED. RegionManager drives both materialisers in one method:
//     zombieSpawner?.SpawnForRegion(region, region.zombiePopulation, region.RuntimeZombies);
//     survivorSpawner?.SpawnForRegion(region, region.survivorGroups, region.RuntimeSurvivors);
// Every hop is null-conditional, so an unassigned reference produces no survivor, no error and no log.
// RegionManager was in NO scene, so WorldSimulationManager's
// `regionManager?.UpdateRegionStatsFromSimulation(...)` no-opped, and the groups SurvivorManager
// simulates were never materialised by anything.
//
// WHY Boot.unity AND NOT THE WORLD SCENE. WorldRuntimeProvisioner creates twelve runtime systems blind
// via AddComponent and deliberately SKIPS RegionManager, documenting why: it holds serialized references
// that AddComponent would leave null. The project's established answer to that is visible in Boot.unity
// itself - ZombieManager is scene-authored there WITH its defaultZombiePrefab assigned, and
// FindOrCreateWorldComponent prefers the existing component over creating one. RegionManager follows the
// same pattern. Boot.unity is a normal scene, not the regenerated ~1.78 GB world scene, so authoring here
// is durable.
//
// TWO MISTAKES THIS FILE ALREADY MADE, AND WHAT THEY TAUGHT.
//
// 1. `m_EditorClassIdentifier` IS A CACHED STRING THAT GOES STALE ON RENAME. RegionZombieMaterializer was
//    renamed FROM Zombera.World.Spawning.ZombieSpawner, and Boot.unity still carries a component whose
//    identifier reads `...ZombieSpawner` while its `m_Script` GUID is RegionZombieMaterializer's. Searching
//    for the NEW name therefore reported "not in this scene" for a component that WAS in this scene. The
//    durable key is the script GUID in the .cs.meta; the identifier is a display cache. Check the GUID.
//
// 2. SEARCHING ONLY THE HOST CREATES DUPLICATES. `host.GetComponent(type)` cannot see a component that
//    already exists elsewhere in the scene, so this tool added a second RegionZombieMaterializer next to
//    the pre-existing (disabled) one rather than adopting it. A component lookup here must be SCENE-WIDE,
//    and the winner must be the instance the owning field already references - otherwise a re-run silently
//    re-points a working reference at a fresh, unwired copy.
//
// IDEMPOTENT. Re-running adopts the components the fields already point at, removes any extra copy of the
// three managed types, re-asserts the four references and writes nothing when nothing changed.
//
// HOW IT EDITS THE SCENE WITHOUT TOUCHING YOUR WORK. Boot.unity is opened ADDITIVELY and saved on its
// own, so whatever scene you have open is neither closed, dirtied nor saved. It refuses to run if any
// open scene is dirty, or if Boot.unity is already open.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Core;

namespace Zombera.Editor
{
    /// <summary>Authors RegionManager and its two materialisers into Boot.unity.</summary>
    public static class SurvivorSceneWiring
    {
        private const string ScenePath = "Assets/00_Scenes/00_Game/Boot.unity";
        private const string SurvivorPrefabPath = "Assets/Survivor.prefab";

        /// <summary>
        ///     Resolved from the GUID ZombieManager.defaultZombiePrefab already uses
        ///     (159d3a1ccfbc58d4fa06369335a4efa7), so the region path and the ambient path share one zombie.
        /// </summary>
        private const string ZombiePrefabPath = "Assets/02_Shared/Prefabs/Systems/Zombies/Zombie Type1.prefab";

        private const string OutputRelativeDir = "artifacts/civilian-optimiser";

        /// <summary>Matches the provisioner's own runtime root name, so the graph lands with its siblings.</summary>
        private const string HostName = "RuntimeWorldSystems";

        /// <summary>The three types this tool owns. Any extra copy of one of these is a duplicate.</summary>
        private static readonly string[] ManagedTypes =
        {
            "RegionManager",
            "RegionZombieMaterializer",
            "SurvivorSpawner"
        };

        public static string Queue() =>
            EditorJobQueue.TryBegin("survivor-scene-wiring", Run, out var error)
                ? "queued"
                : "refused: " + error;

        private static EditorJobResult Run()
        {
            var log = new StringBuilder();
            log.AppendLine("SURVIVOR SCENE WIRING (authors the region graph)");
            log.AppendLine("scene=" + ScenePath);

            log.AppendLine();
            log.AppendLine("--- open scenes at start ---");
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                log.AppendLine("  " + s.name + " dirty=" + s.isDirty + " loaded=" + s.isLoaded);
                if (s.isDirty)
                    return Finish(log, "REFUSED: scene '" + s.name + "' is dirty. Save or discard it first.");
            }

            var alreadyOpen = SceneManager.GetSceneByPath(ScenePath);
            if (alreadyOpen.IsValid() && alreadyOpen.isLoaded)
                return Finish(log, "REFUSED: " + ScenePath + " is already open. Close it first.");

            var survivorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SurvivorPrefabPath);
            if (survivorPrefab == null)
                return Finish(log, "FAILED: " + SurvivorPrefabPath + " not found. Run SurvivorPrefabBuilder first.");

            var survivorController = survivorPrefab.GetComponent(FindType("SurvivorController"));
            if (survivorController == null)
                return Finish(log, "FAILED: " + SurvivorPrefabPath + " has no SurvivorController component.");

            Scene scene = default;
            try
            {
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
                if (!scene.IsValid())
                    return Finish(log, "FAILED: could not open " + ScenePath + " additively.");

                log.AppendLine();
                log.AppendLine("--- authoring ---");

                var host = FindOrCreateHost(scene, log);
                var changed = AuthorGraph(scene, host, survivorController, log);
                if (changed < 0)
                    return Finish(log, "FAILED: could not resolve the region graph (see MISSING TYPE above).");

                log.AppendLine("  changes=" + changed);

                if (changed == 0)
                    return Finish(log, "OK: region graph already correct; nothing written.", success: true);

                EditorSceneManager.MarkSceneDirty(scene);
                var saved = EditorSceneManager.SaveScene(scene);
                log.AppendLine("  saveScene=" + saved);
                if (!saved)
                    return Finish(log, "FAILED: SaveScene returned false; the scene was NOT written.");

                return Finish(log, "OK: region graph authored and Boot.unity saved.", success: true);
            }
            catch (Exception exception)
            {
                log.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                log.AppendLine(exception.StackTrace ?? "(no stack)");
                return EditorJobResult.Failure(exception.Message, log.ToString());
            }
            finally
            {
                if (scene.IsValid() && scene.isLoaded)
                    EditorSceneManager.CloseScene(scene, true);

                WriteReport(log);
            }
        }

        /// <summary>Resolves the graph, wires it, and reports how many writes it took.</summary>
        /// <returns>Number of changes, or -1 when a managed type could not be resolved.</returns>
        private static int AuthorGraph(Scene scene, GameObject host, Component survivorController, StringBuilder log)
        {
            // RegionManager first: it is the owner whose existing references decide which instance of each
            // materialiser is the canonical one.
            var regionManager = EnsureComponentInScene(scene, host, ManagedTypes[0], null, log);
            if (regionManager == null)
                return -1;

            var zombieMaterializer = EnsureComponentInScene(scene, host, ManagedTypes[1],
                ReadRef(regionManager, "zombieSpawner", log), log);
            var survivorSpawner = EnsureComponentInScene(scene, host, ManagedTypes[2],
                ReadRef(regionManager, "survivorSpawner", log), log);

            if (zombieMaterializer == null || survivorSpawner == null)
                return -1;

            var changed = 0;
            changed += Assign(regionManager, "zombieSpawner", zombieMaterializer, log);
            changed += Assign(regionManager, "survivorSpawner", survivorSpawner, log);
            changed += Assign(survivorSpawner, "survivorPrefab", survivorController, log);

            // The field is `zombiePrefabFallback`, NOT `zombiePrefab`. The wrong name does not throw - it
            // hits the MISSING FIELD branch and leaves the reference null, which is this whole file's bug.
            changed += AssignZombiePrefab(zombieMaterializer, log);

            // A disabled MonoBehaviour still runs when called directly, so RegionManager would reach it -
            // but it is not what the scene author intended, and `enabled` is a lie about intent either way.
            changed += EnsureEnabled(zombieMaterializer, log);

            return changed;
        }

        private static int AssignZombiePrefab(Component zombieMaterializer, StringBuilder log)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ZombiePrefabPath);
            if (prefab == null)
            {
                log.AppendLine("  MISSING " + ZombiePrefabPath + "; zombiePrefabFallback left unassigned." +
                               " ZombieManager still handles ambient zombies.");
                return 0;
            }

            // GetComponent(Type) matches subclasses, and the zombie prefab stores a ZombieAI, which derives
            // from ZombieController - so this resolves to the derived component the field can legally hold.
            var zombieController = prefab.GetComponent(FindType("ZombieController"));
            if (zombieController == null)
            {
                log.AppendLine("  MISSING ZombieController on " + prefab.name + "; left unassigned.");
                return 0;
            }

            log.AppendLine("  zombie prefab: " + prefab.name + " -> " + zombieController.GetType().Name);
            return Assign(zombieMaterializer, "zombiePrefabFallback", zombieController, log);
        }

        private static GameObject FindOrCreateHost(Scene scene, StringBuilder log)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == HostName)
                {
                    log.AppendLine("  host: existing '" + HostName + "'");
                    return root;
                }
            }

            var host = new GameObject(HostName);
            SceneManager.MoveGameObjectToScene(host, scene);
            log.AppendLine("  host: created '" + HostName + "'");
            return host;
        }

        /// <summary>
        ///     Adopts an existing instance of <paramref name="typeName" /> from ANYWHERE in the scene, or adds
        ///     one to the host. Extra copies are removed, because a second materialiser of the same type is
        ///     a silent double-spawn waiting for someone to wire it up.
        /// </summary>
        /// <param name="preferred">
        ///     The instance the owning field already points at. It wins over scene order, so a re-run can
        ///     never re-point a working reference at a fresh, unwired copy.
        /// </param>
        private static Component EnsureComponentInScene(Scene scene, GameObject host, string typeName,
            Component preferred, StringBuilder log)
        {
            var type = FindType(typeName);
            if (type == null)
            {
                log.AppendLine("  MISSING TYPE " + typeName);
                return null;
            }

            var existing = FindAllInScene(scene, type);
            log.AppendLine("  " + typeName + " -> " + type.FullName + " (" + existing.Count + " already in scene)");

            var keep = PickCanonical(existing, preferred);
            RemoveDuplicates(existing, keep, log);

            if (keep != null)
            {
                log.AppendLine("    kept on '" + keep.gameObject.name + "'");
                return keep;
            }

            var added = host.AddComponent(type);
            log.AppendLine("    added to '" + host.name + "'");
            return added;
        }

        private static Component PickCanonical(List<Component> existing, Component preferred)
        {
            if (existing.Count == 0)
                return null;

            if (preferred != null)
                for (var i = 0; i < existing.Count; i++)
                    if (existing[i] == preferred)
                        return preferred;

            return existing[0];
        }

        private static void RemoveDuplicates(List<Component> existing, Component keep, StringBuilder log)
        {
            for (var i = 0; i < existing.Count; i++)
            {
                if (existing[i] == null || existing[i] == keep)
                    continue;

                log.AppendLine("    DUPLICATE removed from '" + existing[i].gameObject.name + "'");
                UnityEngine.Object.DestroyImmediate(existing[i]);
            }
        }

        private static List<Component> FindAllInScene(Scene scene, Type type)
        {
            var found = new List<Component>(4);
            foreach (var root in scene.GetRootGameObjects())
            {
                var components = root.GetComponentsInChildren(type, true);
                for (var i = 0; i < components.Length; i++)
                    if (components[i] != null)
                        found.Add(components[i]);
            }

            return found;
        }

        private static Component ReadRef(Component owner, string fieldName, StringBuilder log)
        {
            if (owner == null)
                return null;

            var property = new SerializedObject(owner).FindProperty(fieldName);
            if (property == null)
            {
                log.AppendLine("  MISSING FIELD " + owner.GetType().Name + "." + fieldName + " (cannot read owner)");
                return null;
            }

            var current = property.objectReferenceValue as Component;
            if (current != null)
                log.AppendLine("  " + owner.GetType().Name + "." + fieldName + " -> existing '" +
                               current.gameObject.name + "'");
            return current;
        }

        private static int EnsureEnabled(Component component, StringBuilder log)
        {
            if (component == null)
                return 0;

            var serialized = new SerializedObject(component);
            var enabled = serialized.FindProperty("m_Enabled");
            if (enabled == null || enabled.boolValue)
                return 0;

            enabled.boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            log.AppendLine("  " + component.GetType().Name + " on '" + component.gameObject.name +
                           "' enabled (was disabled)");
            return 1;
        }

        private static int Assign(Component owner, string fieldName, UnityEngine.Object value, StringBuilder log)
        {
            if (owner == null || value == null)
            {
                log.AppendLine("  SKIP " + fieldName + ": owner or value null");
                return 0;
            }

            var serialized = new SerializedObject(owner);
            var property = serialized.FindProperty(fieldName);
            if (property == null)
            {
                log.AppendLine("  MISSING FIELD " + owner.GetType().Name + "." + fieldName);
                return 0;
            }

            if (property.objectReferenceValue == value)
            {
                log.AppendLine("  " + owner.GetType().Name + "." + fieldName + " already correct");
                return 0;
            }

            property.objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            log.AppendLine("  " + owner.GetType().Name + "." + fieldName + " -> " + value.name);
            return 1;
        }

        /// <summary>
        ///     Resolves a type by name without guessing its namespace - namespaces are not derivable from
        ///     a folder path, and a wrong guess reports a component missing while it exists.
        /// </summary>
        private static Type FindType(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();

            foreach (var assembly in assemblies)
            {
                var exact = assembly.GetType(name, false);
                if (exact != null) return exact;
            }

            Type simpleMatch = null;
            var suffix = "." + name;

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
                    simpleMatch ??= type.Name == name ? type : null;
                }
            }

            return simpleMatch;
        }

        private static void WriteReport(StringBuilder log)
        {
            try
            {
                var dir = Path.Combine(Directory.GetCurrentDirectory(), OutputRelativeDir);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "scene-wiring.txt"), log.ToString(), new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[SurvivorSceneWiring] could not write report: " + exception.Message);
            }
        }

        private static EditorJobResult Finish(StringBuilder log, string message, bool success = false)
        {
            log.AppendLine();
            log.AppendLine(message);
            return success ? EditorJobResult.Success(log.ToString()) : EditorJobResult.Failure(message, log.ToString());
        }

        [MenuItem("Zombera/Content/Wire Survivor Spawner Into Boot Scene", priority = 1103)]
        private static void MenuWire()
        {
            if (Queue() == "queued") return;
            Debug.LogWarning("[SurvivorSceneWiring] refused; another job is running.");
        }
    }
}
#endif
