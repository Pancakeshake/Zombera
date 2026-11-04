// C6 live actions: item salvage, repair target selection/bill posting, and trap deployment from the bag.
// All three go through the same bag-first store set the craft bills use; nothing here invents item state.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Crafting;

namespace Zombera.Inventory.Crafting
{
    public partial class CraftingService
    {
        private readonly SalvageYield[] _salvageBuffer = new SalvageYield[CraftingTabPresenter.SalvageLineLimit];
        private readonly List<string> _salvageTags = new List<string>(4);

        /// <summary>First bag/nearby instance of <paramref name="defId"/>, or 0. UI picks the item to salvage.</summary>
        public long FindSalvageInstance(string defId, IUnit unit, IInventoryHolder inventory)
        {
            var items = StoresFor(unit, inventory) as IItemInstances;
            ItemInstanceState state;
            return items != null && items.TryFindInstance(defId, out state) ? state.InstanceId : 0L;
        }

        /// <summary>
        ///     Destroys the chosen instance and adds the rolled yield through the stores. XP is 50% of the
        ///     equivalent craft XP and is awarded to the acting unit's Crafting stat.
        /// </summary>
        public bool TrySalvageItem(
            long instanceId,
            IUnit unit,
            IInventoryHolder inventory,
            out SalvageOutcome outcome)
        {
            outcome = default;
            if (_world == null || instanceId <= 0L)
            {
                return false;
            }

            var stores = StoresFor(unit, inventory);
            var items = stores as IItemInstances;
            ItemInstanceState target;
            if (items == null || !items.TryGetInstance(instanceId, out target))
            {
                return false;
            }

            _salvageTags.Clear();
            if (InventoryRuntime.TryGetDefinition(target.DefId, out var definition) && definition.tags != null)
            {
                for (var i = 0; i < definition.tags.Length; i++)
                {
                    _salvageTags.Add(definition.tags[i]);
                }
            }

            var level = LevelOf(unit, CraftBoardHandler.CraftingSkillKey);
            var cap = new Func<string, int>(yieldDefId => SalvageCapFor(target.DefId, yieldDefId));
            if (!SalvageExecutor.TryExecute(
                    items, stores, Salvage, instanceId, _salvageTags, null, level, _random,
                    cap, _salvageBuffer, out outcome))
            {
                return false;
            }

            outcome.Xp = CraftingSalvage.XpForSalvage(_catalog, target.DefId, level);
            if (outcome.Xp > 0f && unit != null && unit.Stats != null)
            {
                unit.Stats.RecordStatExperience(UnitStatKey.Crafting, outcome.Xp);
            }

            return true;
        }

        /// <summary>First bag item carrying one of the repair row's target tags, or 0 when none.</summary>
        public long FindRepairTarget(RecipeDef recipe, IUnit unit, IInventoryHolder inventory)
        {
            if (recipe == null || !recipe.IsRepair || recipe.RepairOf == null)
            {
                return 0L;
            }

            var items = StoresFor(unit, inventory) as IItemInstances;
            if (items == null)
            {
                return 0L;
            }

            for (var i = 0; i < recipe.RepairOf.Count; i++)
            {
                ItemInstanceState state;
                if (items.TryFindInstanceWithTag(recipe.RepairOf[i], out state))
                {
                    return state.InstanceId;
                }
            }

            return 0L;
        }

        public bool CanRepairNow(RecipeDef recipe, IUnit unit, IInventoryHolder inventory)
        {
            return recipe != null && recipe.IsRepair && _world != null &&
                   IsKnown(recipe.Id) && FindRepairTarget(recipe, unit, inventory) > 0L &&
                   CanCraftNow(recipe, unit, inventory);
        }

        /// <summary>Posts one Count bill that repairs <paramref name="targetInstanceId"/> in place.</summary>
        public CraftBill QueueRepair(
            RecipeDef recipe,
            long targetInstanceId,
            IUnit unit,
            IInventoryHolder inventory,
            string requestedStationId = null)
        {
            if (recipe == null || !recipe.IsRepair || _world == null)
            {
                return null;
            }

            var target = targetInstanceId > 0L
                ? targetInstanceId
                : FindRepairTarget(recipe, unit, inventory);
            if (target <= 0L || !IsKnown(recipe.Id))
            {
                return null;
            }

            var stationId = "";
            if (RequiresStation(recipe))
            {
                StationInfo station;
                if (!TryResolveStation(recipe, unit, inventory, requestedStationId, out station))
                {
                    return null;
                }

                stationId = station.StationId;
            }

            var position = PositionOf(unit, inventory);
            return _world.Bills.AddBill(
                recipe.Id,
                stationId,
                CraftBillMode.Count,
                1,
                new System.Numerics.Vector3(position.x, 0f, position.z),
                target);
        }

        /// <summary>Consumes one trap item and deploys it as a world object (no prefab).</summary>
        public bool TryDeployTrap(
            string defId,
            IUnit unit,
            IInventoryHolder inventory,
            Vector3 position,
            float yaw)
        {
            if (_world == null || _traps == null || !TrapCatalog.IsTrap(defId) ||
                !WorldSessionGate.IsAllowed)
            {
                return false;
            }

            var stores = StoresFor(unit, inventory);
            var items = stores as IItemInstances;
            ItemInstanceState instance;
            if (items == null || !items.TryFindInstance(defId, out instance))
            {
                return false;
            }

            if (!items.TryTakeInstance(instance.InstanceId, 1, out instance))
            {
                return false;
            }

            if (_traps.SpawnNew(defId, position, yaw))
            {
                return true;
            }

            // The world gate refused the spawn: put the trap item back.
            if (stores != null)
            {
                stores.TryAdd(defId, 1, instance.QualityTier);
            }

            return false;
        }

        /// <summary>
        ///     Runtime cap for one yield line: the source recipe's direct line, else a tag line that the
        ///     yielded item carries. Unknown or non-direct lines are uncapped (0), matching SalvageRules.
        /// </summary>
        private int SalvageCapFor(string salvageDefId, string yieldDefId)
        {
            var recipe = CraftingSalvage.FindCraftRecipe(_catalog, salvageDefId);
            if (recipe == null)
            {
                return 0;
            }

            var cap = CraftingSalvage.DirectInputCap(recipe, yieldDefId);
            if (cap > 0 || recipe.Inputs == null ||
                !InventoryRuntime.TryGetDefinition(yieldDefId, out var yieldDef))
            {
                return cap;
            }

            for (var i = 0; i < recipe.Inputs.Count; i++)
            {
                var line = recipe.Inputs[i];
                if (line.UsesTag && line.Qty > cap && HasTag(yieldDef, line.Tag))
                {
                    cap = line.Qty;
                }
            }

            return cap;
        }

        private static bool HasTag(ItemDefinition definition, string tag)
        {
            var tags = definition != null ? definition.tags : null;
            if (tags == null)
            {
                return false;
            }

            for (var i = 0; i < tags.Length; i++)
            {
                if (string.Equals(tags[i], tag, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
