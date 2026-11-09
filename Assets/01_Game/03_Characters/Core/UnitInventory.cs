#region

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Inventory;

#endregion

namespace Zombera.Characters
{
    /// <summary>
    ///     Unit-level inventory. This is now a thin adapter over the Unity-free
    ///     <see cref="ItemContainer" /> bag: the public <see cref="IInventoryHolder" /> API and the
    ///     serialized <c>weightLimit</c> field are preserved so existing callers keep working.
    /// </summary>
    public sealed class UnitInventory : MonoBehaviour, IInventoryHolder
    {
        // Kept for serialization compatibility. The live limit comes from CarryCapacity + Strength;
        // this value is only the fallback when a unit has no UnitStats component.
        [SerializeField] private float weightLimit = 35f;

        private readonly List<ItemStack> _items = new();

        private ItemContainer _bag;
        private UnitStats _stats;
        private EquipmentSystem _equipment;
        private int _projectedVersion = -1;
        private bool _missingDefinitionLogged;
        private float _devMinimumLimitKg;

        public IReadOnlyList<ItemStack> Items
        {
            get
            {
                EnsureBag();
                RefreshProjection();
                return _items;
            }
        }

        /// <summary>The core bag. Equipment and save code move instances through this store.</summary>
        public ItemContainer Bag
        {
            get
            {
                EnsureBag();
                return _bag;
            }
        }

        public IItemStore Store { get { return Bag; } }

        /// <summary>This unit's core equipment (null when the unit has no EquipmentSystem).</summary>
        public UnitEquipment Equipment
        {
            get
            {
                var equipmentSystem = ResolveEquipmentSystem();
                return equipmentSystem != null ? equipmentSystem.CoreEquipment : null;
            }
        }

        public bool IsEncumbered => CurrentWeight > WeightLimit;
        public float CarryRatio => WeightLimit > 0f ? CurrentWeight / WeightLimit : 0f;
        public float WeightLimit => ComputeTotalLimit();

        public float CurrentWeight
        {
            get
            {
                EnsureBag();
                return _bag.UsedWeightKg + EquippedWeightKg();
            }
        }

        private void Awake()
        {
            _stats = GetComponent<UnitStats>();
        }

        public bool AddItem(ItemDefinition itemDefinition, int quantity)
        {
            return TryAddItem(itemDefinition, quantity);
        }

        public bool RemoveItem(ItemDefinition itemDefinition, int quantity)
        {
            if (itemDefinition == null || quantity <= 0) return false;
            EnsureBag();

            if (!_bag.TryRemove(CanonicalItemId(itemDefinition.itemId), quantity, null)) return false;

            NotifyInventoryChanged();
            return true;
        }

        public void ClearInventory()
        {
            EnsureBag();
            _bag.RemoveAll(null);
            NotifyInventoryChanged();
        }

        public float GetWeight()
        {
            return CurrentWeight;
        }

        // ReSharper disable once MemberCanBePrivate.Global
        public bool TryAddItem(ItemDefinition itemDefinition, int quantity)
        {
            if (itemDefinition == null || quantity <= 0) return false;
            EnsureBag();

            if (!InventoryRuntime.TryGetDef(CanonicalItemId(itemDefinition.itemId), out var def)) return false;

            if (def.Stackable)
            {
                if (!_bag.TryAdd(def.Id, quantity)) return false;
                NotifyInventoryChanged();
                return true;
            }

            return TryAddNonStackable(def, quantity);
        }

        // ReSharper disable once UnusedMember.Global
        public bool HasItem(ItemDefinition itemDefinition)
        {
            if (itemDefinition == null) return false;
            EnsureBag();
            return _bag.Count(CanonicalItemId(itemDefinition.itemId)) > 0;
        }

        public int GetQuantity(ItemDefinition itemDefinition)
        {
            if (itemDefinition == null) return 0;
            EnsureBag();
            return _bag.Count(CanonicalItemId(itemDefinition.itemId));
        }

        public void SetWeightLimit(float value)
        {
            // Fallback-only field: kept so existing character-creation callers compile and save data
            // stays compatible. Strength-derived capacity wins whenever UnitStats is present.
            weightLimit = Mathf.Max(1f, value);
            NotifyInventoryChanged();
        }

        /// <summary>Dev spawn only: raises the total limit above Strength capacity for this session. Never lowers it.</summary>
        public void SetDevMinimumLimit(float kg)
        {
            _devMinimumLimitKg = Mathf.Max(_devMinimumLimitKg, kg);
            NotifyInventoryChanged();
        }

        // ReSharper disable once UnusedMember.Global
        public bool IsHeavyCarry(float threshold01)
        {
            return Mathf.Clamp01(CarryRatio) >= Mathf.Clamp01(threshold01);
        }

        /// <summary>
        ///     Consumes one of <paramref name="itemDefinition" /> from this inventory,
        ///     applying its heal amount and awarding Constitution XP via <paramref name="stats" />.
        ///     Returns false if the item is not in inventory.
        /// </summary>
        // ReSharper disable once UnusedMember.Global
        public bool ConsumeItem(ItemDefinition itemDefinition, UnitHealth health, UnitStats stats)
        {
            if (itemDefinition == null) return false;

            if (!RemoveItem(itemDefinition, 1)) return false;

            if (health != null && itemDefinition.healAmount > 0f) health.Heal(itemDefinition.healAmount, stats);

            if (stats == null) return true;

            // ReSharper disable once SwitchStatementMissingSomeEnumCasesNoDefault
            switch (itemDefinition.itemType)
            {
                case ItemType.Food:
                    stats.RecordMealConsumed(itemDefinition.mealQuality);
                    break;
                case ItemType.Vitamin:
                    stats.RecordVitaminConsumed();
                    break;
            }

            return true;
        }

        /// <summary>
        ///     Raised whenever <see cref="CurrentWeight" /> changes (items added or removed, or an
        ///     equip/unequip moving an instance in or out of the bag).
        /// </summary>
        public event Action OnInventoryChanged;

        /// <summary>
        ///     Called by the equipment bridge and by save restore after they mutate the bag directly.
        ///     Idempotent: it only raises the event; callers never need to know the previous weight.
        /// </summary>
        public void NotifyInventoryChanged()
        {
            OnInventoryChanged?.Invoke();
        }

        /// <summary>Refreshes the legacy equipment bindings after a core restore changed the slots.</summary>
        public void SyncEquipmentFromCore()
        {
            var equipmentSystem = ResolveEquipmentSystem();
            if (equipmentSystem != null) equipmentSystem.RebuildFromCoreEquipment();
        }

        private bool TryAddNonStackable(ItemDef def, int quantity)
        {
            var added = 0;
            while (added < quantity)
            {
                if (!_bag.TryAdd(def.Id, 1)) break;
                added++;
            }

            if (added == quantity)
            {
                NotifyInventoryChanged();
                return true;
            }

            if (added > 0) _bag.TryRemove(def.Id, added, null);
            return false;
        }

        private static string CanonicalItemId(string itemId)
        {
            return GarmentPairRules.CanonicalId(itemId, id => InventoryRuntime.TryGetDefinition(id, out _));
        }

        private void EnsureBag()
        {
            if (_bag != null) return;

            _bag = new ItemContainer(
                "unit:" + GetInstanceID(),
                ResolveOwner(),
                new WeightCapacity(ComputeBagCapacityKg),
                InventoryRuntime.Ids,
                InventoryRuntime.Catalog);
            _projectedVersion = -1;
        }

        private ItemOwner ResolveOwner()
        {
            var unit = GetComponent<Unit>();
            return unit != null && unit.Role == UnitRole.Player ? ItemOwner.Player : ItemOwner.None;
        }

        private float ComputeBagCapacityKg()
        {
            return Mathf.Max(0f, ComputeTotalLimit() - EquippedWeightKg());
        }

        private float ComputeTotalLimit()
        {
            if (_stats == null) _stats = GetComponent<UnitStats>();
            if (_stats == null) return Mathf.Max(Mathf.Max(1f, weightLimit), _devMinimumLimitKg);

            var context = new CarryContext(
                _stats.Strength,
                ResolveEquipmentSystem() != null ? ResolveEquipmentSystem().CarryBonusKg : 0f,
                CurrentWeight);
            // The body multiplier is applied to the unit's limit, not to CarryCapacity's constants.
            return Mathf.Max(CarryCapacity.LimitKg(in context) * _stats.GetBodyStrengthMultiplier(),
                _devMinimumLimitKg);
        }

        private float EquippedWeightKg()
        {
            var equipmentSystem = ResolveEquipmentSystem();
            return equipmentSystem != null ? equipmentSystem.TotalEquippedWeightKg : 0f;
        }

        private EquipmentSystem ResolveEquipmentSystem()
        {
            if (_equipment == null) _equipment = GetComponent<EquipmentSystem>();
            return _equipment;
        }

        private void RefreshProjection()
        {
            if (_projectedVersion == _bag.Version && _items.Count == _bag.Contents.Count) return;

            _items.Clear();
            var contents = _bag.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                var instance = contents[i];
                var defId = CanonicalItemId(instance.DefId);
                if (!InventoryRuntime.TryGetDefinition(defId, out var definition))
                {
                    LogMissingDefinition(instance.DefId);
                    continue;
                }

                _items.Add(new ItemStack(definition, instance.Quantity));
            }

            _projectedVersion = _bag.Version;
        }

        private void LogMissingDefinition(string defId)
        {
            if (_missingDefinitionLogged) return;
            _missingDefinitionLogged = true;
            Debug.LogWarning("[UnitInventory] No ItemDefinition asset for id '" + defId +
                             "'; it is omitted from the legacy Items projection.", this);
        }
    }
}
