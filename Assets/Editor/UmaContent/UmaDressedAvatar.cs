#if UNITY_EDITOR
using System.Collections.Generic;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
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
            var single = recipe == null
                ? new UMAWardrobeRecipe[0]
                : new[] { recipe };
            return BuildOutfit(parent, label, race, single, generator, garmentOnly);
        }

        /// <summary>
        ///     Builds one avatar wearing SEVERAL garments - a whole outfit rather than a single item.
        ///     <para>
        ///     Each recipe occupies its own wardrobe slot, so Chest and Legs coexist; UMA keys the wardrobe
        ///     by slot, so two recipes that claimed the SAME slot would silently fight and only one would
        ///     survive. That is worth knowing before passing a list.
        ///     </para>
        /// </summary>
        public static GameObject BuildOutfit(
            Transform parent,
            string label,
            string race,
            IReadOnlyList<UMAWardrobeRecipe> recipes,
            UMAGeneratorBuiltin generator,
            SlotDataAsset garmentOnly = null,
            bool warnOnFailure = true)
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

            for (var i = 0; recipes != null && i < recipes.Count; i++)
            {
                var worn = recipes[i];
                if (worn == null)
                    continue;

                // PASS THE RECIPE OBJECT, NOT ITS NAME. `SetSlot(slotName, recipeName)` resolves through
                // FindSlotRecipe and, when that lookup fails, does NOTHING - the only signal is a
                // Debug.LogWarning behind `if (Debug.isDebugBuild)`, so in an editor batch the failure is
                // completely silent. Measured: all ten lineup avatars came back at exactly 6336 vertices,
                // the bare body, with wardrobeSet=9, after a day of rebuilding items had invalidated
                // name-based resolution. The object overload takes utr.wardrobeSlot straight off the asset
                // and skips the lookup, so it cannot go stale.
                var applied = avatar.SetSlot(worn);
                if (!applied && warnOnFailure)
                {
                    Debug.LogWarning("[UmaDressedAvatar] SetSlot refused recipe '" + worn.name
                                     + "' for slot '" + worn.wardrobeSlot + "' while building " + label);
                }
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

            // DISCARD THE DEFERRED BUILD ENTIRELY - do not invoke it.
            //
            // `BuildCharacter()` schedules `InternalGenerateSingleUMA` on `EditorApplication.delayCall` when
            // the editor is compiling or updating. That method begins with `CleanupGeneratedData()`, which
            // DESTROYS the generated mesh, and it is not safe to run from here: invoked synchronously it
            // throws NullReferenceException at DynamicCharacterAvatar.cs:772 on `predefinedDNA.Clone()`, and
            // left pending it fires later against a destroyed avatar (MissingReferenceException at :755).
            // Either way the net result was an avatar with `renderers=0`.
            //
            // The mesh is generated explicitly below instead, so the deferred path is never needed.
            //
            // ONLY THIS AVATAR'S ENTRY IS REMOVED. `EditorApplication.delayCall` is ONE multicast delegate,
            // so the `delayCall = null` this used to do discarded every other pending callback in the editor
            // as well - another tool's deferred step, a postprocessor continuation - and the loss landed on
            // whichever tool queued first. UMA queues a method group on the avatar instance, so its entry
            // can be picked out of the invocation list and the rest left to fire as normal.
            CancelUmaDeferredBuild(avatar);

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

            // FIRE NO EVENTS, AND THAT IS NOT AN OPTIMISATION - IT IS WHAT LETS A GARMENT-ONLY AVATAR BUILD.
            //
            // `fireEvents: true` runs UMAReady -> umaData.FireUpdatedEvent -> DynamicDNAConverterController
            // .ApplyHeightMassRadius -> BaseCharacterModifier.UpdateCharacterHeightMassRadius, which does
            //     int boneHash = _mechanimBoneDict["Head"];
            //     var pos = skeleton.GetRelativePosition(boneHash);
            // with NO BoneExists guard (BaseCharacterModifier.cs:462-463; the neighbouring Neck and eye
            // lookups at 465 and 476 DO guard, this one does not). The slot filter above deliberately leaves
            // only the garment in the recipe, so a garment weighted to foot or leg bones has no "Head" in its
            // skeleton and that line throws `System.Exception: Bone not found.`
            //
            // MEASURED: with events on, Boots and Camo_Pants failed IconCapture with exactly that stack while
            // the shirt, backpack and hat passed. The only difference between them is whether the garment's
            // own bones happen to include Head, so which garments failed was decided by their weighting
            // rather than by anything about the item.
            //
            // Height, mass and radius describe a real character for gameplay and its collider; a throwaway
            // icon avatar has neither. By this point GenerateSingleUMA has already merged and uploaded the
            // mesh, and its `false` branch calls umaData.Show() and returns, so the renderers read below are
            // complete.
            // ONLY GENERATE IF THE FLUSH ABOVE DID NOT. Running both would generate twice, and the second
            // pass begins with CleanupGeneratedData - the same mesh-destroying step the deferred call did.
            if (avatar.GetComponentsInChildren<Renderer>(true).Length == 0)
                generator.GenerateSingleUMA(avatar.umaData, false);

            // RE-ASSERT keepAvatar AFTER GENERATION. It is set at the top of this method, but that is BEFORE
            // ChangeRace and BuildCharacter, and the avatar ends up with the flag off: measured by building
            // the five-item outfit, capturing it successfully inside the same call, then finding
            // `renderers=0` on the very next call - the generator had cleaned the mesh up between them.
            // Setting it here, after the mesh exists, is what makes the avatar survive.
            avatar.keepAvatar = true;

            var renderers = avatar.umaData.GetRenderers();
            if (renderers == null || renderers.Length == 0)
                return null;

            return go;
        }

        /// <summary>
        ///     Removes UMA's deferred build for <paramref name="avatar" /> from
        ///     <see cref="EditorApplication.delayCall" /> and leaves every other pending callback alone.
        ///     <para>
        ///     UMA's <c>GenerateSingleUMA()</c> queues the private <c>InternalGenerateSingleUMA</c> as a method
        ///     group bound to the avatar, so the entry is identifiable by its target and method name. Nothing
        ///     else in the list is touched: clearing the whole list (what this call replaced) cancelled work
        ///     queued by any other tool in the same editor session.
        ///     </para>
        /// </summary>
        private static void CancelUmaDeferredBuild(DynamicCharacterAvatar avatar)
        {
            const string umaEntry = "InternalGenerateSingleUMA";

            var pending = EditorApplication.delayCall;
            if (pending == null) return;

            System.Delegate remaining = null;
            var calls = pending.GetInvocationList();
            for (var i = 0; i < calls.Length; i++)
            {
                var call = (EditorApplication.CallbackFunction)calls[i];
                if (ReferenceEquals(call.Target, avatar) && call.Method.Name == umaEntry) continue;
                remaining = System.Delegate.Combine(remaining, call);
            }

            EditorApplication.delayCall = remaining as EditorApplication.CallbackFunction;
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

                // 1f IS THE CLOTHING FRAME, deliberately different from the weapon values. This is not the
                // whole-object framing the weapon paths use: `framing` is the box around the garment's own
                // weighted bones, already padded by TryGetSlotBounds, so at 1f the camera sees that box and the
                // body overflows the cell. Raising the multiplier would crop the garment the icon is OF - the
                // failure UmaFinalStages measured at zoom 2 (0.83-0.87 fill, katana clipped) - and lowering it
                // would shrink the garment into a full-body photograph. The subject-fill assertion in the
                // capture tool measures the result of this choice rather than the constant.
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
