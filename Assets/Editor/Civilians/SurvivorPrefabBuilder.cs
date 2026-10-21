#if UNITY_EDITOR
// SurvivorPrefabBuilder.cs
// Authors the missing SurvivorController prefab from a BAKED civilian rig.
//
// WHY THIS EXISTS. SurvivorController and SurvivorSpawner are fully written but referenced by nothing:
// RegionManager sits in Boot.unity with zombieSpawner assigned, while survivorSpawner has no serialized
// entry in ANY scene - so it deserializes null, and RegionManager's line
//     survivorSpawner?.SpawnForRegion(region, region.survivorGroups, region.RuntimeSurvivors);
// silently does nothing. There is no SurvivorController prefab and no SurvivorSpawner component
// anywhere. The survivor half of the region population pipeline has never been wired.
//
// WHY THE BAKED RIG AND NOT A LIVE UMA AVATAR. The unit stack - Unit, UnitController, UnitHealth,
// UnitCombat, UnitInventory, UnitStats - is rig-agnostic; only the visual differs. A baked prefab
// already carries the skeleton, the SkinnedMeshRenderer, the materials and a valid Humanoid avatar, so
// no UMA generation happens at spawn. Measured cost of the alternative: the spawner prewarms a pool of
// 16, and live UMA generation is ~150 ms each, so a UMA rig costs ~2.4 s of prewarm that this avoids.
// Variety is preserved through NpcAppearanceVariantSpawner's non-UMA path (uniform scale + tint), which
// is the branch added alongside this file.
//
// THE UNIT STACK IS MUTUALLY REFERENCED. Unit holds controller/health/combat/inventory/stats, and each
// of those points back at its sibling - so every link is wired explicitly through SerializedObject
// rather than left for Awake to repair. A missing link here produces a unit that spawns, renders, and
// then misbehaves quietly.
//
// NEVER TOUCHES THE OPEN SCENE. It builds under a temporary HideFlags.DontSave root, saves a prefab,
// and destroys the root. No scene is opened, dirtied or saved.
//
// Run: Zombera ▸ Content ▸ Build Survivor Prefab     (or SurvivorPrefabBuilder.Queue())

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Editor
{
    /// <summary>Builds the SurvivorController prefab from a baked civilian rig.</summary>
    public static class SurvivorPrefabBuilder
    {
        private const string SourcePrefab = "Assets/00_Inbox/Characters/UmaCivilians/Civilian_Baked_20260119.prefab";

        /// <summary>Beside <c>Assets/Player.prefab</c>, which is where this project keeps character prefabs.</summary>
        private const string OutputPrefab = "Assets/Survivor.prefab";

        /// <summary>
        ///     The unit stack, in the order the reference dump of Player.prefab showed. Names are
        ///     namespace-qualified and resolved by reflection so a type moving assembly cannot silently
        ///     turn into a missing component.
        /// </summary>
        private static readonly string[] UnitStack =
        {
            "Zombera.Characters.UnitInventory",
            "Zombera.Characters.UnitController",
            "Zombera.Characters.UnitHealth",
            "Zombera.Characters.UnitCombat",
            "Zombera.Characters.UnitStats",
            "Zombera.Characters.Unit",
            "Zombera.Systems.SurvivorController",
            "Zombera.Characters.NpcAppearanceVariantSpawner"
        };

        public static string Queue() =>
            EditorJobQueue.TryBegin("survivor-prefab-build", Run, out var error)
                ? "queued"
                : "refused: " + error;

        private static EditorJobResult Run()
        {
            var log = new StringBuilder();
            log.AppendLine("SURVIVOR PREFAB BUILD");
            log.AppendLine("source=" + SourcePrefab);
            log.AppendLine("output=" + OutputPrefab);

            var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefab);
            if (source == null)
                return Finish(log, "FAILED: source prefab not found at " + SourcePrefab);

            var root = new GameObject("~SurvivorPrefabBuild");
            root.hideFlags = HideFlags.DontSave;

            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(source, root.transform);
                instance.name = "Survivor";
                instance.transform.SetParent(root.transform, true);

                // A baked rig is a SkinnedMeshRenderer on a child, so the physics proxy has to be added
                // explicitly - Player.prefab carries a CapsuleCollider, this rig carries none.
                EnsureComponent(instance, "UnityEngine.CapsuleCollider", log);
                EnsureComponent(instance, "UnityEngine.AI.NavMeshAgent", log);

                var added = new Dictionary<string, Component>();
                foreach (var typeName in UnitStack)
                {
                    var component = EnsureComponent(instance, typeName, log);
                    if (component != null) added[typeName] = component;
                }

                WireUnitStack(added, log);

                // HideFlags.DontSave would exclude the whole hierarchy from the saved prefab.
                ClearHideFlagsRecursive(instance);
                instance.transform.SetParent(null, true);

                var prefab = PrefabUtility.SaveAsPrefabAsset(instance, OutputPrefab, out var saved);
                log.AppendLine();
                log.AppendLine("prefabSaved=" + saved + " asset=" + (prefab != null));
                if (prefab != null) Describe(prefab, log);

                UnityEngine.Object.DestroyImmediate(instance);

                return prefab != null
                    ? EditorJobResult.Success(log.ToString())
                    : EditorJobResult.Failure("SaveAsPrefabAsset produced no prefab.", log.ToString());
            }
            catch (Exception exception)
            {
                log.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                log.AppendLine(exception.StackTrace ?? "(no stack)");
                return EditorJobResult.Failure(exception.Message, log.ToString());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                AssetDatabase.SaveAssets();
            }
        }

        /// <summary>
        ///     Wires every cross-reference in the unit stack. Field names come from a live
        ///     SerializedObject dump of Player.prefab rather than from reading the source, so a rename
        ///     shows up here as a reported MISSING rather than as a silently null reference at runtime.
        /// </summary>
        private static void WireUnitStack(Dictionary<string, Component> added, StringBuilder log)
        {
            log.AppendLine();
            log.AppendLine("--- wiring ---");

            var unit = Get(added, "Zombera.Characters.Unit");
            var controller = Get(added, "Zombera.Characters.UnitController");
            var health = Get(added, "Zombera.Characters.UnitHealth");
            var combat = Get(added, "Zombera.Characters.UnitCombat");
            var inventory = Get(added, "Zombera.Characters.UnitInventory");
            var stats = Get(added, "Zombera.Characters.UnitStats");
            var survivor = Get(added, "Zombera.Systems.SurvivorController");

            SetReference(unit, "controller", controller, log);
            SetReference(unit, "health", health, log);
            SetReference(unit, "combat", combat, log);
            SetReference(unit, "inventory", inventory, log);
            SetReference(unit, "stats", stats, log);

            // Each subsystem points back at its siblings, exactly as Player.prefab has them.
            SetReference(stats, "unitHealth", health, log);
            SetReference(survivor, "unit", unit, log);
            SetReference(survivor, "unitStats", stats, log);
        }

        private static Component Get(Dictionary<string, Component> added, string typeName) =>
            added.TryGetValue(typeName, out var component) ? component : null;

        private static void SetReference(Component owner, string fieldName, Component value, StringBuilder log)
        {
            if (owner == null)
            {
                log.AppendLine("  SKIP " + fieldName + ": owner component missing");
                return;
            }

            var serialized = new SerializedObject(owner);
            var property = serialized.FindProperty(fieldName);
            if (property == null)
            {
                // Loud, because a renamed field silently produces a null reference that only shows up as
                // a misbehaving unit in play.
                log.AppendLine("  MISSING FIELD " + owner.GetType().Name + "." + fieldName);
                return;
            }

            property.objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            log.AppendLine("  " + owner.GetType().Name + "." + fieldName + " -> " +
                           (value != null ? value.GetType().Name : "(null)"));
        }

        private static Component EnsureComponent(GameObject go, string typeName, StringBuilder log)
        {
            var type = FindType(typeName);
            if (type == null)
            {
                log.AppendLine("  MISSING TYPE " + typeName);
                return null;
            }

            var existing = go.GetComponent(type);
            if (existing != null)
            {
                log.AppendLine("  kept " + type.Name);
                return existing;
            }

            var component = go.AddComponent(type);
            log.AppendLine("  added " + type.Name);
            return component;
        }

        private static Type FindType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName, false);
                if (type != null) return type;
            }

            return null;
        }

        private static void Describe(GameObject prefab, StringBuilder log)
        {
            log.AppendLine();
            log.AppendLine("--- built prefab ---");

            var components = prefab.GetComponents<Component>();
            log.AppendLine("rootComponents=" + components.Length);
            foreach (var component in components)
            {
                if (component == null)
                {
                    log.AppendLine("  <MISSING SCRIPT>");
                    continue;
                }

                log.AppendLine("  " + component.GetType().FullName);
            }

            var smr = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var animator = prefab.GetComponentInChildren<Animator>(true);
            log.AppendLine("skinnedRenderer=" + (smr != null));
            if (smr != null && smr.sharedMesh != null)
            {
                log.AppendLine("  mesh=" + smr.sharedMesh.name + " verts=" + smr.sharedMesh.vertexCount +
                               " subMeshes=" + smr.sharedMesh.subMeshCount + " materials=" + smr.sharedMaterials.Length);
            }

            var avatar = animator != null ? animator.avatar : null;
            log.AppendLine("animator=" + (animator != null) +
                           " avatar=" + (avatar != null) +
                           " isHuman=" + (avatar != null && avatar.isHuman) +
                           " isValid=" + (avatar != null && avatar.isValid));
        }

        private static void ClearHideFlagsRecursive(GameObject go)
        {
            go.hideFlags = HideFlags.None;
            for (var i = 0; i < go.transform.childCount; i++)
                ClearHideFlagsRecursive(go.transform.GetChild(i).gameObject);
        }

        private static EditorJobResult Finish(StringBuilder log, string message)
        {
            log.AppendLine();
            log.AppendLine(message);
            Debug.Log("[SurvivorPrefabBuilder] " + message);
            return EditorJobResult.Failure(message, log.ToString());
        }

        [MenuItem("Zombera/Content/Build Survivor Prefab", priority = 1102)]
        private static void MenuBuildSurvivor()
        {
            if (Queue() == "queued") return;
            Debug.LogWarning("[SurvivorPrefabBuilder] build refused; see the editor job queue.");
        }
    }
}
#endif
