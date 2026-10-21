#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Ocean;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>
    /// Scene-visible World Builder stack (service + tile catalog) for authoring scenes.
    /// Runtime provisioning is handled by <see cref="WorldBuilderStackBootstrap"/> via pipeline.
    /// </summary>
    internal static class WorldBuilderStackProvisioner
    {
        private const string StackChildName = "WorldBuilderStack";

        /// <summary>Child of the stack that carries the NavMesh bake provider the pipeline drives.</summary>
        private const string NavMeshServiceChildName = "StreamingNavMeshTileService";
        private const string DefaultProfilePath =
            "Assets/02_Shared/ScriptableObjects/World/WorldGenerationProfile.asset";

        [MenuItem("Tools/World/Provision World Builder Stack")]
        public static void ProvisionSelectedOrFindBuilder()
        {
            var builder = Selection.activeGameObject != null
                ? Selection.activeGameObject.GetComponentInParent<CityPrefabRoadNetworkBuilder>()
                : null;
            builder ??= Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            if (builder == null)
            {
                Debug.LogWarning("[WorldBuilderStackProvisioner] No CityPrefabRoadNetworkBuilder found.");
                return;
            }

            EnsureForBuilder(builder);
        }

        /// <summary>
        ///     Production-scene provisioning: select the object carrying <see cref="WorldBuilderService"/> and this
        ///     fills in the city builder, the road stack and the World Builder stack ON that object.
        /// </summary>
        /// <remarks>
        ///     Selects strictly by the current selection, never by a scene-wide search, so it cannot reach into a
        ///     different open scene (World_Gen holds its own builder).
        /// </remarks>
        [MenuItem("Tools/World/Provision World Builder Stack (Under Selected Service)")]
        public static void ProvisionSelectedService()
        {
            var selected = Selection.activeGameObject;
            var service = selected != null ? selected.GetComponentInParent<WorldBuilderService>() : null;
            if (service == null)
            {
                Debug.LogWarning(
                    "[WorldBuilderStackProvisioner] Select the GameObject carrying WorldBuilderService (in the " +
                    "production scene, 'WorldBuilder'), then run this again. Nothing was changed.");
                return;
            }

            var host = service.gameObject;
            var builder = host.GetComponent<CityPrefabRoadNetworkBuilder>();
            if (builder == null)
            {
                builder = Undo.AddComponent<CityPrefabRoadNetworkBuilder>(host);
                Debug.Log(
                    "[WorldBuilderStackProvisioner] Added CityPrefabRoadNetworkBuilder to '" + host.name +
                    "'. The runtime pipeline REQUIRES one: BuildEasyRoadsMeshes throws without it and the run stops " +
                    "before FinalizeTerrainTiles, leaving no tile ContentReady.",
                    builder);
            }

            CityPrefabRoadStackProvisioner.EnsureForBuilder(builder);
            builder.RefreshReferences();
            EnsureForService(service, builder);
            Selection.activeGameObject = host;
        }

        public static WorldBuilderService TryGetForBuilder(CityPrefabRoadNetworkBuilder builder)
        {
            if (builder == null)
                return null;

            // The child first, for scenes that had no authored service...
            var stackRoot = builder.transform.Find(StackChildName);
            var stacked = stackRoot != null ? stackRoot.GetComponent<WorldBuilderService>() : null;
            if (stacked != null)
                return stacked;

            // ...then a service authored ON the builder, which is the production layout in World.unity. Without
            // this the hub sees "no service" in a scene that has one, and provisions a duplicate beside it.
            var authored = builder.GetComponent<WorldBuilderService>();
            return authored != null ? authored : builder.GetComponentInChildren<WorldBuilderService>(true);
        }

        /// <summary>
        ///     Provisions the stack onto an ALREADY-AUTHORED service, instead of creating a new
        ///     <c>WorldBuilderStack</c> child and a second service beside it.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY THIS EXISTS: <see cref="EnsureForBuilder"/> always provisions into a "WorldBuilderStack" child of the
        ///     builder. On a production scene that already carries a hand-wired <see cref="WorldBuilderService"/> -
        ///     <c>World.unity</c> does - running that entry point leaves TWO services in the scene, and which one the
        ///     runtime binds depends on which one <c>WorldBuilderService.ResolveCityBuilder</c> happens to reach first.
        ///     A 50/50 wiring outcome is worse than no provisioning at all.
        ///     </para>
        ///     <para>
        ///     Neither argument is resolved by search, on purpose: the authoring scene (World_Gen) also contains a
        ///     CityPrefabRoadNetworkBuilder, and while both scenes are open additively a
        ///     <c>FindFirstObjectByType</c> here would provision the wrong scene's builder. The caller passes what it
        ///     means.
        ///     </para>
        ///     <para>
        ///     Safe in edit mode: <see cref="WorldBuilderStackBootstrap.Ensure"/> is idempotent, and the water stack
        ///     installs its provisioner hook through an <c>InitializeOnLoadMethod</c> as well as the play-mode
        ///     initializer, so the hook is present without entering play mode. Binding never clears an existing
        ///     reference (see <c>BindPipelineReferences</c>), so a half-provisioned scene converges rather than resets.
        ///     </para>
        /// </remarks>
        /// <returns>True when something was added or rebound.</returns>
        public static bool EnsureForService(WorldBuilderService service, CityPrefabRoadNetworkBuilder builder)
        {
            if (service == null)
                return false;

            var scene = service.gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded)
                return false;

            var profile = service.Profile ?? LoadDefaultProfile();
            var changed = WorldBuilderStackBootstrap.Ensure(service, builder, profile);
            changed |= EnsureAuthoredCourseAsset(service.transform);
            changed |= EnsureNavMeshBakeProvider(service.transform);

            if (!changed)
                return false;

            EditorUtility.SetDirty(service);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log(
                "[WorldBuilderStackProvisioner] Provisioned the stack onto the authored service in '" + scene.name +
                "' (no second service created).",
                service);
            return true;
        }

        public static WorldBuilderService EnsureForBuilder(CityPrefabRoadNetworkBuilder builder)
        {
            if (builder == null) return null;

            var scene = builder.gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded)
                return null;

            // AN AUTHORED SERVICE WINS, and creating a second one beside it is not a harmless duplicate.
            //
            // Measured on 2026-09-25 in World.unity: the hub provisioned this child, so the scene carried TWO
            // services - 'WorldBuilderStack' (catalog 144 tiles, the one the build used) and the authored
            // 'WorldBuilder' (catalog 0). Everything that finds the world by search then had two candidates and
            // picked arbitrarily: the NavMesh editor bake landed on the EMPTY one, baked 0 tiles, and QueueNavMesh
            // failed with "0/144 tiles NavigationReady" after burning its full 120 s.
            var authored = builder.GetComponent<WorldBuilderService>();
            if (authored == null)
                authored = builder.GetComponentInChildren<WorldBuilderService>(true);

            if (authored != null)
            {
                EnsureForService(authored, builder);
                return authored;
            }

            var stackRoot = builder.transform.Find(StackChildName);
            if (stackRoot == null)
            {
                var stackObject = new GameObject(StackChildName);
                Undo.RegisterCreatedObjectUndo(stackObject, "Create World Builder Stack");
                stackObject.transform.SetParent(builder.transform, false);
                stackRoot = stackObject.transform;
            }

            var service = stackRoot.GetComponent<WorldBuilderService>();
            if (service == null)
                service = Undo.AddComponent<WorldBuilderService>(stackRoot.gameObject);

            var profile = service.Profile ?? LoadDefaultProfile();
            var changed = WorldBuilderStackBootstrap.Ensure(service, builder, profile);
            changed |= EnsureAuthoredCourseAsset(stackRoot);
            changed |= EnsureNavMeshBakeProvider(stackRoot);

            if (!changed && WorldBuilderStackBootstrap.IsComplete(service))
                return service;

            EditorUtility.SetDirty(service);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log(
                "[WorldBuilderStackProvisioner] World Builder stack ensured (same runtime path as pipeline).",
                service);
            return service;
        }

        /// <summary>
        ///     Ensures the stack carries a StreamingNavMeshTileService, so the pipeline can CREATE the NavMesh
        ///     itself. Returns true when it changed anything.
        /// </summary>
        /// <remarks>
        ///     WHY THE PROVISIONER OWNS THIS. QueueNavMeshStage waits for tiles to reach NavigationReady, and
        ///     the only writer of that transition is this service. In the world-gen scene it was absent, so the
        ///     wait could never succeed: 0/144 for its whole budget, then a hard failure that also blocked
        ///     ValidateAndPublish. The stage cannot fix that by itself without owning world setup, and the
        ///     stage is not the owner of the stack - this is.
        ///     <para>
        ///     Idempotent and logged once: an existing service anywhere under the stack root is left alone, so
        ///     re-provisioning a built scene changes nothing. No <c>[ExecuteAlways]</c> is involved, so adding
        ///     it in edit mode runs no Awake/OnEnable and has no side effects; the bake is invoked explicitly by
        ///     the stage.
        ///     </para>
        /// </remarks>
        private static bool EnsureNavMeshBakeProvider(Transform stackRoot)
        {
            if (stackRoot == null)
                return false;

            var existing = stackRoot.GetComponentInChildren<Zombera.World.StreamingNavMeshTileService>(true);
            if (existing != null)
            {
                // Existing provider: make sure it is NOT also trying to drive the runtime NavMesh. Normalising here
                // means re-running the provisioner heals a scene that was built before this rule existed, instead of
                // leaving two runtime drivers in place until someone notices.
                return DisableRuntimeDriving(existing);
            }

            var go = new GameObject(NavMeshServiceChildName);
            Undo.RegisterCreatedObjectUndo(go, "Create Streaming NavMesh Tile Service");
            go.transform.SetParent(stackRoot, false);
            var created = Undo.AddComponent<Zombera.World.StreamingNavMeshTileService>(go);

            // BAKE ONLY. This component exists so the build can write the NavMesh cache; the runtime loads those
            // cached tiles through the service authored on the WorldManager. Left at its default (true) it also
            // claims to drive the runtime NavMesh, which puts TWO drivers in the scene and makes the runtime pick
            // arbitrary - the same failure that once baked 0 of 144 tiles.
            DisableRuntimeDriving(created);

            Debug.Log(
                "[WorldBuilderStackProvisioner] Provisioned a " + NavMeshServiceChildName +
                " so QueueNavMesh can bake the NavMesh during the build instead of waiting for a runtime " +
                "provider that is not present in this scene. Runtime driving is OFF on it: the WorldManager's " +
                "service is the single loader.",
                go);
            return true;
        }

        /// <summary>Clears the bake provider's runtime-driving flag. Returns true when it changed anything.</summary>
        /// <remarks>
        ///     Set through <c>SerializedObject</c> rather than a property because <c>driveRuntimeNavMesh</c> is a
        ///     private serialized field, and the runtime class must not expose a public setter just so editor
        ///     tooling can reach it. Undo is not suppressed: a flag flip is cheap and worth being reversible.
        /// </remarks>
        private static bool DisableRuntimeDriving(Zombera.World.StreamingNavMeshTileService service)
        {
            if (service == null)
                return false;

            var serialized = new SerializedObject(service);
            var property = serialized.FindProperty(DriveRuntimeNavMeshFieldName);
            if (property == null)
            {
                Debug.LogWarning(
                    "[WorldBuilderStackProvisioner] Could not find '" + DriveRuntimeNavMeshFieldName +
                    "' on StreamingNavMeshTileService; the bake provider may still claim to drive the runtime " +
                    "NavMesh. A renamed field is the likely cause.", service);
                return false;
            }

            if (!property.boolValue)
                return false;

            property.boolValue = false;
            serialized.ApplyModifiedProperties();
            Debug.Log(
                "[WorldBuilderStackProvisioner] Turned runtime NavMesh driving OFF on the bake provider '" +
                service.name + "'. The WorldManager's service is the single runtime loader; the bake provider's " +
                "only job is to write the cache during the build.", service);
            return true;
        }

        /// <summary>Serialized field on StreamingNavMeshTileService that gates runtime driving.</summary>
        private const string DriveRuntimeNavMeshFieldName = "driveRuntimeNavMesh";

        /// <summary>
        ///     Ensures the stack carries a course source wired to the authored-course ASSET. Returns true when it
        ///     changed anything.
        /// </summary>
        /// <remarks>
        ///     WHY THE PROVISIONER HAS TO DO THIS. The authored courses are stored on a component of the world stack,
        ///     and the stack is a SCENE object that the pipeline recreates - so after a domain reload its serialized
        ///     reference to the asset is gone along with everything else. Re-finding the asset by convention here is
        ///     what makes persistence actually hold: without it the asset would exist, be correct, and never be read.
        ///     <para>
        ///     It attaches the source ONLY when the pipeline would otherwise author nothing, i.e. when no source
        ///     exists yet. An existing source is left exactly as it is, so a course edited in the scene is never
        ///     replaced by a stale asset.
        ///     </para>
        /// </remarks>
        private static bool EnsureAuthoredCourseAsset(Transform stackRoot)
        {
            if (stackRoot == null)
                return false;

            var asset = AssetDatabase.LoadAssetAtPath<WorldRiverCourseAsset>(
                WorldRiverCourseAsset.DefaultAssetPath);
            if (asset == null || !asset.HasCourses)
                return false;

            var source = stackRoot.GetComponent<WorldRiverCourseSource>();
            if (source == null)
            {
                source = Undo.AddComponent<WorldRiverCourseSource>(stackRoot.gameObject);
                source.PersistentAsset = asset;
                Debug.Log(
                    $"[WorldBuilderStackProvisioner] Attached an authored water source backed by " +
                    $"{WorldRiverCourseAsset.DefaultAssetPath} ({asset.Courses.Count} course(s)).", source);
                return true;
            }

            if (source.PersistentAsset != null)
                return false;

            source.PersistentAsset = asset;
            EditorUtility.SetDirty(source);
            Debug.Log(
                $"[WorldBuilderStackProvisioner] Re-linked the authored water source to " +
                $"{WorldRiverCourseAsset.DefaultAssetPath} ({asset.Courses.Count} course(s)).", source);
            return true;
        }

        private static WorldGenerationProfile LoadDefaultProfile()        {
            var profile = AssetDatabase.LoadAssetAtPath<WorldGenerationProfile>(DefaultProfilePath);
            if (profile != null)
                return profile;

            var guids = AssetDatabase.FindAssets("t:WorldGenerationProfile");
            if (guids.Length == 0)
                return null;

            return AssetDatabase.LoadAssetAtPath<WorldGenerationProfile>(
                AssetDatabase.GUIDToAssetPath(guids[0]));
        }
    }
}
#endif
