using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Inventory;
using Zombera.UI.Menus.CharacterCreation;
using Zombera.Wanted.Host;

namespace Zombera.Systems
{
    public sealed partial class PlayerSaveProvider
    {
        private bool _warnedMissingSquadManagerForOverflow;

        // ──────────────────────────────────────────────
        //  Load: player + squad state restoration
        // ──────────────────────────────────────────────

        private void RestorePlayerState(GameSaveData saveData)
        {
            if (unitManager == null) return;

            var playerUnit = unitManager.FindFirstUnitByRole(UnitRole.Player);
            if (playerUnit == null) return;

            ApplyUnitState(playerUnit, saveData.player);

            if (playerUnit.Inventory != null && saveData.inventory != null)
            {
                playerUnit.Inventory.ClearInventory();

                if (saveData.inventory.itemInstances != null && saveData.inventory.itemInstances.Count > 0)
                {
                    foreach (var instance in saveData.inventory.itemInstances)
                    {
                        var item = GetItemDefinitionById(instance.itemId);
                        if (item != null) playerUnit.Inventory.AddItem(item, instance.quantity);
                    }
                }
                else
                {
                    for (int i = 0; i < saveData.inventory.itemIds.Count; i++)
                    {
                        var item = GetItemDefinitionById(saveData.inventory.itemIds[i]);
                        if (item != null) playerUnit.Inventory.AddItem(item, saveData.inventory.quantities[i]);
                    }
                }
            }
        }

        private void RestoreSquadState(GameSaveData saveData)
        {
            if (unitManager == null || saveData?.squad == null) return;

            var restoreRows = SplitSquadRowsForRestore(saveData.squad);

            // Classify first so the UMA roster bootstrap is sized to the rows that will still use it. It has
            // to run BEFORE the survivor spawns: the spawner counts active SquadMember units, so spawning
            // survivors first would make it believe the UMA quota was already met.
            var umaRows = new List<SquadMemberSaveData>(restoreRows.Count);
            var survivorRows = new List<SquadMemberSaveData>();
            var survivorPrefab = ResolveSurvivorPrefabForRestore(restoreRows);
            SplitRestoreRowsForBodySpawns(restoreRows, survivorPrefab, umaRows, survivorRows);

            EnsureSquadRosterForLoad(umaRows.Count);
            var survivorTargets = SpawnSurvivorBodiesForRestore(survivorRows, survivorPrefab, umaRows);
            var preassignedTargets = PreassignSquadUnitIdsForRestore(umaRows, restoreRows, survivorTargets);

            var availableUnits = CollectRestoreCandidates();
            var unmatchedSaveData = new List<SquadMemberSaveData>();

            var matchedCount = RestoreSquadBySavedId(restoreRows, availableUnits, unmatchedSaveData, preassignedTargets);
            var fallbackCount = RestoreSquadByFallback(unmatchedSaveData, availableUnits, out var stillUnmatched);

            var finalUnmatchedCount = stillUnmatched.Count;
            Debug.Log($"[PlayerSaveProvider] Squad restore: {matchedCount} by ID, {fallbackCount} by role+proximity fallback. {finalUnmatchedCount} saved members were not restored.");

            if (finalUnmatchedCount > 0) LogUnmatchedSquadEntries(stillUnmatched);
        }

        private List<SquadMemberSaveData> SplitSquadRowsForRestore(IReadOnlyList<SquadMemberSaveData> savedRows)
        {
            var split = SquadOverflowRows.Split(savedRows, ResolveSquadRestoreLimit(savedRows.Count));

            // The overflow rows are the same objects; they are never spawned or restored, only written back on
            // the next save. Replacing the list here also drops a previous save's pending rows.
            _pendingSquadOverflow.Clear();
            _pendingSquadOverflow.AddRange(split.Overflow);
            LogSquadOverflowRows(split.Overflow);

            return split.Restore;
        }

        private int ResolveSquadRestoreLimit(int rowCount)
        {
            if (SquadManager.Instance == null)
            {
                // No cap is known without the manager, so restoring every row is safer than guessing one.
                if (!_warnedMissingSquadManagerForOverflow)
                {
                    _warnedMissingSquadManagerForOverflow = true;
                    Debug.LogWarning("[PlayerSaveProvider] SquadManager.Instance is missing at load; restoring every saved squad row without a cap.");
                }

                return rowCount;
            }

            return Mathf.Max(0, SquadManager.Instance.EffectiveSquadCap - 1);
        }

        private static void LogSquadOverflowRows(IReadOnlyList<SquadMemberSaveData> overflowRows)
        {
            if (overflowRows == null || overflowRows.Count == 0) return;

            for (var i = 0; i < overflowRows.Count; i++)
            {
                var data = overflowRows[i];
                if (data == null) continue;

                Debug.LogWarning($"[PlayerSaveProvider] Squad overflow row kept pending: unitId='{data.unitId}', squadRole={data.squadRole}, position={data.position}.");
            }

            Debug.Log($"[PlayerSaveProvider] Squad overflow: {overflowRows.Count} row(s) kept pending for the next save.");
        }

        private List<Unit> CollectRestoreCandidates(HashSet<Unit> excluded = null)
        {
            var candidates = new List<Unit>();
            var allUnits = unitManager.GetAllActiveUnits(_unitBuffer);

            for (var i = 0; i < allUnits.Count; i++)
            {
                var unit = allUnits[i];
                if (unit == null) continue;
                if (excluded != null && excluded.Contains(unit)) continue;
                if (PoliceOfficerTag.IsOfficer(unit)) continue;
                if (unit.Role is UnitRole.SquadMember or UnitRole.Survivor) candidates.Add(unit);
            }

            return candidates;
        }

        private int RestoreSquadBySavedId(
            IReadOnlyList<SquadMemberSaveData> savedSquad,
            List<Unit> availableUnits,
            List<SquadMemberSaveData> unmatchedSaveData,
            IReadOnlyDictionary<string, Unit> preassignedTargets)
        {
            var savedUnitIds = BuildSavedRowIds(savedSquad);
            var claims = BuildRestoreIdUnits(availableUnits, null);
            var decisions = SquadRestoreIdClaims<Unit>.Resolve(claims, savedUnitIds, preassignedTargets);
            var matchedCount = 0;

            for (var i = 0; i < savedSquad.Count; i++)
            {
                var memberData = savedSquad[i];
                if (memberData == null) continue;

                var unit = FindRestoreTarget(availableUnits, decisions[i], memberData.unitId);
                if (unit == null)
                {
                    unmatchedSaveData.Add(memberData);
                    continue;
                }

                ApplyUnitState(unit, memberData);
                AssignStableRestoreIdentity(unit, memberData.unitId);
                availableUnits.Remove(unit);
                matchedCount++;
            }

            return matchedCount;
        }

        private static Unit FindAvailableUnitById(List<Unit> availableUnits, string savedUnitId)
        {
            if (string.IsNullOrWhiteSpace(savedUnitId)) return null;

            for (var i = 0; i < availableUnits.Count; i++)
            {
                var unit = availableUnits[i];
                if (unit != null && unit.UnitId == savedUnitId) return unit;
            }

            return null;
        }

        private int RestoreSquadByFallback(
            List<SquadMemberSaveData> unmatchedSaveData,
            List<Unit> availableUnits,
            out List<SquadMemberSaveData> stillUnmatched)
        {
            stillUnmatched = new List<SquadMemberSaveData>(unmatchedSaveData);
            var fallbackCount = 0;

            foreach (var memberData in unmatchedSaveData)
            {
                // A row without an id cannot be enlisted as the restored unit; leave it unmatched rather
                // than consuming a candidate and applying state that is not attached to a squad member.
                if (memberData == null || string.IsNullOrWhiteSpace(memberData.unitId)) continue;

                var ordered = SquadRestoreCandidatePolicy.OrderEligible(availableUnits, BuildRestoreCandidate);
                if (ordered.Count == 0) break;

                var unit = SelectFallbackUnit(ordered, memberData.position);
                var isPopulationFallback = BuildRestoreCandidate(unit).Priority > 0;

                ApplyUnitState(unit, memberData);
                AssignStableRestoreIdentity(unit, memberData.unitId);
                availableUnits.Remove(unit);
                stillUnmatched.Remove(memberData);
                fallbackCount++;

                if (isPopulationFallback) LogPopulationSurvivorFallback(unit, memberData.unitId);
            }

            return fallbackCount;
        }

        private static Unit SelectFallbackUnit(List<Unit> orderedUnits, Vector3 savedPosition)
        {
            var bestUnit = orderedUnits[0];
            var bestPriority = BuildRestoreCandidate(bestUnit).Priority;
            var bestDistance = Vector3.Distance(bestUnit.transform.position, savedPosition);

            for (var i = 1; i < orderedUnits.Count; i++)
            {
                var candidate = orderedUnits[i];
                var candidateData = BuildRestoreCandidate(candidate);
                if (candidateData.Priority != bestPriority) break;

                var distance = Vector3.Distance(candidate.transform.position, savedPosition);
                if (distance < bestDistance)
                {
                    bestUnit = candidate;
                    bestDistance = distance;
                }
            }

            return bestUnit;
        }

        private static void LogUnmatchedSquadEntries(IReadOnlyList<SquadMemberSaveData> stillUnmatched)
        {
            for (var i = 0; i < stillUnmatched.Count; i++)
            {
                var data = stillUnmatched[i];
                Debug.LogWarning($"[PlayerSaveProvider] Unmatched squad save entry: unitId='{data.unitId}', role={(UnitRole)data.squadRole}, position={data.position}.");
            }
        }

        private static SquadRestoreCandidate BuildRestoreCandidate(Unit unit)
        {
            return new SquadRestoreCandidate(
                unit.name,
                UnitSquadEnlistment.ToEnlistmentRole(unit.Role),
                unit.Role == UnitRole.SquadMember,
                unit.GetComponent<SurvivorController>() != null,
                PoliceOfficerTag.IsOfficer(unit));
        }

        private static void LogPopulationSurvivorFallback(Unit unit, string savedUnitId)
        {
            Debug.LogWarning(
                $"[PlayerSaveProvider] No spawned squad member left for saved row '{savedUnitId}'; " +
                $"falling back to population survivor '{unit.name}'.");
        }

        private Dictionary<string, Unit> PreassignSquadUnitIdsForRestore(
            IReadOnlyList<SquadMemberSaveData> umaRows,
            IReadOnlyList<SquadMemberSaveData> allRestoreRows,
            IReadOnlyDictionary<string, Unit> survivorTargets)
        {
            // Seeded with the bodies spawned above, so their rows target them and the duplicate-id
            // eviction below protects them from any other holder.
            var preassignedTargets = survivorTargets != null
                ? new Dictionary<string, Unit>(survivorTargets)
                : new Dictionary<string, Unit>();
            if (unitManager == null || allRestoreRows == null || allRestoreRows.Count == 0)
                return preassignedTargets;

            var umaSavedUnitIds = BuildSavedRowIds(umaRows);
            var excludedTargets = survivorTargets != null
                ? new HashSet<Unit>(survivorTargets.Values)
                : null;
            var candidates = CollectRestoreCandidates(excludedTargets);
            var assignments = SquadRestoreCandidatePolicy.AssignSavedUnitIds(
                candidates,
                BuildRestoreCandidate,
                umaSavedUnitIds);

            var assignedIds = new Dictionary<Unit, string>();
            foreach (var assignment in assignments)
            {
                assignedIds[assignment.Item] = assignment.SavedUnitId;
                preassignedTargets[assignment.SavedUnitId] = assignment.Item;
            }

            // The eviction must cover every active unit, not only the restore candidates. CollectRestoreCandidates
            // holds _unitBuffer for this call, so the full list comes from a separate buffer.
            var activeUnits = unitManager.GetAllActiveUnits(new List<Unit>());
            var allSavedUnitIds = BuildSavedRowIds(allRestoreRows);
            var claims = BuildRestoreIdUnits(activeUnits, assignedIds);
            var decisions = SquadRestoreIdClaims<Unit>.Resolve(claims, allSavedUnitIds, preassignedTargets);
            EvictRestoreIdClaimants(decisions, activeUnits);

            // Re-assert after the eviction and set the member id, as the UMA path does for its assignments.
            if (survivorTargets != null)
            {
                foreach (var survivorTarget in survivorTargets)
                    AssignStableRestoreIdentity(survivorTarget.Value, survivorTarget.Key);
            }

            foreach (var assignment in assignments)
            {
                var isPopulationFallback = BuildRestoreCandidate(assignment.Item).Priority > 0;
                AssignStableRestoreIdentity(assignment.Item, assignment.SavedUnitId);

                if (isPopulationFallback)
                    LogPopulationSurvivorFallback(assignment.Item, assignment.SavedUnitId);
            }

            return preassignedTargets;
        }

        private void EnsureSquadRosterForLoad(int restoreCount)
        {
            if (restoreCount <= 0) return;

            var spawner = FindFirstObjectByType<PlayerSpawner>();
            if (spawner != null)
            {
                var ensured = spawner.EnsureLoadedSaveSquadMembers(restoreCount);
                Debug.Log($"[PlayerSaveProvider] Load restore requested squad roster bootstrap. RestoreMembers={restoreCount}, EnsuredMembers={ensured}.");
            }

            unitManager.RefreshRegistry();
            SquadManager.Instance?.RefreshSquadRoster();
        }

        private void ApplyUnitState(Unit unit, PlayerSaveData data)
        {
            ApplyTransformState(unit, data.position, data.rotation);
            if (unit.Stats != null) ApplyUnitStatsSaveData(unit.Stats, data.stats);
            if (unit.Health != null) unit.Health.SetHealth(data.health);
            RestoreBodyState(unit, data.body);

            var appearanceJson = data.appearanceProfileJson;
            var allowMenuAppearanceFallback = unit.Role == UnitRole.Player
                                              && CharacterSelectionState.HasSelection
                                              && !IsRestoringFromSaveSession();
            if (string.IsNullOrWhiteSpace(appearanceJson) && allowMenuAppearanceFallback)
                appearanceJson = CharacterSelectionState.SelectedAppearanceProfileJson;

            if (!string.IsNullOrWhiteSpace(appearanceJson))
            {
                var profile = CharacterAppearanceProfile.Deserialize(appearanceJson);
                AppearanceProfileService.TryApplyProfile(unit.gameObject, profile);
            }

            // Equipment
            if (unit.TryGetComponent(out EquipmentSystem equipmentSystem))
            {
                equipmentSystem.ClearAll();

                foreach (var eq in data.equipment)
                {
                    var item = GetItemDefinitionById(eq.itemId);
                    if (item != null) equipmentSystem.Equip((EquipmentSlot)eq.slot, item);
                }
            }

            ApplyWeaponRuntimeState(unit, data.weaponRuntime);
        }

        private void ApplyUnitState(Unit unit, SquadMemberSaveData data)
        {
            var resolvedRotation = HasValidRotation(data.rotation) ? data.rotation : unit.transform.rotation;
            ApplyTransformState(unit, data.position, resolvedRotation);
            if (unit.Stats != null) ApplyUnitStatsSaveData(unit.Stats, data.stats);
            if (unit.Health != null) unit.Health.SetHealth(data.health);
            RestoreBodyState(unit, data.body);

            ApplySquadAppearanceState(unit, data);
            ApplySquadEquipmentState(unit, data);
            ApplyWeaponRuntimeState(unit, data.weaponRuntime);
            Zombera.Social.NpcMemberSaveBridge.Apply(unit, data);
        }

        private static void ApplySquadAppearanceState(Unit unit, SquadMemberSaveData data)
        {
            if (data.bodyKind == SquadBodyKind.Survivor &&
                unit.TryGetComponent(out SurvivorController survivor))
            {
                NpcAppearanceVariantSpawner.TryApplySurvivorLook(unit.gameObject, data.survivorLookJson);
                survivor.RestoreState(data.survivorMorale, data.survivorTraits);
                if (!survivor.IsRecruited) survivor.MarkRecruited();
                return;
            }

            if (string.IsNullOrWhiteSpace(data.appearanceProfileJson)) return;

            var profile = CharacterAppearanceProfile.Deserialize(data.appearanceProfileJson);
            AppearanceProfileService.TryApplyProfile(unit.gameObject, profile);
        }

        private void ApplySquadEquipmentState(Unit unit, SquadMemberSaveData data)
        {
            if (!unit.TryGetComponent(out EquipmentSystem equipmentSystem)) return;

            equipmentSystem.ClearAll();

            foreach (var eq in data.equipment)
            {
                var item = GetItemDefinitionById(eq.itemId);
                if (item != null) equipmentSystem.Equip((EquipmentSlot)eq.slot, item);
            }
        }

        private static void ApplyWeaponRuntimeState(Unit unit, WeaponRuntimeSaveData weaponRuntime)
        {
            if (unit == null || weaponRuntime == null) return;
            if (!unit.TryGetComponent(out WeaponSystem weaponSystem)) return;

            if (!string.IsNullOrEmpty(weaponRuntime.equippedWeaponId) &&
                (weaponSystem.EquippedWeapon == null ||
                 weaponSystem.EquippedWeapon.weaponId != weaponRuntime.equippedWeaponId))
            {
                if (unit.TryGetComponent(out EquipmentSystem eqSys))
                {
                    var matchingWeapon = eqSys.EquippedItems
                        .Select(b => b.item?.equippedWeaponData)
                        .FirstOrDefault(w => w != null && w.weaponId == weaponRuntime.equippedWeaponId);

                    if (matchingWeapon != null) weaponSystem.EquipWeapon(matchingWeapon);
                }
            }

            weaponSystem.RestoreAmmo(weaponRuntime.currentAmmo);

            // Old saves have no `reserves` list: leave the starting reserves seeded on equip.
            if (weaponRuntime.reserves != null)
            {
                for (var i = 0; i < weaponRuntime.reserves.Count; i++)
                {
                    var entry = weaponRuntime.reserves[i];
                    if (entry != null) weaponSystem.SetReserveRounds(entry.weaponId, entry.rounds);
                }
            }
        }

        private static void ApplyTransformState(Unit unit, Vector3 position, Quaternion rotation)
        {
            if (unit == null) return;

            unit.transform.rotation = rotation;
            UnitNavUtils.PlaceUnitOnNavMesh(unit.gameObject, position, 4f, false);
        }

        private static void AssignStableRestoreIdentity(Unit unit, string savedUnitId)
        {
            if (unit == null || string.IsNullOrWhiteSpace(savedUnitId)) return;

            unit.AssignUnitIdForRestore(savedUnitId);

            // Enlist exactly the units that receive a saved id. The restore fallback is allowed to adopt
            // a population survivor, so this attaches the component even though the spawn sweep will not.
            var squadMember = UnitSquadEnlistment.EnsureSquadMemberForRestore(unit);
            squadMember?.AssignMemberIdForRestore(savedUnitId);
        }

        private static bool HasValidRotation(Quaternion rotation)
        {
            var magnitude = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
            return magnitude > 0.5f;
        }
    }
}
