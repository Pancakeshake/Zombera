#if UNITY_EDITOR
// UmaWeaponDuplicateMigration.cs
// One-off migration: de-duplicate the five weapons whose ItemDefinition exists three times.
//
// THE WORKLIST IS HARDCODED ON PURPOSE. This is a migration, not general tooling - and the evidence for it
// came from a specific measurement, not from a rule:
//
//   UmaItemAuditAll found 5 groups of 3, and in EVERY group the copy at
//   01_Game/05_Combat/Weapons/<Item>/<Item>.asset had three referrers INCLUDING ItemSaveRegistry and
//   World 1.unity, while the 02_Shared/ScriptableObjects/Items/** copies had one or two and NEVER
//   ItemSaveRegistry.
//
//   A general rule ("keep the 01_Game copy") would be right for these five and would silently do the wrong
//   thing the first time content is authored somewhere else. The survivor is named per item instead.
//
// ItemSaveRegistry and PlayerSpawner reference all three copies of everything because
// ItemsCatalogBuildTool.LoadAllItemDefinitions() SWEEPS rather than curates - so their counts prove nothing
// on their own. What discriminates is the scene reference and the registry, and both point the same way.

using System.Collections.Generic;
using System.Text;
using UnityEditor;

namespace Zombera.Editor
{
    /// <summary>De-duplicates the five weapons with three ItemDefinitions each.</summary>
    public static class UmaWeaponDuplicateMigration
    {
        private sealed class Entry
        {
            public string Item;
            public string Category;
            public string Canonical;

            /// <summary>False when the item's own data is contradictory and a human must choose the folder.</summary>
            public bool Consolidate;
            public string Note;
        }

        private const string WeaponFolder = "Assets/01_Game/05_Combat/Weapons/";

        private static readonly Entry[] Worklist =
        {
            new()
            {
                Item = "Fire_Axe", Category = "Melee", Consolidate = true,
                Canonical = WeaponFolder + "Fire_Axe/Fire_Axe.asset"
            },
            new()
            {
                Item = "FryingPan", Category = "Melee", Consolidate = true,
                Canonical = WeaponFolder + "FryingPan/FryingPan.asset"
            },
            new()
            {
                Item = "Pool_cue", Category = "Melee", Consolidate = true,
                Canonical = WeaponFolder + "Pool_cue/Pool_cue.asset"
            },
            new()
            {
                Item = "SledgeHammer", Category = "Melee", Consolidate = true,
                Canonical = WeaponFolder + "SledgeHammer/SledgeHammer.asset"
            },

            // 50_Cal IS DE-DUPLICATED BUT NOT CONSOLIDATED, because its own data contradicts itself and
            // picking a folder would mean picking which half of it to believe:
            //   weaponCategory: 3 (Melee)   vs   animationProfileId: rifle,
            //   effectiveRange: 65, magazineSize: 30, recoilForce: 0.55, baseDamage: 24
            // Everything except weaponCategory is a rifle. This is a pre-existing content bug, and its
            // correct category is a content decision, not something a migration should infer.
            new()
            {
                Item = "50_Cal", Category = "Melee", Consolidate = false,
                Canonical = WeaponFolder + "50_Cal/50_Cal.asset",
                Note = "weaponCategory says Melee but animationProfileId says rifle"
            }
        };

        /// <summary>MCP/console entry point: queues the whole migration as ONE job.</summary>
        public static string QueueRun()
        {
            return EditorJobQueue.TryBegin("uma-weapon-dedupe-migration", Run, out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static EditorJobResult Run()
        {
            var report = new StringBuilder();
            report.AppendLine("weapon duplicate migration: " + Worklist.Length + " item(s)");
            report.AppendLine();

            var deduped = 0;
            var consolidated = 0;
            var deferred = new List<string>();

            for (var i = 0; i < Worklist.Length; i++)
            {
                var entry = Worklist[i];
                report.AppendLine("=== " + entry.Item + " ===");

                var dedupe = UmaItemDeduplication.RunNow(entry.Item, entry.Category, entry.Canonical);
                report.AppendLine(dedupe.Details ?? dedupe.Error);
                if (dedupe.Ok) deduped++;

                if (!entry.Consolidate)
                {
                    deferred.Add(entry.Item + " - " + entry.Note);
                    report.AppendLine("NOT CONSOLIDATED: " + entry.Note);
                    report.AppendLine();
                    continue;
                }

                var consolidate = UmaItemConsolidation.RunNow(entry.Item, entry.Category, apply: true);
                report.AppendLine(consolidate);
                if (consolidate.Contains("failed=0") && !consolidate.Contains("REFUSING")) consolidated++;

                report.AppendLine();
            }

            report.AppendLine("deduped=" + deduped + " consolidated=" + consolidated +
                              " deferred=" + deferred.Count);

            if (deferred.Count > 0)
            {
                report.AppendLine();
                report.AppendLine("DEFERRED (needs a content decision, not a migration):");
                for (var i = 0; i < deferred.Count; i++)
                    report.AppendLine("  " + deferred[i]);
            }

            return EditorJobResult.Success(report.ToString());
        }
    }
}
#endif
