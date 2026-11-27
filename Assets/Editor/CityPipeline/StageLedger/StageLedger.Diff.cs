// StageLedger.Diff.cs
// Builds the dirty-stage report from the current fingerprint snapshot and the stored ledger.
using System;
using System.Collections.Generic;
using System.Text;

namespace Zombera.World.CityPipeline.WorldBuilder.StageLedger
{
    public static partial class StageLedger
    {
        private static string BuildDiff(LedgerSnapshot current, LedgerSnapshot previous)
        {
            var dirty = new List<StageSnapshot>();
            var clean = new List<WorldBuildStageId>();
            var unmapped = 0;
            var globalChanged = current.ProfileHash != previous.ProfileHash || current.Seed != previous.Seed;

            for (var i = 0; i < current.Stages.Count; i++)
            {
                var stage = current.Stages[i];
                if (stage.Unmapped)
                {
                    unmapped++;
                    continue;
                }

                if (!previous.StageById.TryGetValue(stage.Id, out var old) ||
                    old.Fingerprint != stage.Fingerprint)
                    dirty.Add(stage);
                else
                    clean.Add(stage.Id);
            }

            // shortcut: the ledger stores the union of closures, so a removed method cannot be tied
            // to one stage; it is listed once on the first dirty stage. Upgrade if per-stage method
            // lists become necessary.
            var removed = RemovedMethods(current, previous);
            var lines = new List<string>
            {
                "dirty=" + Int(dirty.Count) + " clean=" + Int(clean.Count) +
                " unmapped=" + Int(unmapped) + " profileChanged=" + (globalChanged ? "true" : "false")
            };

            for (var i = 0; i < dirty.Count; i++)
            {
                var stage = dirty[i];
                var reason = Reason(stage, current, previous, globalChanged);
                var methods = ChangedMethods(stage, previous, i == 0 ? removed : null);
                lines.Add(stage.Id + " reason=" + reason +
                          (methods.Count > 0 ? " methods=" + string.Join(", ", methods) : string.Empty));
            }

            lines.Add("clean: " + JoinIds(clean));
            return string.Join("\n", lines) + "\n";
        }

        private static string Reason(
            StageSnapshot stage,
            LedgerSnapshot current,
            LedgerSnapshot previous,
            bool globalChanged)
        {
            if (!previous.StageById.TryGetValue(stage.Id, out var old))
                return "code";
            if (old.CodeHash != stage.CodeHash)
                return "code";
            if (globalChanged)
                return "profile";

            var prerequisites = WorldBuildStageRegistry.Default.GetDescriptor(stage.Id).HardPrerequisites;
            for (var i = 0; i < prerequisites.Count; i++)
            {
                var id = prerequisites[i];
                var oldFingerprint = previous.StageById.TryGetValue(id, out var before)
                    ? before.Fingerprint
                    : 0UL;
                var newFingerprint = current.StageById.TryGetValue(id, out var now)
                    ? now.Fingerprint
                    : 0UL;
                if (oldFingerprint != newFingerprint)
                    return "prereq:" + id;
            }

            return "code";
        }

        private static List<string> ChangedMethods(
            StageSnapshot stage,
            LedgerSnapshot previous,
            List<string> removed)
        {
            var names = new List<string>();
            foreach (var pair in stage.Methods)
            {
                if (!previous.Methods.TryGetValue(pair.Key, out var oldHash) || oldHash != pair.Value)
                    names.Add(pair.Key);
            }

            names.Sort(StringComparer.Ordinal);
            if (removed != null)
            {
                for (var i = 0; i < removed.Count && names.Count < MaxDiffMethods; i++)
                    names.Add(removed[i]);
            }

            if (names.Count > MaxDiffMethods)
                names.RemoveRange(MaxDiffMethods, names.Count - MaxDiffMethods);
            return names;
        }

        private static List<string> RemovedMethods(LedgerSnapshot current, LedgerSnapshot previous)
        {
            var removed = new List<string>();
            foreach (var pair in previous.Methods)
            {
                if (!current.Methods.ContainsKey(pair.Key))
                    removed.Add(pair.Key);
            }

            removed.Sort(StringComparer.Ordinal);
            return removed;
        }

        private static string JoinIds(List<WorldBuildStageId> ids)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < ids.Count; i++)
            {
                if (builder.Length > 0)
                    builder.Append(", ");
                builder.Append(ids[i]);
            }

            return builder.ToString();
        }
    }
}
