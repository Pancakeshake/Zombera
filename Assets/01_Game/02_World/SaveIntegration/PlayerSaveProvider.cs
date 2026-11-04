using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Inventory;
using Zombera.Wanted.Host;

namespace Zombera.Systems
{
    public sealed partial class PlayerSaveProvider : MonoBehaviour, ISaveProvider
    {
        [SerializeField] private UnitManager unitManager;
        [SerializeField] private ItemSaveRegistry itemSaveRegistry;

        public int Priority => 100; // Load after world but before zombies/loot

        private readonly List<Unit> _unitBuffer = new();
        private readonly HashSet<string> _savedSquadUnitIds = new();
        private readonly List<SquadMemberSaveData> _pendingSquadOverflow = new();
        private CoreEventBus _sessionStateBus;

        public void OnSave(GameSaveData saveData)
        {
            if (unitManager == null)
                unitManager = FindFirstObjectByType<UnitManager>();

            if (unitManager == null) return;

            unitManager.RefreshRegistry();
            unitManager.EnsureUniqueUnitIdsForActiveUnits();
            SquadManager.Instance?.RefreshSquadRoster();

            saveData.squad ??= new List<SquadMemberSaveData>();
            saveData.squad.Clear();
            _savedSquadUnitIds.Clear();

            Unit playerUnit = null;
            var units = unitManager.GetAllActiveUnits(_unitBuffer);

            for (var i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                if (unit == null || unit.Health == null) continue;

                switch (unit.Role)
                {
                    case UnitRole.Player:
                        playerUnit = unit;
                        CaptureUnitState(unit, saveData.player);
                        if (unit.Inventory != null) saveData.inventory = BuildInventorySaveData(unit.Inventory);
                        break;
                    case UnitRole.SquadMember or UnitRole.Survivor when
                        SquadEnlistmentPolicy.ShouldCaptureOnSave(
                            UnitSquadEnlistment.ToEnlistmentRole(unit.Role),
                            PoliceOfficerTag.IsOfficer(unit)):
                        TryCaptureSquadMember(unit, saveData, false);
                        break;
                }
            }

            CaptureSquadMembersFromRoster(saveData, playerUnit);
            MergePendingSquadOverflowForSave(saveData);
            CaptureFormationState(saveData);
            CaptureRationPolicy(saveData);

            Debug.Log($"[PlayerSaveProvider] Saved player and {saveData.squad.Count} squad member(s).");
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (unitManager == null)
                unitManager = FindFirstObjectByType<UnitManager>();

            if (itemSaveRegistry == null)
            {
                var registries = Resources.FindObjectsOfTypeAll<ItemSaveRegistry>();
                if (registries.Length > 0) itemSaveRegistry = registries[0];
            }

            RestoreRationPolicy(saveData);
            RestorePlayerState(saveData);
            RestoreSquadState(saveData);
            RestoreFormationState(saveData);
        }

        private void MergePendingSquadOverflowForSave(GameSaveData saveData)
        {
            if (saveData == null || _pendingSquadOverflow.Count == 0) return;

            saveData.squad = SquadOverflowRows.MergeForSave(
                saveData.squad,
                _pendingSquadOverflow,
                static row => row != null ? row.unitId : null);

            Debug.Log($"[PlayerSaveProvider] Wrote {_pendingSquadOverflow.Count} pending squad overflow row(s) back into the save.");
        }

        private void OnEnable()
        {
            TrySubscribeSessionStateEvents();
        }

        private void Start()
        {
            // The provider is auto-added during SaveManager.Initialize; retry once in case the bus appeared after
            // OnEnable. The initial boot has no pending rows, so this only matters for later sessions.
            TrySubscribeSessionStateEvents();
        }

        private void OnDisable()
        {
            if (_sessionStateBus == null) return;

            _sessionStateBus.Unsubscribe<GameStateChangedEvent>(HandleGameStateChanged);
            _sessionStateBus = null;
        }

        private void TrySubscribeSessionStateEvents()
        {
            if (_sessionStateBus != null) return;

            _sessionStateBus = CoreEventBus.Instance;
            _sessionStateBus?.Subscribe<GameStateChangedEvent>(HandleGameStateChanged);
        }

        private void HandleGameStateChanged(GameStateChangedEvent gameEvent)
        {
            // GameManager.StartNewGame (GameManager.Lifecycle.cs:307-343) is the first state change of a fresh
            // session, and GameManager.LoadGame uses the same LoadingWorld transition. Pending rows belong to the
            // session that produced them, so both paths clear them here; a load then replaces them in OnLoad.
            if (gameEvent.NewState != GameState.LoadingWorld) return;

            ClearPendingSquadOverflowForNewSession();
        }

        private void ClearPendingSquadOverflowForNewSession()
        {
            if (_pendingSquadOverflow.Count == 0) return;

            Debug.Log($"[PlayerSaveProvider] Cleared {_pendingSquadOverflow.Count} pending squad overflow row(s) for the new session.");
            _pendingSquadOverflow.Clear();
        }

        private static bool IsRestoringFromSaveSession()
        {
            return GameManager.Instance != null && GameManager.Instance.IsLoadingSession;
        }

        private ItemDefinition GetItemDefinitionById(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return null;
            if (itemSaveRegistry != null) return itemSaveRegistry.GetItem(itemId);

            var allItems = Resources.FindObjectsOfTypeAll<ItemDefinition>();
            return allItems.FirstOrDefault(i => i.itemId == itemId);
        }

    }
}