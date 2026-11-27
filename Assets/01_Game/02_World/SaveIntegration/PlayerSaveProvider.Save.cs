using System.Collections.Generic;
using UnityEngine;
using UMA.CharacterSystem;
using Zombera.Characters;
using Zombera.Characters.Work;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Inventory;
using Zombera.UI.Menus.CharacterCreation;
using Zombera.Wanted.Host;

namespace Zombera.Systems
{
    public sealed partial class PlayerSaveProvider
    {
        private readonly SquadCaptureLedger _squadCaptureLedger = new();

        // ──────────────────────────────────────────────
        //  Save: squad + unit state capture
        // ──────────────────────────────────────────────

        private void CaptureSquadMembersFromRoster(GameSaveData saveData, Unit playerUnit)
        {
            if (SquadManager.Instance != null)
            {
                var roster = SquadManager.Instance.SquadMembers;
                for (var i = 0; i < roster.Count; i++)
                {
                    var member = roster[i];
                    if (member == null) continue;

                    var unit = member.Unit != null ? member.Unit : member.GetComponent<Unit>();
                    if (unit == null || unit == playerUnit) continue;

                    TryCaptureSquadMember(unit, saveData, true);
                }

                return;
            }

            var members = FindObjectsByType<SquadMember>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < members.Length; i++)
            {
                var member = members[i];
                if (member == null) continue;

                var unit = member.Unit != null ? member.Unit : member.GetComponent<Unit>();
                if (unit == null || unit == playerUnit) continue;

                TryCaptureSquadMember(unit, saveData, true);
            }
        }

        private void TryCaptureSquadMember(Unit unit, GameSaveData saveData, bool fromSquadRoster)
        {
            if (unit == null || unit.Health == null) return;
            if (PoliceOfficerTag.IsOfficer(unit)) return;
            if (!fromSquadRoster && unit.Role == UnitRole.Player) return;

            if (fromSquadRoster && unit.Role == UnitRole.Player)
                unit.SetRole(UnitRole.SquadMember);

            ResetSquadCaptureIfNewSave(saveData);

            var instanceKey = unit.GetHashCode();
            var unitId = unit.UnitId;
            var decision = _squadCaptureLedger.Decide(instanceKey, unitId);
            if (decision == SquadCaptureDecision.Skip) return;

            if (decision == SquadCaptureDecision.RegenerateThenCapture)
            {
                unit.RegenerateUnitId();
                unitId = unit.UnitId;
                Debug.LogWarning(
                    "[PlayerSaveProvider] Duplicate squad unitId detected on '" + unit.name +
                    "'. Assigned a new runtime id before capture.",
                    unit);
            }

            if (!string.IsNullOrWhiteSpace(unitId) && !_savedSquadUnitIds.Add(unitId)) return;
            _squadCaptureLedger.Commit(instanceKey, unitId);

            var squadData = new SquadMemberSaveData { unitId = unitId };
            CaptureUnitState(unit, squadData);
            saveData.squad.Add(squadData);
        }

        private void ResetSquadCaptureIfNewSave(GameSaveData saveData)
        {
            // OnSave clears the id set and the squad list before the sweep, so the first capture of a
            // save starts a fresh ledger. Once one row exists neither guard can fire again this save.
            if (saveData.squad.Count == 0 && _savedSquadUnitIds.Count == 0)
            {
                _squadCaptureLedger.Reset();
            }
        }

        private static Vector3 CaptureSafeUnitPosition(Unit unit)
        {
            var world = GameManager.Instance?.ActiveWorldManager;
            return world != null && (world.TryGetTrainSafeSavePosition(unit, out var stop) ||
                world.TryGetBusSafeSavePosition(unit, out stop) ||
                world.TryGetFerrySafeSavePosition(unit, out stop))
                ? stop
                : unit.transform.position;
        }
        private void CaptureUnitState(Unit unit, PlayerSaveData data)
        {
            data.position = CaptureSafeUnitPosition(unit);
            data.rotation = unit.transform.rotation;
            data.health = unit.Health.CurrentHealth;

            if (unit.Stats != null) data.stats = BuildUnitStatsSaveData(unit.Stats);
            CaptureBodyState(unit, data);

            AppearanceProfileService.TryCaptureProfile(unit.gameObject, out var profile);
            if (unit.TryGetComponent(out EquipmentSystem equipmentSystem)) equipmentSystem.WriteUnderlyingWardrobe(profile.wardrobeSelection);
            data.appearanceProfileJson = CharacterAppearanceProfile.Serialize(profile);

            // Equipment
            if (equipmentSystem != null)
            {
                data.equipment.Clear();
                foreach (var binding in equipmentSystem.EquippedItems)
                {
                    if (binding.item == null) continue;
                    data.equipment.Add(new EquipmentSaveData
                    {
                        slot = (int)binding.slot,
                        itemId = binding.item.itemId,
                        itemInstanceId = string.Empty
                    });
                }
            }

            // Weapon Runtime
            if (unit.TryGetComponent(out WeaponSystem weaponSystem))
            {
                data.weaponRuntime = new WeaponRuntimeSaveData
                {
                    equippedWeaponId = weaponSystem.EquippedWeapon != null ? weaponSystem.EquippedWeapon.weaponId : string.Empty,
                    currentAmmo = weaponSystem.CurrentAmmo
                };
                weaponSystem.WriteReserveRounds(data.weaponRuntime.reserves);
            }
        }

        private void CaptureUnitState(Unit unit, SquadMemberSaveData data)
        {
            data.position = CaptureSafeUnitPosition(unit);
            data.rotation = unit.transform.rotation;
            data.squadRole = (int)unit.Role;
            data.health = unit.Health.CurrentHealth;

            if (unit.Stats != null) data.stats = BuildUnitStatsSaveData(unit.Stats);
            CaptureBodyState(unit, data);

            var hasSurvivorController = unit.TryGetComponent(out SurvivorController survivor);
            data.bodyKind = SquadBodyKind.Resolve(
                hasSurvivorController,
                unit.GetComponentInChildren<DynamicCharacterAvatar>(true) != null);

            if (data.bodyKind == SquadBodyKind.Survivor)
                CaptureSurvivorBodyState(unit, survivor, data);
            else
                CaptureUmaAppearance(unit, data);

            CaptureEquipmentState(unit, data);
            CaptureWeaponRuntimeState(unit, data);
            Zombera.Social.NpcMemberSaveBridge.Capture(unit, data);
        }

        private static void CaptureUmaAppearance(Unit unit, SquadMemberSaveData data)
        {
            AppearanceProfileService.TryCaptureProfile(unit.gameObject, out var profile);
            if (unit.TryGetComponent(out EquipmentSystem equipmentSystem))
                equipmentSystem.WriteUnderlyingWardrobe(profile.wardrobeSelection);
            data.appearanceProfileJson = CharacterAppearanceProfile.Serialize(profile);
        }

        private static void CaptureSurvivorBodyState(Unit unit, SurvivorController survivor,
            SquadMemberSaveData data)
        {
            // A survivor body has no UMA profile: writing one would make load try to apply it and log the
            // "No DynamicCharacterAvatar found" line this feature exists to remove.
            data.appearanceProfileJson = string.Empty;
            data.survivorMorale = survivor != null ? survivor.Morale : -1;
            data.survivorTraits = survivor?.Traits != null
                ? new List<string>(survivor.Traits)
                : new List<string>();

            NpcAppearanceVariantSpawner.TryCaptureSurvivorLook(unit.gameObject, out var lookJson);
            data.survivorLookJson = lookJson ?? string.Empty;
        }

        private void CaptureEquipmentState(Unit unit, SquadMemberSaveData data)
        {
            if (!unit.TryGetComponent(out EquipmentSystem equipmentSystem)) return;

            data.equipment.Clear();
            foreach (var binding in equipmentSystem.EquippedItems)
            {
                if (binding.item == null) continue;
                data.equipment.Add(new EquipmentSaveData
                {
                    slot = (int)binding.slot,
                    itemId = binding.item.itemId
                });
            }
        }

        private static void CaptureWeaponRuntimeState(Unit unit, SquadMemberSaveData data)
        {
            if (!unit.TryGetComponent(out WeaponSystem weaponSystem)) return;

            data.weaponRuntime = new WeaponRuntimeSaveData
            {
                equippedWeaponId = weaponSystem.EquippedWeapon != null ? weaponSystem.EquippedWeapon.weaponId : string.Empty,
                currentAmmo = weaponSystem.CurrentAmmo
            };
            weaponSystem.WriteReserveRounds(data.weaponRuntime.reserves);
        }

        private static void CaptureFormationState(GameSaveData saveData)
        {
            if (saveData == null) return;

            var formationController = ResolveFormationController();
            saveData.player.formation = formationController != null
                ? formationController.CaptureSaveData()
                : new FormationSaveData();
        }

        private static void RestoreFormationState(GameSaveData saveData)
        {
            if (saveData?.player?.formation is not { hasData: true }) return;

            var formationController = ResolveFormationController();
            formationController?.ApplySaveData(saveData.player.formation);
        }

        private static FormationController ResolveFormationController()
        {
            return SquadManager.ResolveRuntimeFormationController();
        }
    }
}
