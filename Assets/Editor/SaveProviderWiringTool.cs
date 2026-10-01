#if UNITY_EDITOR
// SaveProviderWiringTool.cs
// Author SaveManager's save providers ON the SaveManager GameObject, so startup stops self-provisioning them.
//
// THE SYMPTOM. Every world load logs nine near-identical lines before anything else happens:
//
//     [SaveManager] Auto-added missing provider WorldSaveProvider on 'SaveManager'.
//     ... PlayerSaveProvider, MapSaveProvider, ZombieSaveProvider, BuildingSaveProvider,
//         LootSaveProvider, PickupSaveProvider, JobSaveProvider, FactionSaveProvider
//
// WHY IT HAPPENS. The SaveManager GameObject in Boot.unity - which IS the running game - authors exactly ONE
// provider, CraftingSaveProvider. The other nine do not exist anywhere in the scene.
// SaveManager.EnsureDefaultProvidersPresent() therefore backfills them at runtime, and its own comment admits
// it is a legacy workaround: "Boot scene SaveManager historically shipped with only CraftingSaveProvider;
// ensure the full provider set exists."
//
// TWO THINGS THAT LOOK LIKE THE CAUSE AND ARE NOT - both cost real time here, so they are written down:
//
//   * [GameManager].prefab (Assets/02_Shared/Prefabs/Systems/GameManager) authors Building/Loot/Pickup
//     providers on ITS SaveManager, and it is tempting to conclude they are merely on the wrong GameObject.
//     They are not: Boot.unity contains ZERO prefab instances (`--- !u!1001` count is 0), so that prefab is
//     never instantiated by the running game and its providers never load. Reading the prefab tells you nothing
//     about the scene that boots.
//   * Boot.unity DOES contain the string "PrefabInstance", which is misleading: every component serialises an
//     `m_PrefabInstance: {fileID: 0}` field. Searching for that string reports a prefab instance where there is
//     none; search for `--- !u!1001` (the PrefabInstance class id) instead.
//
// WHY THIS IS A REAL FIX AND NOT TIDYING. AGENTS.md section 3 prefers scene-visible refs/components over
// auto-add at runtime. A component added at runtime is invisible in the inspector, so nobody can see what
// SaveManager owns - and the authored set and the live set can silently diverge, which is exactly what happened.
//
// WHY IT ALSO COPIES VALUES. Components are copied from the prefab's counterparts where they exist, because
// those carry a real ItemSaveRegistry reference. A bare AddComponent would be functionally equivalent today
// (the providers resolve their managers lazily with FindFirstObjectByType) but would quietly drop that wiring.
//
// WHY THE WORK IS DONE IN A QUEUED JOB. Editing and saving a scene touches AssetDatabase and is far too much
// work for an MCP call, which would time out and be re-executed ~10x. Run() is queued through EditorJobQueue
// and reports to artifacts/jobs/last-job.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    /// <summary>Authors SaveManager's save providers on the SaveManager GameObject in the Boot scene.</summary>
    internal static class SaveProviderWiringTool
    {
        private const string BootScenePath = "Assets/00_Scenes/00_Game/Boot.unity";

        private const string SaveManagerObjectName = "SaveManager";

        /// <summary>
        ///     The POPULATED registry. Two BuildingSaveRegistry assets exist and the other one
        ///     (Assets/ScriptableObjects/Buildings/BuildingSaveRegistry.asset, 513 bytes) has both lists empty, so
        ///     wiring it would look like a fix while restoring nothing.
        /// </summary>
        private const string BuildingSaveRegistryPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Save/BuildingSaveRegistry.asset";

        /// <summary>Read-only source of reference values. NEVER saved - see the missing-script check in Run.</summary>
        private const string ReferencePrefabPath =
            "Assets/02_Shared/Prefabs/Systems/GameManager/[GameManager].prefab";

        /// <summary>
        ///     Deliberately EXCLUDES CraftingSaveProvider: Boot.unity already authors one on SaveManager, so adding
        ///     a second would put two on the same GameObject and RefreshProviders would register it twice - it
        ///     dedupes instances, not types.
        /// </summary>
        private static readonly string[] ProviderTypeNames =
        {
            "Zombera.Systems.WorldSaveProvider",
            "Zombera.Systems.PlayerSaveProvider",
            "Zombera.Systems.MapSaveProvider",
            "Zombera.Systems.ZombieSaveProvider",
            "Zombera.Systems.BuildingSaveProvider",
            "Zombera.Systems.LootSaveProvider",
            "Zombera.Systems.PickupSaveProvider",
            "Zombera.Systems.JobSaveProvider",
            "Zombera.Systems.FactionSaveProvider"
        };

        /// <summary>Queues the fix and returns immediately, so no MCP call ever blocks on it.</summary>
        public static string QueueFix()
        {
            if (EditorJobQueue.TryBegin("fix:save-provider-wiring", Run, out var error))
                return "QUEUED save-provider wiring fix -> artifacts/jobs/last-job.txt";

            return "REFUSED: " + error;
        }

        [MenuItem("Zombera/Fixes/Wire Save Providers Onto SaveManager")]
        private static void RunMenu()
        {
            var status = QueueFix();
            if (status.StartsWith("REFUSED", StringComparison.Ordinal)) Debug.LogError("[SaveProviderWiring] " + status);
            else Debug.Log("[SaveProviderWiring] " + status);
        }

        private static EditorJobResult Run()
        {
            var scene = FindLoadedScene(BootScenePath);
            if (!scene.IsValid())
                return EditorJobResult.Failure("the Boot scene is not open; open " + BootScenePath + " and retry");

            // Refuse to save a scene that already had unsaved edits: SaveScene would commit those too, and
            // silently persisting somebody else's work in progress is worse than not fixing this yet.
            if (scene.isDirty)
            {
                return EditorJobResult.Failure(
                    "Boot scene has unsaved changes; save or discard them first so this fix cannot commit them");
            }

            var saveManager = FindInScene(scene, SaveManagerObjectName);
            if (saveManager == null)
                return EditorJobResult.Failure("no '" + SaveManagerObjectName + "' GameObject in " + BootScenePath);

            var report = new StringBuilder();
            var added = 0;
            var copiedValues = 0;
            var unresolved = 0;

            var referenceProviders = LoadReferenceProviders(out var referenceNote);
            report.AppendLine(referenceNote);

            try
            {
                for (var i = 0; i < ProviderTypeNames.Length; i++)
                {
                    var type = ResolveType(ProviderTypeNames[i]);
                    if (type == null)
                    {
                        report.AppendLine("  UNRESOLVED TYPE " + ProviderTypeNames[i]);
                        unresolved++;
                        continue;
                    }

                    if (saveManager.GetComponent(type) != null) continue;

                    var provider = saveManager.AddComponent(type);
                    added++;

                    if (!referenceProviders.TryGetValue(ProviderTypeNames[i], out var reference)) continue;

                    // Copy first, then keep: this is where the shared ItemSaveRegistry reference survives.
                    EditorUtility.CopySerialized(reference, provider);
                    copiedValues++;
                }

                WireBuildingSaveRegistry(saveManager, report);

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            finally
            {
                UnloadReferenceContents();
            }

            report.AppendLine("providersAdded=" + added + " valuesCopiedFromPrefab=" + copiedValues +
                              " unresolvedTypes=" + unresolved);
            report.AppendLine();
            report.AppendLine("[verification - save providers now authored on '" + SaveManagerObjectName + "']");
            AppendVerification(report, scene);
            AppendPrefabDiagnostics(report);

            return EditorJobResult.Success(report.ToString());
        }

        /// <summary>
        ///     Assigns BuildingSaveProvider's registry, which cannot resolve itself at runtime.
        /// </summary>
        /// <remarks>
        ///     The provider's EnsureReferences() looks the registry up with
        ///     <c>Resources.FindObjectsOfTypeAll&lt;BuildingSaveRegistry&gt;()</c>, and that only returns objects
        ///     already loaded or living under a Resources/ folder. The registry is at neither, and nothing
        ///     serialises a reference to it, so the lookup finds nothing and the field stays null.
        ///     <para>
        ///     The consequence is not a cosmetic error. OnLoad calls ClearExistingPieces() - which DESTROYS every
        ///     BuildPiece in the scene - and only then calls SpawnPiece per saved piece, where a null registry
        ///     logs "[BuildingSaveProvider] BuildingSaveRegistry is not assigned!" and returns. So loading a save
        ///     that has bases deletes the player's base and rebuilds none of it.
        ///     </para>
        /// </remarks>
        private static void WireBuildingSaveRegistry(GameObject saveManager, StringBuilder report)
        {
            var providerType = ResolveType("Zombera.Systems.BuildingSaveProvider");
            if (providerType == null)
            {
                report.AppendLine("buildingSaveRegistry: provider type not resolved - skipped");
                return;
            }

            var provider = saveManager.GetComponent(providerType) as MonoBehaviour;
            if (provider == null)
            {
                report.AppendLine("buildingSaveRegistry: provider not present - skipped");
                return;
            }

            var registry = AssetDatabase.LoadAssetAtPath<ScriptableObject>(BuildingSaveRegistryPath);
            if (registry == null)
            {
                report.AppendLine("buildingSaveRegistry: asset not found at " + BuildingSaveRegistryPath + " - skipped");
                return;
            }

            var serialized = new SerializedObject(provider);
            var field = serialized.FindProperty("buildingSaveRegistry");
            if (field == null)
            {
                report.AppendLine("buildingSaveRegistry: serialized field not found - skipped");
                return;
            }

            if (field.objectReferenceValue != null)
            {
                report.AppendLine("buildingSaveRegistry: already assigned (" +
                                  AssetDatabase.GetAssetPath(field.objectReferenceValue) + ") - left alone");
                return;
            }

            field.objectReferenceValue = registry;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            report.AppendLine("buildingSaveRegistry: ASSIGNED " + BuildingSaveRegistryPath);
        }

        private static void AppendVerification(StringBuilder report, Scene scene)
        {
            var saveManager = FindInScene(scene, SaveManagerObjectName);
            if (saveManager == null)
            {
                report.AppendLine("  verification failed: SaveManager not found after save");
                return;
            }

            var behaviours = saveManager.GetComponents<MonoBehaviour>();
            var names = new List<string>(behaviours.Length);
            for (var i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i];
                if (behaviour == null) continue;
                if (!IsSaveProvider(behaviour.GetType())) continue;
                names.Add(behaviour.GetType().Name + "(refs=" + CountAssignedReferences(behaviour) + ")");
            }

            report.AppendLine("  providersOnSaveManager=" + names.Count);
            for (var i = 0; i < names.Count; i++)
                report.AppendLine("    " + names[i]);

            var missing = 0;
            for (var i = 0; i < ProviderTypeNames.Length; i++)
            {
                var type = ResolveType(ProviderTypeNames[i]);
                if (type != null && saveManager.GetComponent(type) == null) missing++;
            }

            report.AppendLine("  stillMissing=" + missing + "  (a runtime auto-add of 0 is the goal)");
        }

        /// <summary>
        ///     Reports missing scripts in the reference prefab. That prefab currently cannot be saved at all -
        ///     "You are trying to save a Prefab with a missing script" on PortraitStudio - which is why this tool
        ///     never saves it, and it is worth surfacing because it blocks any prefab-side fix.
        /// </summary>
        private static void AppendPrefabDiagnostics(StringBuilder report)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ReferencePrefabPath);
            if (prefab == null) return;

            var components = prefab.GetComponentsInChildren<Component>(true);
            var missingScripts = 0;
            for (var i = 0; i < components.Length; i++)
            {
                if (components[i] == null) missingScripts++;
            }

            report.AppendLine();
            report.AppendLine("[reference prefab diagnostics] " + ReferencePrefabPath);
            report.AppendLine("  missingScripts=" + missingScripts +
                              (missingScripts > 0
                                  ? "  <-- this is why that prefab cannot be saved; unrelated to this fix"
                                  : string.Empty));
        }

        /// <summary>
        ///     Reads reference values out of the prefab WITHOUT saving it. Returns an empty map on any failure,
        ///     because a missing reference must degrade to a bare component rather than abort the fix.
        /// </summary>
        private static Dictionary<string, MonoBehaviour> LoadReferenceProviders(out string note)
        {
            var result = new Dictionary<string, MonoBehaviour>(ProviderTypeNames.Length);
            _referenceRoot = null;

            if (AssetDatabase.LoadAssetAtPath<GameObject>(ReferencePrefabPath) == null)
            {
                note = "referenceValues=(prefab not found; components added bare)";
                return result;
            }

            try
            {
                _referenceRoot = PrefabUtility.LoadPrefabContents(ReferencePrefabPath);
            }
            catch (Exception e)
            {
                note = "referenceValues=(prefab could not be loaded: " + e.GetType().Name + "; components added bare)";
                return result;
            }

            var host = FindDescendant(_referenceRoot.transform, SaveManagerObjectName);
            if (host == null)
            {
                note = "referenceValues=(no SaveManager in prefab; components added bare)";
                return result;
            }

            var found = 0;
            for (var i = 0; i < ProviderTypeNames.Length; i++)
            {
                var type = ResolveType(ProviderTypeNames[i]);
                if (type == null) continue;

                var provider = host.GetComponent(type) as MonoBehaviour;
                if (provider == null) continue;

                result[ProviderTypeNames[i]] = provider;
                found++;
            }

            note = "referenceValues=found " + found + " provider(s) in the prefab (read-only)";
            return result;
        }

        private static GameObject _referenceRoot;

        private static void UnloadReferenceContents()
        {
            if (_referenceRoot == null) return;

            PrefabUtility.UnloadPrefabContents(_referenceRoot);
            _referenceRoot = null;
        }

        private static bool IsSaveProvider(Type type)
        {
            var interfaces = type.GetInterfaces();
            for (var i = 0; i < interfaces.Length; i++)
            {
                if (string.Equals(interfaces[i].Name, "ISaveProvider", StringComparison.Ordinal)) return true;
            }

            return false;
        }

        /// <summary>Counts serialized object-reference fields that actually point at something.</summary>
        private static int CountAssignedReferences(MonoBehaviour behaviour)
        {
            try
            {
                var serialized = new SerializedObject(behaviour);
                var iterator = serialized.GetIterator();
                var assigned = 0;
                var enterChildren = true;

                while (iterator.NextVisible(enterChildren))
                {
                    enterChildren = false;
                    if (iterator.propertyType != SerializedPropertyType.ObjectReference) continue;
                    if (iterator.objectReferenceValue != null) assigned++;
                }

                return assigned;
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>
        ///     Reflection rather than a direct reference: this tool lives in the predefined editor assembly, and a
        ///     compile-time dependency on every gameplay assembly would make the tool fail to build whenever one
        ///     of them does.
        /// </summary>
        private static Type ResolveType(string fullName)
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                var type = assemblies[i].GetType(fullName, false);
                if (type != null) return type;
            }

            return null;
        }

        private static Scene FindLoadedScene(string path)
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (string.Equals(scene.path, path, StringComparison.OrdinalIgnoreCase)) return scene;
            }

            return default;
        }

        private static GameObject FindInScene(Scene scene, string name)
        {
            if (!scene.IsValid()) return null;

            var roots = scene.GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
            {
                var found = FindDescendant(roots[i].transform, name);
                if (found != null) return found;
            }

            return null;
        }

        private static GameObject FindDescendant(Transform root, string name)
        {
            if (root == null || string.IsNullOrEmpty(name)) return null;
            if (string.Equals(root.name, name, StringComparison.Ordinal)) return root.gameObject;

            for (var i = 0; i < root.childCount; i++)
            {
                var found = FindDescendant(root.GetChild(i), name);
                if (found != null) return found;
            }

            return null;
        }
    }
}
#endif
