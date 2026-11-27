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
                var reason = Reason(stage, current, previous);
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
            LedgerSnapshot previous)
        {
            if (!previous.StageById.TryGetValue(stage.Id, out var old))
                return "code";
            if (old.CodeHash != stage.CodeHash)
                return "code";

            var field = ChangedProfileField(stage, old);
            if (field != null)
                return "profile:" + field;
            if (stage.ProfileHash != old.ProfileHash)
                return "profile";

            var asset = ChangedAsset(stage, old);
            if (asset != null)
                return "asset:" + asset;
            if (stage.AssetHash != old.AssetHash)
                return "asset";

            if (current.Seed != previous.Seed)
                return "seed";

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

            // Old ledgers folded the whole profile into every fingerprint, so a no-input stage can
            // differ here on the first diff after the format change.
            return "inputs";
        }

        private static string ChangedProfileField(StageSnapshot stage, StageSnapshot old)
        {
            if (stage.ProfileHash == old.ProfileHash)
                return null;

            for (var i = 0; i < stage.ProfileFields.Count; i++)
            {
                var name = stage.ProfileFields[i];
                if (!old.ProfileFieldHashes.TryGetValue(name, out var before) ||
                    !stage.ProfileFieldHashes.TryGetValue(name, out var now) ||
                    before != now)
                    return name;
            }

            var oldNames = SortedKeys(old.ProfileFieldHashes);
            for (var i = 0; i < oldNames.Count; i++)
            {
                if (!stage.ProfileFieldHashes.ContainsKey(oldNames[i]))
                    return oldNames[i];
            }

            return null;
        }

        private static string ChangedAsset(StageSnapshot stage, StageSnapshot old)
        {
            if (stage.AssetHash == old.AssetHash)
                return null;

            var names = SortedKeys(stage.Assets);
            for (var i = 0; i < names.Count; i++)
            {
                var name = names[i];
                if (!old.Assets.TryGetValue(name, out var before) || before != stage.Assets[name])
                    return name;
            }

            var oldNames = SortedKeys(old.Assets);
            for (var i = 0; i < oldNames.Count; i++)
            {
                if (!stage.Assets.ContainsKey(oldNames[i]))
                    return oldNames[i];
            }

            return null;
        }

        private static List<string> SortedKeys(Dictionary<string, ulong> map)
        {
            var names = new List<string>(map.Keys);
            names.Sort(StringComparer.Ordinal);
            return names;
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
