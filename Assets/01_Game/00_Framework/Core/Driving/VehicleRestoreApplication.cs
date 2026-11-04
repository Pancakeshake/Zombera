// Maps planner decisions onto existing restored cars before the host creates anything, so a repeat load updates.
using System;
using System.Collections.Generic;

namespace Zombera.Driving
{
    public enum VehicleRestoreOperationKind
    {
        ClaimParked = 0,
        SpawnFromModel = 1,
        UpdateExisting = 2,
        Dropped = 3,
        Unresolved = 4
    }

    /// <summary>One host action: use a world parked car, spawn a prefab, update an existing car, or keep/drop.</summary>
    public sealed class VehicleRestoreOperation
    {
        public VehicleRestoreDecision Decision { get; }
        public VehicleRestoreOperationKind Kind { get; }
        public int ExistingIndex { get; }

        public VehicleRestoreOperation(
            VehicleRestoreDecision decision,
            VehicleRestoreOperationKind kind,
            int existingIndex)
        {
            Decision = decision;
            Kind = kind;
            ExistingIndex = existingIndex;
        }
    }

    /// <summary>
    ///     Resolves plan decisions against cars that are already restored. A matching owned car becomes an update
    ///     instead of a second claim or spawn; traffic cars match by model and are consumed once each.
    /// </summary>
    public static class VehicleRestoreApplication
    {
        public static List<VehicleRestoreOperation> Resolve(
            VehicleRestorePlan plan,
            IReadOnlyList<VehicleRestoreRecord> existing,
            float homeToleranceMeters)
        {
            var operations = new List<VehicleRestoreOperation>();
            if (plan == null) return operations;

            var used = existing != null ? new bool[existing.Count] : Array.Empty<bool>();
            var tolerance = homeToleranceMeters > 0f ? homeToleranceMeters : 0f;
            var decisions = plan.Decisions;

            for (var i = 0; i < decisions.Count; i++)
            {
                var decision = decisions[i];
                if (decision.Action is VehicleRestoreAction.Dropped or VehicleRestoreAction.Unresolved)
                {
                    operations.Add(new VehicleRestoreOperation(decision, ToOperation(decision.Action), -1));
                    continue;
                }

                var existingIndex = FindExisting(decision.Entry, existing, used, tolerance);
                if (existingIndex >= 0)
                {
                    used[existingIndex] = true;
                    operations.Add(new VehicleRestoreOperation(
                        decision,
                        VehicleRestoreOperationKind.UpdateExisting,
                        existingIndex));
                    continue;
                }

                operations.Add(new VehicleRestoreOperation(decision, ToOperation(decision.Action), -1));
            }

            return operations;
        }

        private static int FindExisting(
            VehicleRestoreRecord entry,
            IReadOnlyList<VehicleRestoreRecord> existing,
            bool[] used,
            float tolerance)
        {
            if (entry == null || existing == null) return -1;

            for (var i = 0; i < existing.Count; i++)
            {
                if (used[i]) continue;
                if (Matches(entry, existing[i], tolerance)) return i;
            }

            return -1;
        }

        private static bool Matches(VehicleRestoreRecord entry, VehicleRestoreRecord candidate, float tolerance)
        {
            if (candidate == null) return false;
            if (!string.Equals(entry.Kind, candidate.Kind, StringComparison.Ordinal)) return false;

            if (entry.IsParked)
            {
                if (!string.Equals(entry.SourceName, candidate.SourceName, StringComparison.Ordinal)) return false;
                return MathF.Abs(entry.HomeX - candidate.HomeX) <= tolerance
                       && MathF.Abs(entry.HomeZ - candidate.HomeZ) <= tolerance;
            }

            if (!string.Equals(entry.Kind, VehicleRestoreKinds.Traffic, StringComparison.Ordinal)) return false;

            return !string.IsNullOrEmpty(entry.ModelKey)
                   && string.Equals(entry.ModelKey, candidate.ModelKey, StringComparison.Ordinal);
        }

        private static VehicleRestoreOperationKind ToOperation(VehicleRestoreAction action)
        {
            return action switch
            {
                VehicleRestoreAction.ClaimParked => VehicleRestoreOperationKind.ClaimParked,
                VehicleRestoreAction.SpawnFromModel => VehicleRestoreOperationKind.SpawnFromModel,
                VehicleRestoreAction.Dropped => VehicleRestoreOperationKind.Dropped,
                _ => VehicleRestoreOperationKind.Unresolved
            };
        }
    }
}
