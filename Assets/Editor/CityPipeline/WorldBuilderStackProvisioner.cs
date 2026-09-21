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

        public static WorldBuilderService TryGetForBuilder(CityPrefabRoadNetworkBuilder builder)
        {
            if (builder == null)
                return null;

            var stackRoot = builder.transform.Find(StackChildName);
            return stackRoot != null ? stackRoot.GetComponent<WorldBuilderService>() : null;
        }

        public static WorldBuilderService EnsureForBuilder(CityPrefabRoadNetworkBuilder builder)
        {
            if (builder == null) return null;

            var scene = builder.gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded)
                return null;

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
