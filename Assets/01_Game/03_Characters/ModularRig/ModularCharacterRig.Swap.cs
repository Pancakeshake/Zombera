// ModularCharacterRig.Swap.cs
// Safe gender swap and runtime rig provisioning on any character host root without UMA rebuilds.

using UnityEngine;

namespace Zombera.Characters.Modular
{
    public sealed partial class ModularCharacterRig
    {
        private const string DefaultRigChildName = "ModularBody";

        /// <summary>
        ///     Ensures <paramref name="hostRoot"/> owns a <see cref="ModularCharacterRig"/> matching
        ///     <paramref name="gender"/>. If an opposite-gender child rig exists, it is cleanly swapped while
        ///     preserving the host's Animator controller, layer, and transform.
        /// </summary>
        public static ModularCharacterRig EnsureRigForGender(
            GameObject hostRoot,
            ModularGender gender,
            ModularCharacterCatalog catalog = null)
        {
            if (hostRoot == null) return null;

            var existing = hostRoot.GetComponentInChildren<ModularCharacterRig>(true);
            if (existing != null && existing.Gender == gender)
            {
                existing.EnsureInitialized();
                return existing;
            }

            var resolvedCatalog = catalog != null ? catalog : ModularCharacterCatalog.LoadDefault();
            var prefab = resolvedCatalog != null ? resolvedCatalog.GetBasePrefab(gender) : null;
            if (prefab == null)
            {
                if (existing != null) existing.EnsureInitialized();
                return existing;
            }

            var animSettings = CaptureAnimatorSettings(hostRoot, existing);
            var targetParent = ResolveRigParent(hostRoot, existing);
            var localPos = existing != null && existing.gameObject != hostRoot ? existing.transform.localPosition : Vector3.zero;
            var localRot = existing != null && existing.gameObject != hostRoot ? existing.transform.localRotation : Quaternion.identity;
            var layer = existing != null ? existing.gameObject.layer : hostRoot.layer;

            if (existing != null && existing.gameObject != hostRoot)
                DetachAndDestroy(existing.gameObject);

            var instance = Instantiate(prefab, targetParent);
            instance.name = DefaultRigChildName;
            instance.transform.localPosition = localPos;
            instance.transform.localRotation = localRot;
            instance.transform.localScale = Vector3.one;
            SetLayerRecursively(instance, layer);

            var newRig = instance.GetComponent<ModularCharacterRig>();
            if (newRig == null)
            {
                Debug.LogError($"[ModularCharacterRig] Base prefab '{prefab.name}' is missing ModularCharacterRig.");
                return existing;
            }

            ApplyAnimatorSettings(hostRoot, newRig, animSettings);
            newRig.EnsureInitialized();
            return newRig;
        }

        public static void SetLayerRecursively(GameObject root, int layer)
        {
            if (root == null) return;
            root.layer = layer;
            var t = root.transform;
            for (var i = 0; i < t.childCount; i++)
                SetLayerRecursively(t.GetChild(i).gameObject, layer);
        }

        private readonly struct SavedAnimatorSettings
        {
            public readonly RuntimeAnimatorController Controller;
            public readonly bool ApplyRootMotion;
            public readonly AnimatorCullingMode CullingMode;
            public readonly AnimatorUpdateMode UpdateMode;

            public SavedAnimatorSettings(
                RuntimeAnimatorController controller,
                bool applyRootMotion,
                AnimatorCullingMode cullingMode,
                AnimatorUpdateMode updateMode)
            {
                Controller = controller;
                ApplyRootMotion = applyRootMotion;
                CullingMode = cullingMode;
                UpdateMode = updateMode;
            }
        }

        private static SavedAnimatorSettings CaptureAnimatorSettings(GameObject hostRoot, ModularCharacterRig existing)
        {
            var anim = existing != null ? existing.Animator : null;
            if (anim == null) anim = hostRoot.GetComponentInChildren<Animator>(true);
            if (anim == null)
                return new SavedAnimatorSettings(null, false, AnimatorCullingMode.CullUpdateTransforms, AnimatorUpdateMode.Normal);

            return new SavedAnimatorSettings(
                anim.runtimeAnimatorController,
                anim.applyRootMotion,
                anim.cullingMode,
                anim.updateMode);
        }

        private static void ApplyAnimatorSettings(
            GameObject hostRoot,
            ModularCharacterRig newRig,
            SavedAnimatorSettings settings)
        {
            var rigAnimator = newRig.Animator != null ? newRig.Animator : newRig.GetComponent<Animator>();
            if (rigAnimator != null)
            {
                if (settings.Controller != null && rigAnimator.runtimeAnimatorController == null)
                    rigAnimator.runtimeAnimatorController = settings.Controller;
                rigAnimator.applyRootMotion = settings.ApplyRootMotion;
                rigAnimator.cullingMode = settings.CullingMode;
                rigAnimator.updateMode = settings.UpdateMode;
                rigAnimator.Rebind();
            }

            var rootAnimator = hostRoot.GetComponent<Animator>();
            if (rootAnimator != null && rigAnimator != null && rootAnimator != rigAnimator)
            {
                if (rigAnimator.avatar != null)
                    rootAnimator.avatar = rigAnimator.avatar;
                rootAnimator.Rebind();
            }
        }

        private static Transform ResolveRigParent(GameObject hostRoot, ModularCharacterRig existing)
        {
            if (existing != null && existing.gameObject != hostRoot && existing.transform.parent != null)
                return existing.transform.parent;

            return hostRoot.transform;
        }

        private static void DetachAndDestroy(GameObject go)
        {
            if (go == null) return;
            go.SetActive(false);
            go.transform.SetParent(null, false);
            if (Application.isPlaying)
                Destroy(go);
            else
                DestroyImmediate(go);
        }
    }
}
