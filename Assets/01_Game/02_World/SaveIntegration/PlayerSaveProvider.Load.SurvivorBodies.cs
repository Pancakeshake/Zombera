// Scope: the survivor-body half of squad restore - spawn the saved body, make it a squad member and hand
// its unit to the id-claim pass as a preassigned target. Load.cs keeps only call sites.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Factions;
using Zombera.World.Regions;

namespace Zombera.Systems
{
    public sealed partial class PlayerSaveProvider
    {
        private bool _warnedMissingSurvivorPrefab;

        /// <summary>
        ///     Resolves the survivor prefab only when at least one restored row needs it, so a save with no
        ///     survivor rows never logs the missing-prefab warning.
        /// </summary>
        private SurvivorController ResolveSurvivorPrefabForRestore(IReadOnlyList<SquadMemberSaveData> restoreRows)
        {
            if (restoreRows == null) return null;

            for (var i = 0; i < restoreRows.Count; i++)
            {
                var row = restoreRows[i];
                if (row != null && row.bodyKind == SquadBodyKind.Survivor)
                    return ResolveSurvivorPrefab();
            }

            return null;
        }

        /// <summary>
        ///     Splits restored rows into those a spawned survivor body can take and those the UMA roster
        ///     bootstrap must still provide.
        /// </summary>
        private static void SplitRestoreRowsForBodySpawns(
            IReadOnlyList<SquadMemberSaveData> restoreRows,
            SurvivorController survivorPrefab,
            List<SquadMemberSaveData> umaRows,
            List<SquadMemberSaveData> survivorRows)
        {
            for (var i = 0; i < restoreRows.Count; i++)
            {
                var row = restoreRows[i];
                var canSpawnSurvivor = survivorPrefab != null
                                       && row != null
                                       && row.bodyKind == SquadBodyKind.Survivor
                                       && !string.IsNullOrWhiteSpace(row.unitId);

                if (canSpawnSurvivor)
                    survivorRows.Add(row);
                else
                    umaRows.Add(row);
            }
        }

        /// <summary>
        ///     Spawns a body for every survivor row and returns it keyed by the saved unit id. A row whose
        ///     spawn fails is handed back to the normal path.
        /// </summary>
        private Dictionary<string, Unit> SpawnSurvivorBodiesForRestore(
            IReadOnlyList<SquadMemberSaveData> survivorRows,
            SurvivorController survivorPrefab,
            List<SquadMemberSaveData> umaRows)
        {
            var targets = new Dictionary<string, Unit>();
            if (survivorRows == null || survivorPrefab == null) return targets;

            for (var i = 0; i < survivorRows.Count; i++)
            {
                var row = survivorRows[i];
                var unit = SpawnSurvivorBody(survivorPrefab, row);
                if (unit == null)
                {
                    umaRows?.Add(row);
                    continue;
                }

                targets[row.unitId] = unit;
            }

            return targets;
        }

        private SurvivorController ResolveSurvivorPrefab()
        {
            var prefab = RegionRuntimeCatalog.Load()?.SurvivorPrefab;
            if (prefab != null) return prefab;

            if (!_warnedMissingSurvivorPrefab)
            {
                _warnedMissingSurvivorPrefab = true;
                Debug.LogWarning(
                    "[PlayerSaveProvider] RegionRuntimeCatalog has no SurvivorPrefab; " +
                    "survivor-body rows fall back to the normal squad restore path.");
            }

            return null;
        }

        private Unit SpawnSurvivorBody(SurvivorController prefab, SquadMemberSaveData row)
        {
            var rotation = HasValidRotation(row.rotation) ? row.rotation : Quaternion.identity;
            var survivor = Object.Instantiate(prefab);
            if (survivor == null) return null;

            // Follow SurvivorSpawner's activation order: hold the agent, place the body, then activate.
            survivor.gameObject.SetActive(false);
            var controller = survivor.GetComponent<UnitController>();
            if (controller != null) controller.HoldAgentBeforeActivation();

            survivor.transform.SetPositionAndRotation(row.position, rotation);
            survivor.gameObject.SetActive(true);
            if (controller != null) controller.ConfirmAgentHoldAfterActivation();

            var unit = survivor.GetComponent<Unit>();
            if (unit == null)
            {
                Object.Destroy(survivor.gameObject);
                return null;
            }

            // Register before re-asserting the saved id: RegisterUnit regenerates a duplicate id among active units.
            unitManager.RegisterUnit(unit);
            unit.AssignUnitIdForRestore(row.unitId);
            EnsureSurvivorLookSpawner(survivor.gameObject);

            var member = RecruitmentSystem.PrepareSquadMember(survivor);
            if (member == null)
            {
                Object.Destroy(survivor.gameObject);
                return null;
            }

            SetRecruitedFaction(survivor.gameObject);
            SquadManager.Instance?.RegisterMember(member);
            return unit;
        }

        /// <summary>The recruit path converts the survivor to the player colony; the restored body must match.</summary>
        private static void SetRecruitedFaction(GameObject body)
        {
            var faction = body.GetComponent<FactionMember>();
            if (faction != null) faction.SetFactionId(FactionIds.PlayerColony);
            else body.AddComponent<FactionMember>().SetFactionId(FactionIds.PlayerColony);
        }

        /// <summary>
        ///     A baked survivor prefab may carry no variant spawner; restore needs one to apply the saved look.
        ///     Adding it here is safe because the component only rolls on enable when authored to do so.
        /// </summary>
        private static void EnsureSurvivorLookSpawner(GameObject body)
        {
            if (body == null) return;
            if (body.GetComponentInChildren<NpcAppearanceVariantSpawner>(true) != null) return;

            body.AddComponent<NpcAppearanceVariantSpawner>();
        }
    }
}
