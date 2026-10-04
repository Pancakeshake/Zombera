#if UNITY_EDITOR
using UMA;
using UMA.CharacterSystem;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Editor
{
    /// <summary>
    ///     Builds a DRESSED UMA avatar as a live GameObject, for anything that needs to see a garment as it
    ///     will actually be worn.
    ///     <para>
    ///     This is shared because two callers need it for the same underlying reason: a garment's appearance
    ///     lives in its UMA slot and overlay, NOT in its imported model. The imported
    ///     <c>Model/*.fbx</c> carries the FBX's own material, so rendering it shows a garment that is the
    ///     wrong colour and has none of the overlay textures. Measured: the icon rendered from
    ///     <c>Model/T-shirt.fbx</c> is a WHITE shirt while the worn garment is red.
    ///     </para>
    ///     <para>
    ///     <see cref="UmaWornPreviewJob" /> uses it to render a garment for inspection, and the pipeline's
    ///     icon capture uses it so an item's icon shows the colour that item is actually made in.
    ///     </para>
    /// </summary>
    public static class UmaDressedAvatar
    {
        /// <summary>
        ///     Builds and generates a dressed avatar under <paramref name="parent" />, or returns null.
        ///     The caller owns the returned GameObject and must destroy it.
        /// </summary>
        public static GameObject Build(
            Transform parent,
            string label,
            string race,
            UMAWardrobeRecipe recipe,
            UMAGeneratorBuiltin generator,
            SlotDataAsset garmentOnly = null)
        {
            var go = new GameObject("Dressed_" + label);
            go.transform.SetParent(parent, false);
            go.AddComponent<Animator>();

            var avatar = go.AddComponent<DynamicCharacterAvatar>();

            // The same three editor-time requirements UmaVerifyStage documents: keep the CPU mesh, stop UMA
            // tearing the result down, and stop it destroying Animators in an editor context.
            avatar.markNotReadable = false;
            avatar.keepAvatar = true;
            avatar.RecreateAnimatorOnRaceChange = false;

            UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
            UmaAnimationControllerUtility.EnsureAnimationController(avatar);

            avatar.ChangeRace(race);

            if (recipe != null)
            {
                // SetSlot(slotName, recipeName) resolves by FILE NAME, and requires the recipe to be filed
                // under the race and its wardrobeSlot.
                avatar.SetSlot(recipe.wardrobeSlot, recipe.name);
            }

            // NO SetColor HERE, AND THAT IS THE FIX FOR A REAL BUG.
            //
            // The recipe already carries its own colour - that is the whole point of the tint work, and
            // `UMAGeneratorPro` reads it as `baseColor = overlay0.colorData.color`. Calling SetColor on top of
            // that is not just redundant: UMA keeps character colours in a cache that survives the avatar, so
            // setting "Cloth" while rendering one item's icon left the NEXT item tinted with it. Measured
            // symptom - the project's garments all rendering the same colour, including ones with no variant
            // of their own.
            //
            // An icon must show what the ITEM is, so the item's own recipe is the only authority here. A
            // runtime dye system sets colours on a LIVE avatar, which is a different concern.

            avatar.BuildCharacter();
            if (avatar.umaData == null)
                return null;

            // GARMENT ONLY, when asked. An inventory icon is an icon OF THE ITEM - a picture of somebody
            // wearing it is a portrait, and it makes a colour variant hard to read besides.
            //
            // The slot list is FILTERED, and that is not the first thing that was tried. Setting
            // `SlotData.isDisabled` on the other slots does nothing here: UMA consults that flag while
            // BUILDING the recipe (DynamicCharacterAvatar.cs:5359, which moves flagged slots into
            // HiddenSlots), and BuildCharacter has already run by this point. Replacing slotDataList is what
            // the generator actually reads.
            if (garmentOnly != null && avatar.umaData.umaRecipe.slotDataList != null)
            {
                var slots = avatar.umaData.umaRecipe.slotDataList;
                var keep = new System.Collections.Generic.List<SlotData>();

                for (var i = 0; i < slots.Length; i++)
                    if (slots[i] != null && slots[i].asset == garmentOnly)
                        keep.Add(slots[i]);

                if (keep.Count > 0)
                    avatar.umaData.umaRecipe.slotDataList = keep.ToArray();
            }

            generator.GenerateSingleUMA(avatar.umaData, true);

            var renderers = avatar.umaData.GetRenderers();
            if (renderers == null || renderers.Length == 0)
                return null;

            return go;
        }

        /// <summary>
        ///     World-space bounds of the REGION a slot occupies, derived from the bones it is weighted to.
        ///     <para>
        ///     A dressed avatar renders as one merged mesh, so there is no renderer that is "the garment" to
        ///     frame. Its bones are the next best thing and are exact enough: a garment's slot lists precisely
        ///     the bones its vertices are weighted to, so their world positions span the garment.
        ///     </para>
        ///     <para>
        ///     Measured need: framing on the avatar's own renderable bounds produced a full-body photograph
        ///     with the shirt small in the middle, which is not an inventory icon.
        ///     </para>
        /// </summary>
        public static bool TryGetSlotBounds(GameObject avatar, SlotDataAsset slot, out Bounds bounds)
        {
            bounds = default;
            if (avatar == null || slot == null || slot.meshData == null ||
                slot.meshData.boneNameHashes == null)
            {
                return false;
            }

            var names = new System.Collections.Generic.HashSet<int>();
            for (var i = 0; i < slot.meshData.boneNameHashes.Length; i++)
                names.Add(slot.meshData.boneNameHashes[i]);

            var transform = avatar.transform;
            var hash = new System.Collections.Generic.Dictionary<int, Transform>();
            CollectBoneTransforms(transform, hash);

            var has = false;
            foreach (var nameHash in names)
            {
                if (!hash.TryGetValue(nameHash, out var bone) || bone == null) continue;
                var point = bone.position;
                if (!has) { bounds = new Bounds(point, Vector3.zero); has = true; }
                else bounds.Encapsulate(point);
            }

            if (!has) return false;

            // A bone is a POINT, and the garment has thickness around those points. Without this the frame
            // would clip the cloth to a line between joints.
            bounds.Expand(new Vector3(0.12f, 0.16f, 0.12f));
            return true;
        }

        private static void CollectBoneTransforms(
            Transform root, System.Collections.Generic.Dictionary<int, Transform> into)
        {
            var stack = new System.Collections.Generic.Stack<Transform>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                var key = UMAUtils.StringToHash(current.name);
                if (!into.ContainsKey(key)) into[key] = current;
                for (var i = 0; i < current.childCount; i++)
                    stack.Push(current.GetChild(i));
            }
        }

        /// <summary>
        ///     Dresses, frames and renders an item's icon in one call. The single place an item icon is
        ///     produced, so the pipeline stage and the variant factory cannot drift apart.
        ///     <para>
        ///     No colour is passed: the recipe carries its own, and the icon must show what the ITEM is.
        ///     </para>
        /// </summary>
        public static bool CaptureIcon(
            UMAWardrobeRecipe recipe,
            string race,
            SlotDataAsset slot,
            string category,
            string iconPath,
            out string error)
        {
            error = null;

            if (recipe == null) { error = "no recipe to dress."; return false; }

            var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
                as UMAGeneratorBuiltin;
            if (generator == null) { error = "no UMAGeneratorBuiltin in the open scene."; return false; }

            var tempRoot = new GameObject("~UmaIconCapture");
            tempRoot.hideFlags = HideFlags.DontSave;

            try
            {
                var avatar = Build(tempRoot.transform, recipe.name, race, recipe, generator, slot);

                if (avatar == null) { error = "dressed avatar failed to build."; return false; }

                // FACE THE CAMERA. The icon rig places the camera at `target - viewDirection * distance`, so
                // it looks from -Z toward +Z while a UMA avatar faces +Z. The rotation goes on the avatar,
                // inside a wrapper, because the capture resets the rotation of the object it is handed.
                var subject = new GameObject("~IconSubject");
                subject.transform.SetParent(tempRoot.transform, false);
                avatar.transform.SetParent(subject.transform, false);
                avatar.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

                // Frame the GARMENT, not the body: a dressed avatar renders as one merged mesh, so the
                // garment's region comes from the bones its slot is weighted to. Measured AFTER the rotation,
                // because these are world-space bounds.
                Bounds? framing = null;
                if (TryGetSlotBounds(avatar, slot, out var slotBounds)) framing = slotBounds;

                return InventoryIconRenderPipelineTool.CaptureLiveObjectIconToPath(
                    subject, iconPath, framing, 1f,
                    InventoryIconRenderPipelineTool.IconBackgroundFor(category), out error);
            }
            finally
            {
                Object.DestroyImmediate(tempRoot);
            }
        }
    }
}
#endif
