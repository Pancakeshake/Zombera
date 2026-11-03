// Scope: the restore-id half of load — saved row ids, claim units, duplicate-id eviction and target lookup.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Systems
{
    public sealed partial class PlayerSaveProvider
    {
        private static List<string> BuildSavedRowIds(IReadOnlyList<SquadMemberSaveData> savedRows)
        {
            var savedUnitIds = new List<string>(savedRows != null ? savedRows.Count : 0);
            if (savedRows == null) return savedUnitIds;

            for (var i = 0; i < savedRows.Count; i++)
                savedUnitIds.Add(savedRows[i] != null ? savedRows[i].unitId : null);

            return savedUnitIds;
        }

        private static List<SquadRestoreIdUnit<Unit>> BuildRestoreIdUnits(
            IReadOnlyList<Unit> units,
            IReadOnlyDictionary<Unit, string> assignedIds)
        {
            var claims = new List<SquadRestoreIdUnit<Unit>>(units != null ? units.Count : 0);
            if (units == null) return claims;

            for (var i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                if (unit == null) continue;

                var currentUnitId = assignedIds != null && assignedIds.TryGetValue(unit, out var assignedId)
                    ? assignedId
                    : unit.UnitId;

                claims.Add(new SquadRestoreIdUnit<Unit>(unit, currentUnitId, unit.Role == UnitRole.Player));
            }

            return claims;
        }

        private void EvictRestoreIdClaimants(
            IReadOnlyList<SquadRestoreIdDecision<Unit>> decisions,
            List<Unit> candidates)
        {
            for (var i = 0; i < decisions.Count; i++)
            {
                var evictedKeys = decisions[i].EvictedKeys;
                for (var j = 0; j < evictedKeys.Count; j++)
                {
                    var unit = FindAvailableUnitByKey(candidates, evictedKeys[j]);
                    if (unit == null) continue;

                    var oldUnitId = unit.UnitId;
                    unit.AssignUnitIdForRestore(Guid.NewGuid().ToString("N"));
                    Debug.LogWarning(
                        $"[PlayerSaveProvider] Restore evicted duplicate unitId '{oldUnitId}' from '{unit.name}'; " +
                        "assigned a fresh id.");
                }
            }
        }

        private static Unit FindRestoreTarget(
            List<Unit> availableUnits,
            in SquadRestoreIdDecision<Unit> decision,
            string savedUnitId)
        {
            if (decision.HasTarget)
            {
                var preassigned = FindAvailableUnitByKey(availableUnits, decision.TargetKey);
                if (preassigned != null) return preassigned;
            }

            return FindAvailableUnitById(availableUnits, savedUnitId);
        }

        private static Unit FindAvailableUnitByKey(List<Unit> availableUnits, Unit key)
        {
            if (key == null) return null;

            for (var i = 0; i < availableUnits.Count; i++)
            {
                var unit = availableUnits[i];
                if (ReferenceEquals(unit, key)) return unit;
            }

            return null;
        }
    }
}
