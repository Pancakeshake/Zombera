#if UNITY_EDITOR
// UmaVerifyStage.cs
// Builds the source race twice - bare, and wearing the recipe - and compares the merged skeleton.
//
// THIS IS THE ONLY STAGE THAT CATCHES A BINDPOSE MISMATCH, and it is not optional politeness. Counting
// bones and weighted vertices does NOT prove a rig is correct: the first broken export passed every
// count (one armature, 158 bones, 100% of vertices weighted) and still rendered as a spiked head.
//
// UMA matches a garment bone to a body bone on (name hash, bindpose) as a PAIR. When the name matches
// but the bindpose does not, UMA does not error - it appends a SECOND bone of the same name, and that
// duplicate is driven by nothing, so the garment stops tracking the body. It shows up here as a rising
// bone count with an unchanged vertex count telling you the recipe never applied.
//
// Builds are done with UMAGeneratorBuiltin.GenerateSingleUMA, which runs the whole generation in one
// call, so this stays inside a single editor job with no frame boundary.

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Editor
{
    /// <summary>Proves the recipe merges onto the race skeleton without duplicating bones.</summary>
    public sealed class UmaVerifyStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.Verify;

        public void Execute(UmaContentContext context)
        {
            context.Section("Verify");

            // A weapon has no UMA recipe, so there is no merge to check. Its failure modes are different -
            // an unlinked WeaponData, a missing socket prefab, an unassigned icon - and are checked instead.
            if (context.Kind == UmaContentKind.Weapon)
            {
                VerifyWeapon(context);
                return;
            }

            if (context.Recipe == null)
            {
                context.Fail("no recipe to verify.");
                return;
            }

            // RESOLVED THE WAY UMA BINDS AN AVATAR, not by "whichever generator the traversal reaches first".
            // BuildAvatar binds through UmaGlobalLibraryService.TryBindAvatarLibrary, which uses exactly this
            // scene-scoped lookup, so the generator this stage measures with is the one UMA binds to the avatar.
            // With more than one rig in the scene an order-first pick is not reproducible, and the icon capture
            // makes its own pick - neither of which reported which generator it used.
            var avatarScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            UmaGlobalLibraryService.TryResolveLibraryForScene(avatarScene, out _, out var baseGenerator);
            var generator = baseGenerator as UMAGeneratorBuiltin;
            if (generator == null)
            {
                // NOT CREATED ON DEMAND: a generator's texture-merge and mesh-combiner references are scene
                // setup, and one added at runtime has neither - UMAGeneratorBuiltin.Awake logs
                // "No TextureMerge set!" and the texture pass cannot run. A generator IS scene state, so this
                // refuses by name rather than letting the verdict depend on it silently.
                context.Fail("no UMAGeneratorBuiltin for scene '" + SceneLabel(avatarScene) +
                             "'; verification needs one to build. Open a scene that carries the UMA context " +
                             "and its generator (the UMA_GLIB rig), then re-run.");
                return;
            }

            context.Line("generator: '" + generator.name + "' in scene '" +
                         SceneLabel(generator.gameObject.scene) + "'");

            var tempRoot = new GameObject("~UmaContentVerify");
            tempRoot.hideFlags = HideFlags.DontSave;

            try
            {
                // The bare build's inputs - race, generator, no recipe - do not vary per item, so a cache WOULD
                // be safe within a batch: checked, and no stage in this pipeline writes a RaceData, a base
                // recipe, a base slot or a TPose (they write per-item slots, overlays, recipes and items). It is
                // still not cached, because the cost being saved is not there: the whole stage, bare AND worn
                // build, measured 17-37 ms per item over a ten-item batch (artifacts/uma-content/outfit-set.txt),
                // so a cache would buy about 10 ms an item and would have to be invalidated whenever a race
                // asset is edited in place without a domain reload.
                var bare = BuildAvatar(tempRoot, "Bare", context.SourceRace, null, generator, context);
                if (!bare.Ok)
                {
                    context.Fail("bare avatar failed to build.");
                    return;
                }

                var worn = BuildAvatar(tempRoot, "Worn", context.SourceRace, context.Recipe, generator, context);
                if (!worn.Ok)
                {
                    context.Fail("dressed avatar failed to build.");
                    return;
                }

                var extraBones = worn.Bones - bare.Bones;
                var extraVerts = worn.Vertices - bare.Vertices;

                context.Line("bare : verts=" + bare.Vertices + " bones=" + bare.Bones);
                context.Line("worn : verts=" + worn.Vertices + " bones=" + worn.Bones);
                context.Line("delta: verts=" + extraVerts + " bones=" + extraBones);

                if (extraVerts <= 0)
                {
                    context.Fail("the recipe contributed no geometry - it did not apply.");
                    return;
                }

                // A RISING bone count means duplicated bones. A FALLING one is expected and correct:
                // `Hides` removes a base body slot, and that slot may own bones nothing else uses. Measured
                // on the test garment: hiding MaleTorso took the merged skeleton from 111 bones to 107. The
                // first version of this check treated any change as failure and reported "-4 bones" as a
                // bindpose mismatch, which is the opposite of what happened.
                if (extraBones > 0)
                {
                    context.Fail("the garment added " + extraBones +
                                 " bone(s): its bindposes do not match " + context.SourceRace +
                                 ", so UMA duplicated them and the garment will not track the body. " +
                                 "AlignBindPosesStage should have prevented this.");
                    return;
                }

                if (extraBones < 0)
                {
                    context.Line("PASS: -" + (-extraBones) +
                                 " bone(s) removed by Hides, which is expected when a hidden body slot owned " +
                                 "bones nothing else used.");
                }

                if (!VerifyFittedGeometry(context)) return;

                context.Line("PASS: merged onto the existing skeleton with no duplicate bones.");
            }
            finally
            {
                Object.DestroyImmediate(tempRoot);
            }
        }

        /// <summary>A scene path for a message, with the untitled case named rather than left blank.</summary>
        private static string SceneLabel(UnityEngine.SceneManagement.Scene scene) =>
            string.IsNullOrEmpty(scene.path) ? "(untitled)" : scene.path;

        /// <summary>
        ///     Enforces the analytic verdict the fit stage measured, and is the reason <see cref="UmaFitQuality" />
        ///     exists. Strict fails the run - a garment with cloth inside the body, a chord through it, or a hole in
        ///     it is not shippable whatever its vertex count says. Relaxed only reports, because a cape or a backpack
        ///     is meant to stand off the body and the same geometry is correct there.
        ///     <para>
        ///     This replaces a colour threshold over a render, which stopped meaning anything once the overlay carried
        ///     the authored albedo: warm-white fabric reads as skin. See UmaFitAcceptance for the measurements and the
        ///     runs that motivated each one.
        ///     </para>
        /// </summary>
        private static bool VerifyFittedGeometry(UmaContentContext context)
        {
            var acceptance = context.FitAcceptance;

            // A clothing or weapon run has nothing fitted to judge; only the fitted-garment branch measures this.
            if (acceptance == null) return true;

            if (acceptance.Acceptable)
            {
                context.Line("PASS: fitted geometry is inside every limit (penetration, chords, folds, stretch, coverage).");
                return true;
            }

            for (var i = 0; i < acceptance.Failures.Count; i++)
                context.Line((context.FitQuality == UmaFitQuality.Relaxed ? "WARN: " : "PROBLEM: ") +
                             acceptance.Failures[i]);

            if (context.FitQuality == UmaFitQuality.Relaxed)
                return true;

            context.Fail("the fitted garment fails " + acceptance.Failures.Count +
                         " geometric check(s). The measurements are in the FitToBody section above; " +
                         "UmaFitQuality.Relaxed downgrades this to a warning for garments meant to stand off the body.");
            return false;
        }

        /// <summary>
        ///     Checks the weapon wiring. There is no merge to prove, so this asserts the links a weapon
        ///     actually depends on: WeaponSystem reads <c>equippedWeaponData</c>, EquipmentSystem instantiates
        ///     <c>equippedVisualPrefab</c> at a socket, and the inventory UI reads <c>inventoryIcon</c>. Each
        ///     of those is a silent no-op when null.
        /// </summary>
        private static void VerifyWeapon(UmaContentContext context)
        {
            var item = context.Item;
            if (item == null)
            {
                context.Fail("no ItemDefinition was built.");
                return;
            }

            var problems = new List<string>();

            if (item.itemType != Zombera.Inventory.ItemType.Weapon)
                problems.Add("itemType is " + item.itemType + ", expected Weapon.");

            if (string.IsNullOrWhiteSpace(item.itemId))
                problems.Add("itemId is empty; the save system resolves items by it.");

            if (item.equippedWeaponData == null)
                problems.Add("equippedWeaponData is null; WeaponSystem would have no tuning to read.");

            if (item.equippedVisualPrefab == null)
            {
                problems.Add("equippedVisualPrefab is null; the weapon would never appear in hand.");
            }
            else
            {
                // THE REFERENCE EXISTING IS NOT THE REFERENCE BEING RIGHT. A re-ingest that landed a
                // differently-named FBX leaves the prefab nesting the PREVIOUS model by GUID, and
                // `!= null` cannot see that. Assert what the prefab actually nests.
                var prefabPath = AssetDatabase.GetAssetPath(item.equippedVisualPrefab);
                var nested = UmaBuildWeaponItemStage.NestedModelPaths(prefabPath);
                if (!UmaBuildWeaponItemStage.ContainsPath(nested, context.ModelAssetPath))
                {
                    problems.Add(nested.Count > 0
                        ? "equippedVisualPrefab nests '" + nested[0] + "', not this run's model '" +
                          context.ModelAssetPath + "'; the weapon in hand would render the previous geometry."
                        : "equippedVisualPrefab nests no model at all, so it cannot follow this run's model '" +
                          context.ModelAssetPath + "'; the weapon in hand would render whatever it already holds.");
                }
            }

            if (item.inventoryIcon == null)
                problems.Add("inventoryIcon is null; the inventory slot would render blank.");

            context.Line("itemId=" + item.itemId + " category=" +
                         (item.equippedWeaponData != null
                             ? item.equippedWeaponData.weaponCategory.ToString()
                             : "(no weapon data)"));

            if (problems.Count > 0)
            {
                for (var i = 0; i < problems.Count; i++)
                    context.Line("PROBLEM: " + problems[i]);
                context.Fail(problems.Count + " weapon wiring problem(s).");
                return;
            }

            context.Line("PASS: weapon item, weapon data, socket prefab and icon are all linked.");
        }

        private static (bool Ok, int Vertices, int Bones) BuildAvatar(            GameObject parent,
            string label,
            string race,
            UMAWardrobeRecipe recipe,
            UMAGeneratorBuiltin generator,
            UmaContentContext context)
        {
            var go = new GameObject("Verify_" + label);
            go.transform.SetParent(parent.transform, false);
            go.AddComponent<Animator>();
            var avatar = go.AddComponent<DynamicCharacterAvatar>();

            // The exporter's three requirements, and they apply to any editor-time build:
            // markNotReadable keeps the CPU mesh, keepAvatar stops UMA tearing the result down, and the
            // animator-recreation flag avoids UMA destroying Animators in editor contexts.
            avatar.markNotReadable = false;
            avatar.keepAvatar = true;
            avatar.RecreateAnimatorOnRaceChange = false;

            UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
            UmaAnimationControllerUtility.EnsureAnimationController(avatar);

            avatar.ChangeRace(race);

            if (recipe != null)
            {
                // SetSlot(slotName, recipeName) resolves by FILE NAME, and requires the recipe to be filed
                // under the race and its wardrobeSlot - which is why Register runs before Verify.
                avatar.SetSlot(recipe.wardrobeSlot, recipe.name);
            }

            avatar.BuildCharacter();
            if (avatar.umaData == null)
            {
                context.Line(label + ": no UMAData");
                return (false, 0, 0);
            }

            generator.GenerateSingleUMA(avatar.umaData, true);

            var renderers = avatar.umaData.GetRenderers();
            if (renderers == null || renderers.Length == 0)
            {
                context.Line(label + ": no renderers");
                return (false, 0, 0);
            }

            var vertices = 0;
            for (var i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].sharedMesh != null)
                    vertices += renderers[i].sharedMesh.vertexCount;
            }

            var bones = renderers[0].bones != null ? renderers[0].bones.Length : 0;
            return (true, vertices, bones);
        }
    }
}
#endif
