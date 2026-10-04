#if UNITY_EDITOR
// UmaContentPipelineRegistry.Stages.cs
// The stage DAG. TRUST THIS FOR ORDER AND PREREQUISITES - the routing doc is not authoritative.
//
// Mirrors WorldBuildStageRegistry: a target stage is resolved to its transitive HardPrerequisites
// rather than "everything between two endpoints in registry order". Running a range would drag in the
// other family's stages, because clothing and weapons share the file but not the DAG.
//
// The two families share Ingest -> ValidateRig -> EnsureFolderLayout, then diverge, then rejoin at
// IconCapture -> Register -> Verify. Both branch heads are declared as prerequisites of the join
// stages; ResolvePrerequisiteClosure filters out the branch that does not apply to the run's kind, so
// one declaration serves both families without duplicating the join stages.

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
                    new UmaContentStageId[0],
                    new[] { "itemFolder" }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.Ingest,
                    "Ingest mesh from inbox",
                    new[] { UmaContentStageId.EnsureFolderLayout },
                    new[] { "model" }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.ValidateRig,
                    "Validate rig (bones, weights, single armature)",
                    new[] { UmaContentStageId.Ingest },
                    new[] { "rigReport" }),

                // ---- clothing branch
                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildSlot,
                    "Build SlotDataAsset",
                    new[] { UmaContentStageId.ValidateRig },
                    new[] { "slot" }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.AlignBindPoses,
                    "Align bindposes to the race skeleton",
                    new[] { UmaContentStageId.BuildSlot },
                    new[] { "slotAligned" }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildOverlay,
                    "Build OverlayDataAsset",
                    new[] { UmaContentStageId.BuildSlot },
                    new[] { "overlay" }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildRecipe,
                    "Build UMAWardrobeRecipe",
                    new[] { UmaContentStageId.BuildOverlay, UmaContentStageId.AlignBindPoses },
                    new[] { "recipe" }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildItem,
                    "Build ItemDefinition + ArmorData",
                    new[] { UmaContentStageId.BuildRecipe },
                    new[] { "item", "armor" }),

                // ---- weapon branch
                new UmaContentStageDescriptor(
                    UmaContentStageId.BuildWeaponItem,
                    "Build ItemDefinition + WeaponData",
                    new[] { UmaContentStageId.ValidateRig },
                    new[] { "item", "weaponData" }),

                // ---- join
                new UmaContentStageDescriptor(
                    UmaContentStageId.IconCapture,
                    "Capture inventory icon",
                    new[] { UmaContentStageId.BuildItem, UmaContentStageId.BuildWeaponItem },
                    new[] { "icon" }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.Register,
                    "Register in UMAAssetIndexer + ItemSaveRegistry",
                    new[] { UmaContentStageId.BuildItem, UmaContentStageId.BuildWeaponItem },
                    new[] { "registered" }),

                new UmaContentStageDescriptor(
                    UmaContentStageId.Verify,
                    "Verify (merge, bindposes, icon, resolution)",
                    new[] { UmaContentStageId.Register, UmaContentStageId.IconCapture },
                    new[] { "verifyReport" })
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
                case UmaContentStageId.BuildSlot:
                case UmaContentStageId.AlignBindPoses:
                case UmaContentStageId.BuildOverlay:
                case UmaContentStageId.BuildRecipe:
                case UmaContentStageId.BuildItem:
                    return kind == UmaContentKind.Clothing;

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
        ///     that is what lets one declaration serve both families. A cycle would silently truncate the
        ///     closure, so it is reported rather than ignored.
        ///     </para>
        /// </summary>
        public static List<UmaContentStageId> ResolvePrerequisiteClosure(
            UmaContentStageId target,
            UmaContentKind kind,
            out string problem)
        {
            problem = null;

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

            if (ordered.Count != needed.Count)
                problem = "Closure ordering dropped " + (needed.Count - ordered.Count) + " stage(s).";

            return ordered;
        }

        /// <summary>
        ///     MCP/console probe: dumps the resolved stage order for both families. Exists so the DAG can be
        ///     shown to be correct rather than assumed - in particular that the clothing closure does NOT
        ///     contain the weapon stage and vice versa, and that the shared stages appear exactly once.
        /// </summary>
        public static string DescribePipeline()
        {
            var builder = new System.Text.StringBuilder();

            var kinds = new[] { UmaContentKind.Clothing, UmaContentKind.Weapon };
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
