// C6 tab actions: Salvage runs on the chosen bag instance, Repair posts a bill with the chosen target.
// Kept in a partial so the C5 controller stays under the line limit.
using System;
using UnityEngine;
using Zombera.Characters;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class CraftingTabController
    {
        private bool CanExecuteSubMode(CraftingService service)
        {
            if (service == null || _currentUnit == null || _currentInventory == null)
            {
                return false;
            }

            switch (_subMode)
            {
                case CraftingSubMode.Repair:
                    return _selectedRecipe != null &&
                           service.CanRepairNow(_selectedRecipe, _currentUnit, _currentInventory);
                case CraftingSubMode.Salvage:
                    return FindSelectedSalvageInstance(service) > 0L;
                default:
                    return false;
            }
        }

        private void QueueRepairSelected()
        {
            var service = CraftingService.Instance;
            if (service == null || _selectedRecipe == null || !_selectedRecipe.IsRepair)
            {
                return;
            }

            var target = service.FindRepairTarget(_selectedRecipe, _currentUnit, _currentInventory);
            if (target <= 0L)
            {
                return;
            }

            if (service.QueueRepair(
                    _selectedRecipe, target, _currentUnit, _currentInventory, _selectedStationId) != null)
            {
                _lastBillSignature = int.MinValue;
                UpdateDetailsDisplay();
            }
        }

        private void SalvageSelected()
        {
            var service = CraftingService.Instance;
            if (service == null)
            {
                return;
            }

            var instanceId = FindSelectedSalvageInstance(service);
            if (instanceId <= 0L)
            {
                return;
            }

            SalvageOutcome outcome;
            if (service.TrySalvageItem(instanceId, _currentUnit, _currentInventory, out outcome))
            {
                _lastBillSignature = int.MinValue;
                UpdateDetailsDisplay();
            }
        }

        private long FindSelectedSalvageInstance(CraftingService service)
        {
            if (!string.IsNullOrEmpty(_selectedSalvageDefId))
            {
                return service.FindSalvageInstance(_selectedSalvageDefId, _currentUnit, _currentInventory);
            }

            var presenter = EnsurePresenter();
            if (presenter == null)
            {
                return 0L;
            }

            presenter.BuildSalvageRows(_salvageRows);
            for (var i = 0; i < _salvageRows.Count; i++)
            {
                var instanceId = service.FindSalvageInstance(
                    _salvageRows[i].DefId, _currentUnit, _currentInventory);
                if (instanceId > 0L)
                {
                    _selectedSalvageDefId = _salvageRows[i].DefId;
                    return instanceId;
                }
            }

            return 0L;
        }
    }
}
