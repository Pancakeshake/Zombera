#if UNITY_EDITOR
// UmaContentPipelineRegistry.Stages.cs
// The stage DAG. TRUST THIS FOR ORDER AND PREREQUISITES - the routing doc is not authoritative.
//
// Mirrors WorldBuildStageRegistry: a target stage is resolved to its transitive HardPrerequisites
// rather than "everything between two endpoints in registry order". Running a range would drag in the
// other family's stages, because clothing and weapons share the file but not the DAG.
//
// The two families share Ingest -> ValidateRig -> EnsureFolderLayout, then diverge, then rejoin at
// Register -> IconCapture -> Verify. Both branch heads are declared as prerequisites of the join
// stages; ResolvePrerequisiteClosure filters out the branch that does not apply to the run's kind, so
// one declaration serves both families without duplicating the join stages.
//
// Register is FIRST of those three, and that is a dependency rather than a preference: IconCapture
// dresses an avatar by asking UMA for the recipe BY NAME, which only resolves once Register has indexed
// it. Declaring them as siblings built bare avatars and rendered empty icons. See the descriptor below.

using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class UmaContentPipelineRegistry
    {
        private static IReadOnlyList<UmaContentStageDescriptor> _stages;

        /// <summary>Every stage, in the order they may execute. Prerequisites decide what actually runs.</summary>
        public static IReadOnlyList<UmaContentStageDescriptor> Stages => _stages ??= BuildDefaultDescriptors();

        private static IReadOnlyList<UmaContentStageDescriptor> BuildDefaultDescriptors()
        {
            // ORDER MATTERS AND IS NOT COSMETIC. The runner emits stages in registry order, so a stage that
            // writes into the item folder must be declared AFTER the stage that creates it. Ingest writes
            // <itemFolder>/Model/, and itemFolder is produced by EnsureFolderLayout - so EnsureFolderLayout
            // is first and Ingest declares it as a hard prerequisite. Declaring them as independent
            // siblings (the first draft) let Ingest run against a null itemFolder.
            return new[]
            {
                new UmaContentStageDescriptor(
                    UmaContentStageId.EnsureFolderLayout,
                    "Ensure canonical item folder layout",
                    new UmaContentStageId[0]),

                new UmaContentStageDescriptor(
                    UmaContentStageId.Ingest,
                    "Ingest mesh from inbox",
                    new[] { UmaContentStageId.EnsureFolderLayout }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.ValidateRig,
                    "Validate rig (bones, weights, single armature)",
                    new[] { UmaContentStageId.Ingest }),

                // ---- fitted-garment branch
                // DECLARED BEFORE BuildOverlay ON PURPOSE. The runner emits in registry order, and this branch
                // must produce the slot BEFORE the overlay/recipe stages that consume it. Declaring it later -
                // next to the weapon branch, which reads more naturally - put BuildOverlay earlier in the list
                // than BuildFittedSlot and would have built an overlay from a slot that did not exist yet.
                //
                // ORDER IN THIS BRANCH IS THE WHOLE SAFETY PROPERTY. Decimate and fit both change vertex
                // positions, and weights are only valid for the positions they were derived from. Measured:
                // Shirt_White's weights were authored and then sculpted past, which tore it 13.85x. Chaining
                // DecimateMesh -> FitToBody -> TransferWeights makes it impossible to weight before the last
                // geometry change.
                new UmaContentStageDescriptor(
                    UmaContentStageId.PrepMeshSource,
                    "Import bare mesh source (no rig expected)",
                    new[] { UmaContentStageId.EnsureFolderLayout }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.DecimateMesh,
                    "Decimate to triangle budget",
                    new[] { UmaContentStageId.PrepMeshSource }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.FitToBody,
                    "Fit to the race body (scale, align, clearance)",
                    new[] { UmaContentStageId.DecimateMesh }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.TransferWeights,
                    "Transfer weights from the body surface",
                    new[] { UmaContentStageId.FitToBody }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildFittedSlot,
                    "Build SlotDataAsset from the fitted mesh",
                    new[] { UmaContentStageId.TransferWeights }),

                // ---- clothing branch
                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildSlot,
                    "Build SlotDataAsset",
                    new[] { UmaContentStageId.ValidateRig }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.AlignBindPoses,
                    "Align bindposes to the race skeleton",
                    new[] { UmaContentStageId.BuildSlot }),

                // BOTH GARMENT BRANCH HEADS ARE DECLARED HERE, the same way Register declares BuildItem and
                // BuildWeaponItem. ResolvePrerequisiteClosure walks prerequisites from the target and skips the
                // inapplicable one, so one declaration serves both families.
                //
                // Declaring only BuildSlot was a real bug, not a tidiness issue: the FittedGarment closure came
                // out at 6 stages, containing BuildOverlay..Verify but NOT the fitted branch at all, because
                // nothing declared a path back to it. It would have built an overlay for a slot that was never
                // produced - and reported success.
                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildOverlay,
                    "Build OverlayDataAsset",
                    new[] { UmaContentStageId.BuildSlot, UmaContentStageId.BuildFittedSlot }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildRecipe,
                    "Build UMAWardrobeRecipe",
                    new[] { UmaContentStageId.BuildOverlay, UmaContentStageId.AlignBindPoses }),

                // BuildBodyHide sits between the recipe and the item: the recipe must exist before its
                // MeshHideAssets can be replaced, and BuildItem must not run unless the hide read-back
                // passed. Declaring it as a prerequisite of BuildItem also keeps it out of a run whose
                // target is BuildRecipe itself.
                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildBodyHide,
                    "Build body-hide MeshHideAssets from the mask",
                    new[] { UmaContentStageId.BuildRecipe }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildItem,
                    "Build ItemDefinition + ArmorData",
                    new[] { UmaContentStageId.BuildRecipe, UmaContentStageId.BuildBodyHide }),

                // ---- weapon branch
                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildWeaponItem,
                    "Build ItemDefinition + WeaponData",
                    new[] { UmaContentStageId.ValidateRig }),

                // ---- join
                // ICONCAPTURE DEPENDS ON REGISTER, AND THAT DEPENDENCY IS THE WHOLE POINT.
                //
                // It renders the item WORN, so UmaDressedAvatar.Build dresses an avatar through
                // avatar.SetSlot(recipe.wardrobeSlot, recipe.name). That resolves the recipe BY NAME via
                // DynamicCharacterAvatar.FindSlotRecipe, and a recipe that was created moments ago is not in
                // that index until Register puts it there ("also populates raceRecipes for this session,
                // which is what makes SetSlot-by-name resolve" - see UmaRegisterStage).
                //
                // Declaring IconCapture as a SIBLING of Register - both plain children of BuildItem - put it
                // first in registry order and let it run against an unindexed recipe. SetSlot then does not
                // throw: it logs "Unable to find slot or recipe for Slotname X Recipename Y" and returns, so
                // the avatar builds BARE and the icon is a nude body with no garment in it.
                //
                // MEASURED on the first five-garment run: all five warnings fired, and the four batch-built
                // icons were the same bare avatar. The fifth, Camo_Hat, was re-run in a later job AFTER
                // Register had indexed it and its icon correctly shows the hat - which is the experiment that
                // identifies the cause rather than merely correlating with it.
                // REGISTER MUST BE DECLARED BEFORE ICON CAPTURE. Emission order is DECLARATION order, not a topological
                // sort: the runner collects the closure and then walks this array, so a prerequisite edge decides
                // membership only. IconCapture lists Register as its prerequisite and was declared first anyway, so
                // Register ran AFTER it - which is exactly the failure measured on the first five-garment run (all five
                // warnings fired and four batch-built icons were the same bare avatar, while the one garment re-run after
                // Register had indexed it rendered correctly). The fix is this swap, not the edge, which was already right.
                new UmaContentStageDescriptor(
                    UmaContentStageId.Register,
                    "Register in UMAAssetIndexer + ItemSaveRegistry",
                    new[] { UmaContentStageId.BuildItem, UmaContentStageId.BuildWeaponItem }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.IconCapture,
                    "Capture inventory icon",
                    new[] { UmaContentStageId.Register }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.Verify,
                    "Verify (merge, bindposes, icon, resolution)",
                    new[] { UmaContentStageId.Register, UmaContentStageId.IconCapture })
            };
        }

        /// <summary>
        ///     True when <paramref name="id" /> participates in a run of <paramref name="kind" />. The two
        ///     families share ingest and the join stages; only their middle sections differ.
        /// </summary>
        public static bool IsApplicable(UmaContentStageId id, UmaContentKind kind)
        {
            switch (id)
            {
                // Generated from a bare mesh: there is no incoming rig to validate and no authored slot to
                // align, because BuildFittedSlot writes the race's bind poses by construction.
                case UmaContentStageId.PrepMeshSource:
                case UmaContentStageId.DecimateMesh:
                case UmaContentStageId.FitToBody:
                case UmaContentStageId.TransferWeights:
                case UmaContentStageId.BuildFittedSlot:
                    return kind == UmaContentKind.FittedGarment;

                case UmaContentStageId.BuildSlot:
                case UmaContentStageId.AlignBindPoses:
                    return kind == UmaContentKind.Clothing;

                // Shared by BOTH garment families: whichever branch produced the slot, the overlay, recipe,
                // body-hide and item stages that follow are identical - so they are declared once and reached
                // by dependency.
                case UmaContentStageId.BuildOverlay:
                case UmaContentStageId.BuildRecipe:
                case UmaContentStageId.BuildBodyHide:
                case UmaContentStageId.BuildItem:
                    return kind == UmaContentKind.Clothing || kind == UmaContentKind.FittedGarment;

                case UmaContentStageId.BuildWeaponItem:
                    return kind == UmaContentKind.Weapon;

                default:
                    return true;
            }
        }

        /// <summary>
        ///     The stages a target actually needs, in registry order: the target, its transitive
        ///     <see cref="UmaContentStageDescriptor.HardPrerequisites" />, and nothing else.
        ///     <para>
        ///     Prerequisites that do not apply to <paramref name="kind" /> are skipped WITHOUT being walked -
        ///     that is what lets one declaration serve both families. The resulting order is then checked
        ///     against the prerequisite edges, so a cyclic or mis-ordered declaration is reported rather than
        ///     emitted in an order that breaks the dependency.
        ///     </para>
        /// </summary>
        public static List<UmaContentStageId> ResolvePrerequisiteClosure(
            UmaContentStageId target,
            UmaContentKind kind,
            out string problem)
        {
            problem = null;

            // THE TARGET IS NOT FILTERED SILENTLY. The IsApplicable skip below exists so ONE declaration can serve
            // both families: an inapplicable PREREQUISITE simply contributes nothing, which is correct. Applied to the
            // TARGET it produced needed = {} with problem = null, so RunOneItem ran no stage and returned Success
            // "executed 0 of 0 stage(s)" - a 29-item batch with the stage popup on the other family's stage wrote
            // nothing and reported items=29 ok=29 failed=0.
            if (!IsApplicable(target, kind))
            {
                problem = "target stage " + target + " does not apply to a " + kind +
                          " run, so it resolves to no stages at all.";
                return new List<UmaContentStageId>();
            }

            var byId = new Dictionary<UmaContentStageId, UmaContentStageDescriptor>();
            for (var i = 0; i < Stages.Count; i++)
                byId[Stages[i].Id] = Stages[i];

            var needed = new HashSet<UmaContentStageId>();
            var pending = new Stack<UmaContentStageId>();
            pending.Push(target);

            while (pending.Count > 0)
            {
                var id = pending.Pop();
                if (!IsApplicable(id, kind))
                    continue;

                if (!needed.Add(id))
                    continue;

                if (!byId.TryGetValue(id, out var descriptor))
                {
                    problem = "No descriptor registered for stage " + id + ".";
                    return new List<UmaContentStageId>();
                }

                for (var i = 0; i < descriptor.HardPrerequisites.Count; i++)
                    pending.Push(descriptor.HardPrerequisites[i]);
            }

            // Registry order, filtered to the closure - never enum order, never declaration order.
            var ordered = new List<UmaContentStageId>(needed.Count);
            for (var i = 0; i < Stages.Count; i++)
            {
                if (needed.Contains(Stages[i].Id))
                    ordered.Add(Stages[i].Id);
            }

            // THE EDGES ENFORCE THE ORDER, NOT THE COMMENTS. The runner emits this list in order, so every
            // applicable prerequisite must already appear before its dependent. The visited set above absorbs a
            // cycle, which leaves at least one such edge inverted - so a cycle, or a declaration in the wrong
            // order, is reported here instead of being run in an order that breaks the dependency.
            problem = FindOrderViolation(ordered, byId);
            return ordered;
        }

        /// <summary>
        ///     The first prerequisite edge that <paramref name="ordered" /> violates, or null when every edge
        ///     points backwards. A cycle leaves at least one edge inverted, because no linear order can satisfy
        ///     it. An inapplicable prerequisite is absent from the list and contributes no edge.
        /// </summary>
        private static string FindOrderViolation(
            List<UmaContentStageId> ordered,
            Dictionary<UmaContentStageId, UmaContentStageDescriptor> byId)
        {
            for (var i = 0; i < ordered.Count; i++)
            {
                var prerequisites = byId[ordered[i]].HardPrerequisites;
                for (var p = 0; p < prerequisites.Count; p++)
                {
                    if (ordered.IndexOf(prerequisites[p]) >= i)
                        return "Registry order does not emit prerequisite " + prerequisites[p] +
                               " before " + ordered[i] + ", so the closure cannot run in dependency order " +
                               "(a cyclic or mis-ordered declaration).";
                }
            }

            return null;
        }

        /// <summary>
        ///     MCP/console probe: dumps the resolved stage order for both families. Exists so the DAG can be
        ///     shown to be correct rather than assumed - in particular that the clothing closure does NOT
        ///     contain the weapon stage and vice versa, and that the shared stages appear exactly once.
        /// </summary>
        public static string DescribePipeline()
        {
            var builder = new System.Text.StringBuilder();

            var kinds = new[]
            {
                UmaContentKind.Clothing, UmaContentKind.Weapon, UmaContentKind.FittedGarment
            };
            for (var k = 0; k < kinds.Length; k++)
            {
                var closure = ResolvePrerequisiteClosure(
                    UmaContentStageId.Verify, kinds[k], out var problem);

                builder.AppendLine(kinds[k] + ": " + closure.Count + " stage(s)" +
                                   (string.IsNullOrEmpty(problem) ? string.Empty : "  PROBLEM: " + problem));

                for (var i = 0; i < closure.Count; i++)
                    builder.AppendLine("   " + (i + 1) + ". " + closure[i]);
            }

            return builder.ToString().TrimEnd();
        }
    }
}
#endif
