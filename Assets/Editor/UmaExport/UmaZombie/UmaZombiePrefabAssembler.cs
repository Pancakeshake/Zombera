#if UNITY_EDITOR
// Editor-only assembly of a UMA zombie twin (design §3.3): copies the allow-listed components from a
// template zombie prefab, clears their template hierarchy references, wires the bake's own Humanoid
// Animator, sizes the root capsule/agent from LOD0 and stamps the body id. It never touches renderers,
// materials, meshes or the LODGroup, and never adds ZombieAppearance.
//
// Guarded by UNITY_EDITOR because tools/offline/uma-tests links this folder without a UnityEditor
// reference; the pure policy in ZombieComponentPolicy.cs is what the offline harness tests.

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.AI;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>
    ///     Turns a baked civilian body into its zombie twin in the editor. The caller owns saving the prefab;
    ///     this class only mutates <c>bakedRoot</c> and returns the one-line validation report.
    /// </summary>
    public static class UmaZombiePrefabAssembler
    {
        private const string HipsBone = "Hips";
        private const string HeadBone = "Head";
        private const float MinScale = 1e-6f;

        private static readonly string[] ExposedBones = { HipsBone, HeadBone };

        /// <summary>
        ///     Copies the template's allow-listed root components onto <paramref name="bakedRoot" />, clears
        ///     references into the template, wires the animator, builds the capsule/agent, stamps the body id
        ///     and optionally optimises the transform hierarchy. Returns false when a required type is absent
        ///     after the copy; <paramref name="report" /> is always filled.
        /// </summary>
        public static bool Assemble(
            GameObject bakedRoot,
            GameObject templatePrefab,
            RuntimeAnimatorController controller,
            string bodyId,
            IReadOnlyList<string> extraTypeNames,
            bool optimizeHierarchy,
            out string report)
        {
            report = string.Empty;
            if (bakedRoot == null) return Fail("bakedRoot is null", out report);
            if (templatePrefab == null) return Fail("templatePrefab is null", out report);

            var copied = CopyTemplateComponents(bakedRoot, templatePrefab, extraTypeNames);
            ClearTemplateReferences(copied, templatePrefab);

            var animator = ApplyAnimator(bakedRoot, controller);
            ApplyCapsuleAndAgent(bakedRoot);
            StampBodyId(bakedRoot, bodyId);

            if (optimizeHierarchy) AnimatorUtility.OptimizeTransformHierarchy(bakedRoot, ExposedBones);

            return BuildReport(bakedRoot, controller, animator, out report);
        }

        private static bool Fail(string message, out string report)
        {
            report = "assemble: " + message;
            return false;
        }

        private static List<Component> CopyTemplateComponents(
            GameObject bakedRoot, GameObject templatePrefab, IReadOnlyList<string> extraTypeNames)
        {
            var copied = new List<Component>();
            var sources = templatePrefab.GetComponents<Component>();

            for (var i = 0; i < sources.Length; i++)
            {
                var source = sources[i];
                if (source == null) continue;

                var type = source.GetType();
                if (!ZombieComponentPolicy.ShouldCopy(type.FullName, extraTypeNames)) continue;

                // Reuse an existing component of the same type: Unit and ZombieAnimationController are
                // [DisallowMultipleComponent], so AddComponent would silently fail on a re-run.
                var destination = FindExactComponent(bakedRoot, type) ?? bakedRoot.AddComponent(type);
                if (destination == null) continue;

                EditorUtility.CopySerialized(source, destination);
                copied.Add(destination);
            }

            return copied;
        }

        private static Component FindExactComponent(GameObject root, Type type)
        {
            var components = root.GetComponents<Component>();
            for (var i = 0; i < components.Length; i++)
            {
                var component = components[i];
                if (component != null && component.GetType() == type) return component;
            }
            return null;
        }

        /// <summary>
        ///     Nulls every serialized object reference that still points into the template's hierarchy. All of
        ///     those fields have GetComponent fallbacks in Awake/OnEnable, so null is the correct value; keeping
        ///     them would make a twin drive the template asset.
        /// </summary>
        private static void ClearTemplateReferences(IReadOnlyList<Component> copied, GameObject templatePrefab)
        {
            var templateRoot = templatePrefab.transform;

            for (var i = 0; i < copied.Count; i++)
            {
                var component = copied[i];
                if (component == null) continue;

                var serializedObject = new SerializedObject(component);
                serializedObject.Update();

                var changed = false;
                var property = serializedObject.GetIterator();
                while (property.Next(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    if (!IsInHierarchy(property.objectReferenceValue, templateRoot)) continue;

                    property.objectReferenceValue = null;
                    changed = true;
                }

                if (changed) serializedObject.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static bool IsInHierarchy(Object reference, Transform templateRoot)
        {
            var transform = GetTransform(reference);
            return transform != null && (transform == templateRoot || transform.IsChildOf(templateRoot));
        }

        private static Transform GetTransform(Object reference)
        {
            if (reference is GameObject gameObject) return gameObject.transform;
            if (reference is Component component) return component.transform;
            return null;
        }

        private static Animator ApplyAnimator(GameObject bakedRoot, RuntimeAnimatorController controller)
        {
            // The bake builds the Animator (and its Humanoid avatar) on the root; search children only as a
            // fallback, and add one only when the bake produced none at all.
            var animator = bakedRoot.GetComponent<Animator>();
            if (animator == null) animator = bakedRoot.GetComponentInChildren<Animator>(true);
            if (animator == null) animator = bakedRoot.AddComponent<Animator>();

            animator.runtimeAnimatorController = controller;
            animator.cullingMode = AnimatorCullingMode.CullCompletely;
            animator.applyRootMotion = false;
            return animator;
        }

        private static void ApplyCapsuleAndAgent(GameObject bakedRoot)
        {
            var boundsHeight = MeasureLod0Height(bakedRoot);
            ZombieComponentPolicy.CapsuleFromBounds(
                boundsHeight, out var height, out var centreY, out var radius);

            var capsule = bakedRoot.GetComponent<CapsuleCollider>();
            if (capsule == null) capsule = bakedRoot.AddComponent<CapsuleCollider>();
            capsule.direction = 1;
            capsule.height = height;
            capsule.center = new Vector3(0f, centreY, 0f);
            capsule.radius = radius;
            capsule.isTrigger = false;

            var agent = bakedRoot.GetComponent<NavMeshAgent>();
            if (agent == null) return;

            agent.height = height;
            agent.enabled = false;
        }

        /// <summary>World height of the LOD0 renderers, converted back into the root's local space.</summary>
        private static float MeasureLod0Height(GameObject bakedRoot)
        {
            if (!TryGetLod0Renderers(bakedRoot, out var renderers)) return 0f;

            var bounds = new Bounds();
            var hasBounds = false;
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null) continue;

                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            if (!hasBounds) return 0f;

            var scaleY = Mathf.Abs(bakedRoot.transform.lossyScale.y);
            return scaleY > MinScale ? bounds.size.y / scaleY : bounds.size.y;
        }

        private static bool TryGetLod0Renderers(GameObject bakedRoot, out Renderer[] renderers)
        {
            var lodGroup = bakedRoot.GetComponentInChildren<LODGroup>(true);
            if (lodGroup != null)
            {
                var lods = lodGroup.GetLODs();
                if (lods.Length > 0 && lods[0].renderers != null && lods[0].renderers.Length > 0)
                {
                    renderers = lods[0].renderers;
                    return true;
                }
            }

            renderers = bakedRoot.GetComponentsInChildren<Renderer>(true);
            return renderers.Length > 0;
        }

        private static void StampBodyId(GameObject bakedRoot, string bodyId)
        {
            var id = bakedRoot.GetComponent<BakedBodyId>();
            if (id == null) id = bakedRoot.AddComponent<BakedBodyId>();
            id.SetBodyId(bodyId);
        }

        private static bool BuildReport(
            GameObject bakedRoot,
            RuntimeAnimatorController controller,
            Animator animator,
            out string report)
        {
            var present = new List<string>();
            var missing = new List<string>();
            CollectRequiredTypes(bakedRoot, present, missing);

            var avatar = animator != null ? animator.avatar : null;
            var avatarValid = avatar != null && avatar.isValid;
            var avatarHumanoid = avatarValid && avatar.isHuman;

            report = ZombieComponentPolicy.ValidationLine(
                present,
                missing,
                ControllerGuid(controller),
                avatarValid,
                avatarHumanoid,
                CountMaterials(bakedRoot),
                TrianglesPerLod(bakedRoot));

            return missing.Count == 0;
        }

        private static void CollectRequiredTypes(
            GameObject bakedRoot, List<string> present, List<string> missing)
        {
            var required = ZombieComponentPolicy.DefaultCopyTypeNames;
            for (var i = 0; i < required.Length; i++)
            {
                var type = ResolveType(required[i]);
                if (type != null && bakedRoot.GetComponent(type) != null) present.Add(type.Name);
                else missing.Add(ShortName(required[i]));
            }
        }

        private static Type ResolveType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;

            var direct = Type.GetType(fullName, false);
            if (direct != null) return direct;

            // Type.GetType only searches the caller's assembly and mscorlib; project types live elsewhere.
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                var resolved = assemblies[i].GetType(fullName, false);
                if (resolved != null) return resolved;
            }

            return null;
        }

        private static string ShortName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return string.Empty;
            var dot = fullName.LastIndexOf('.');
            return dot >= 0 && dot < fullName.Length - 1 ? fullName.Substring(dot + 1) : fullName;
        }

        private static string ControllerGuid(RuntimeAnimatorController controller)
        {
            if (controller == null) return null;
            var path = AssetDatabase.GetAssetPath(controller);
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.AssetPathToGUID(path);
        }

        private static int CountMaterials(GameObject bakedRoot)
        {
            var materials = new HashSet<Material>();
            var renderers = bakedRoot.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var shared = renderers[i].sharedMaterials;
                for (var m = 0; m < shared.Length; m++)
                {
                    if (shared[m] != null) materials.Add(shared[m]);
                }
            }
            return materials.Count;
        }

        private static List<int> TrianglesPerLod(GameObject bakedRoot)
        {
            var counts = new List<int>();
            var lodGroup = bakedRoot.GetComponentInChildren<LODGroup>(true);
            if (lodGroup == null)
            {
                counts.Add(CountTriangles(bakedRoot.GetComponentsInChildren<Renderer>(true)));
                return counts;
            }

            var lods = lodGroup.GetLODs();
            for (var i = 0; i < lods.Length; i++) counts.Add(CountTriangles(lods[i].renderers));
            return counts;
        }

        private static int CountTriangles(Renderer[] renderers)
        {
            if (renderers == null) return 0;

            var total = 0;
            for (var i = 0; i < renderers.Length; i++)
            {
                var mesh = RendererMesh(renderers[i]);
                if (mesh == null) continue;

                for (var subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
                {
                    total += (int)(mesh.GetIndexCount(subMesh) / 3u);
                }
            }
            return total;
        }

        private static Mesh RendererMesh(Renderer renderer)
        {
            if (renderer == null) return null;

            var skinned = renderer as SkinnedMeshRenderer;
            if (skinned != null) return skinned.sharedMesh;

            var filter = renderer.GetComponent<MeshFilter>();
            return filter != null ? filter.sharedMesh : null;
        }
    }
}
#endif
