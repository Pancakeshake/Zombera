// PlaytestInventoryModule.cs — Hosts Zombera's exact pure Zombera.Inventory.ItemContainer,
// ItemFactory, CarryCapacity, EquipRules, EquipmentWardrobeLedger, and IAmmoSource against live Unity assets.

using System;
using System.Collections.Generic;
using Zombera.Combat;
using Zombera.Economy;
using Zombera.Inventory;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed class PlaytestInventoryModule : IAmmoSource
    {
        private readonly UnityLoadedCatalog _catalog;
        private readonly ItemInstanceIdAllocator _ids = new(1);
        private readonly ItemFactory _factory;
        private readonly ItemContainer _playerBag;
        private readonly ItemContainer _nearbyLoot;
        private readonly EquipmentWardrobeLedger _wardrobe = new();
        private readonly Dictionary<EquipSlot, long> _equipped = new();
        private readonly Func<int> _getStrength;
        private string _nearbyLabel = "House Kitchen Cabinet";

        public PlaytestInventoryModule(UnityLoadedCatalog catalog, Func<int> getStrength)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _getStrength = getStrength ?? (() => 15);
            _factory = new ItemFactory(_catalog.ItemCatalog, _ids);
            _playerBag = new ItemContainer("player:bag", ItemOwner.Player, new WeightCapacity(ComputeCarryLimitKg), _ids, _catalog.ItemCatalog);
            _nearbyLoot = new ItemContainer("world:loot_cabinet", ItemOwner.Household("house:demo"), new WeightCapacity(() => 80f), _ids, _catalog.ItemCatalog);
            SeedStarterLoadout();
        }

        public ItemContainer PlayerBag => _playerBag;
        public ItemContainer NearbyLoot => _nearbyLoot;
        public ItemFactory Factory => _factory;
        public UnityLoadedCatalog Catalog => _catalog;

        public float ComputeCarryLimitKg()
        {
            var bonus = GetEquippedCarryBonusKg();
            var used = _playerBag?.UsedWeightKg ?? 0f;
            var ctx = new CarryContext(_getStrength(), bonus, used);
            return CarryCapacity.LimitKg(in ctx);
        }

        public int CountAvailable(string ammoId) => string.IsNullOrWhiteSpace(ammoId) ? 0 : _playerBag.Count(ammoId);

        public int Take(string ammoId, int count)
        {
            if (string.IsNullOrWhiteSpace(ammoId) || count <= 0) return 0;
            var have = _playerBag.Count(ammoId);
            var take = Math.Min(have, count);
            if (take <= 0) return 0;
            var taken = new List<ItemInstance>();
            return _playerBag.TryRemove(ammoId, take, taken) ? take : 0;
        }

        public void SeedStarterLoadout()
        {
            var taken = new List<ItemInstance>();
            _playerBag.RemoveAll(taken);
            _nearbyLoot.RemoveAll(taken);
            _equipped.Clear();

            GiveItem("weapon_glock", 1, false);
            GiveItem("weapon_fire_axe", 1, false);
            GiveItem("ammo_9mm", 60, false);
            GiveItem("ammo_762", 40, false);
            GiveItem("ammo_12gauge", 24, false);
            GiveItem("med_bandage", 4, false);
            GiveItem("med_splint", 2, false);
            GiveItem(EconomyIds.CurrencyCash, 450, false);
            foreach (var f in _catalog.Foods.All) { GiveItem(f.Id, 2, false); break; }
            TryEquipByItemId("weapon_glock", out _);
            TryEquipByItemId("weapon_fire_axe", out _);
            RefillNearbyLoot("House Kitchen Cabinet");
        }

        public void RefillNearbyLoot(string label)
        {
            _nearbyLabel = string.IsNullOrWhiteSpace(label) ? "House Container" : label;
            var taken = new List<ItemInstance>();
            _nearbyLoot.RemoveAll(taken);
            TryAddTo(_nearbyLoot, "weapon_shotgun", 1, stolenFrom: 42L);
            TryAddTo(_nearbyLoot, "weapon_m14", 1, stolenFrom: 42L);
            TryAddTo(_nearbyLoot, "ammo_12gauge", 16, stolenFrom: 0L);
            TryAddTo(_nearbyLoot, "med_bandage", 3, stolenFrom: 0L);
            TryAddTo(_nearbyLoot, "clutter_mug", 2, stolenFrom: 42L);
            var count = 0;
            foreach (var f in _catalog.Foods.All)
            {
                TryAddTo(_nearbyLoot, f.Id, 2, stolenFrom: 0L);
                if (++count >= 3) break;
            }
        }

        public bool GiveItem(string itemId, int qty, bool stolen, out string summary)
        {
            if (string.IsNullOrWhiteSpace(itemId) || !_catalog.ItemCatalog.TryGet(itemId, out var def))
            {
                summary = $"Unknown item '{itemId}'";
                return false;
            }
            var added = TryAddTo(_playerBag, def.Id, Math.Clamp(qty, 1, 500), stolen ? 99L : 0L);
            summary = added > 0 ? $"Added {added}x {def.DisplayName}" : $"Cannot add {def.DisplayName} (carry weight limit reached)";
            return added > 0;
        }

        public bool GiveItem(string itemId, int qty, bool stolen) => GiveItem(itemId, qty, stolen, out _);

        public bool RemoveItem(string itemId, int qty, out string summary)
        {
            var taken = new List<ItemInstance>();
            if (!_playerBag.TryRemove(itemId, Math.Max(1, qty), taken))
            {
                summary = $"Not enough '{itemId}' in inventory";
                return false;
            }
            PruneMissingEquipment();
            summary = $"Removed {qty}x {itemId}";
            return true;
        }

        public bool DropInstance(long instanceId, int qty, out string summary)
        {
            var taken = new List<ItemInstance>();
            if (!_playerBag.TryRemoveInstance(instanceId, Math.Max(1, qty), taken))
            {
                summary = $"Instance #{instanceId} not found";
                return false;
            }
            PruneMissingEquipment();
            summary = $"Dropped {qty}x {taken[0].DefId}";
            return true;
        }

        public bool LootFromNearby(long instanceId, out string summary)
        {
            ItemInstance target = null;
            foreach (var inst in _nearbyLoot.Contents)
                if (inst.InstanceId == instanceId) { target = inst; break; }
            if (target == null) { summary = "Loot item no longer in container"; return false; }

            var taken = new List<ItemInstance>();
            if (!_nearbyLoot.TryRemoveInstance(instanceId, target.Quantity, taken))
            {
                summary = "Failed to remove from container";
                return false;
            }
            foreach (var item in taken)
            {
                if (!_playerBag.TryAdd(item, out _))
                {
                    _nearbyLoot.TryAdd(item, out _);
                    summary = $"Carry weight limit reached ({_playerBag.UsedWeightKg:F1}/{ComputeCarryLimitKg():F1} kg)";
                    return false;
                }
            }
            summary = $"Looted {target.Quantity}x {target.DefId} from {_nearbyLabel}";
            return true;
        }

        public bool TryEquipByItemId(string itemId, out string summary)
        {
            foreach (var inst in _playerBag.Contents)
                if (string.Equals(inst.DefId, itemId, StringComparison.OrdinalIgnoreCase))
                    return TryEquipInstance(inst.InstanceId, out summary);
            summary = $"Item '{itemId}' not in inventory";
            return false;
        }

        public bool TryEquipInstance(long instanceId, out string summary)
        {
            var inst = FindPlayerInstance(instanceId);
            if (inst == null) { summary = $"Instance #{instanceId} not found"; return false; }
            if (!_catalog.ItemCatalog.TryGet(inst.DefId, out var def)) { summary = "Unknown item def"; return false; }

            var slot = ResolveEquipSlot(def);
            var occupying = CollectOccupyingDefs(slot);
            if (EquipRules.IsDenied(def, slot, occupying))
            {
                summary = $"EquipRules denied {def.DisplayName} in {slot} (conflict with occupied slot)";
                return false;
            }

            _equipped[slot] = inst.InstanceId;
            if (!string.IsNullOrEmpty(def.WardrobeSlot))
                _wardrobe.Record(def.WardrobeSlot, "", def.Id);
            summary = $"Equipped {def.DisplayName} -> {slot}";
            return true;
        }

        public bool TryUnequipSlot(string slotName, out string summary)
        {
            if (!Enum.TryParse<EquipSlot>(slotName, true, out var slot) || !_equipped.Remove(slot))
            {
                summary = $"Slot '{slotName}' is empty";
                return false;
            }
            summary = $"Unequipped {slot}";
            return true;
        }

        public UnityWeaponAssetDto GetActiveWeapon(bool preferMelee = false)
        {
            var order = preferMelee
                ? new[] { EquipSlot.Melee, EquipSlot.Primary, EquipSlot.Secondary, EquipSlot.Holster }
                : new[] { EquipSlot.Primary, EquipSlot.Secondary, EquipSlot.Holster, EquipSlot.Melee };
            foreach (var s in order)
            {
                if (!_equipped.TryGetValue(s, out var iid)) continue;
                var inst = FindPlayerInstance(iid);
                if (inst != null && _catalog.WeaponsByItemId.TryGetValue(inst.DefId, out var w)) return w;
            }
            return null;
        }

        public float GetTotalArmorRating()
        {
            var total = 0f;
            foreach (var (_, iid) in _equipped)
            {
                var inst = FindPlayerInstance(iid);
                if (inst != null && _catalog.ArmorsByItemId.TryGetValue(inst.DefId, out var ar))
                    total += ar.ArmorRating;
            }
            return total;
        }

        public PlaytestInventorySnapshot BuildSnapshot()
        {
            PruneMissingEquipment();
            var limit = ComputeCarryLimitKg();
            var used = _playerBag.UsedWeightKg;
            var band = CarryCapacity.Band(used, limit);
            var slotByInst = new Dictionary<long, string>();
            var slotsDto = new Dictionary<string, string>();
            foreach (var (slot, iid) in _equipped)
            {
                slotByInst[iid] = slot.ToString();
                var inst = FindPlayerInstance(iid);
                if (inst != null) slotsDto[slot.ToString()] = inst.DefId;
            }

            var snap = new PlaytestInventorySnapshot
            {
                UsedWeightKg = MathF.Round(used, 2),
                LimitWeightKg = MathF.Round(limit, 1),
                CarryBand = band.ToString(),
                SpeedMultiplier = MathF.Round(CarryCapacity.SpeedMultiplier(band), 2),
                CanSprint = CarryCapacity.AllowsSprint(band),
                ArmorRating = MathF.Round(GetTotalArmorRating(), 1),
                Cash = _playerBag.Count(EconomyIds.CurrencyCash),
                EquippedSlots = slotsDto,
                NearbyContainerLabel = _nearbyLabel
            };
            foreach (var inst in _playerBag.Contents) snap.Items.Add(ToDto(inst, slotByInst));
            foreach (var inst in _nearbyLoot.Contents) snap.NearbyLoot.Add(ToDto(inst, null));
            return snap;
        }

        private PlaytestInventoryItemDto ToDto(ItemInstance inst, Dictionary<long, string> slotByInst)
        {
            _catalog.ItemCatalog.TryGet(inst.DefId, out var def);
            var isWeapon = _catalog.WeaponsByItemId.ContainsKey(inst.DefId);
            var isArmor = _catalog.ArmorsByItemId.ContainsKey(inst.DefId);
            var canConsume = _catalog.Foods.TryGet(inst.DefId, out _) || (def != null && (def.Category == ItemCategory.Food || def.Category == ItemCategory.Medical));
            var wt = def?.WeightKg ?? 0.5f;
            return new PlaytestInventoryItemDto
            {
                InstanceId = inst.InstanceId,
                ItemId = inst.DefId,
                DisplayName = def?.DisplayName ?? inst.DefId,
                Category = def?.Category.ToString() ?? "Generic",
                Quantity = inst.Quantity,
                WeightKg = MathF.Round(wt, 2),
                TotalWeightKg = MathF.Round(wt * inst.Quantity, 2),
                Condition = MathF.Round(inst.Condition, 2),
                Quality = inst.Quality.ToString(),
                Stolen = inst.StolenFromOwnerKey != 0,
                EquippedSlot = slotByInst != null && slotByInst.TryGetValue(inst.InstanceId, out var s) ? s : "",
                CanEquip = isWeapon || isArmor || (def != null && def.EquipSlotHint != EquipSlotHint.None),
                CanConsume = canConsume,
                IsWeapon = isWeapon
            };
        }

        private int TryAddTo(ItemContainer bag, string defId, int qty, long stolenFrom)
        {
            if (!_catalog.ItemCatalog.TryGet(defId, out var def)) return 0;
            var added = 0;
            while (added < qty)
            {
                var chunk = def.Stackable ? Math.Min(qty - added, def.MaxStack) : 1;
                var inst = _factory.CreateStack(def.Id, chunk, ItemQuality.Common, stolenFrom);
                if (!bag.TryAdd(inst, out _)) break;
                added += chunk;
            }
            return added;
        }

        private ItemInstance FindPlayerInstance(long iid)
        {
            foreach (var inst in _playerBag.Contents)
                if (inst.InstanceId == iid) return inst;
            return null;
        }

        private void PruneMissingEquipment()
        {
            var dead = new List<EquipSlot>();
            foreach (var (slot, iid) in _equipped)
                if (FindPlayerInstance(iid) == null) dead.Add(slot);
            foreach (var s in dead) _equipped.Remove(s);
        }

        private float GetEquippedCarryBonusKg()
        {
            var bonus = 0f;
            foreach (var (_, iid) in _equipped)
            {
                var inst = FindPlayerInstance(iid);
                if (inst != null && _catalog.ItemCatalog.TryGet(inst.DefId, out var d)) bonus += d.CarryBonusKg;
            }
            return bonus;
        }

        private EquipSlot ResolveEquipSlot(ItemDef def)
        {
            if (_catalog.WeaponsByItemId.TryGetValue(def.Id, out var w))
                return w.IsMelee ? EquipSlot.Melee : (w.WeaponCategory == 0 ? EquipSlot.Holster : EquipSlot.Primary);
            if (def.Id.Contains("backpack", StringComparison.OrdinalIgnoreCase)) return EquipSlot.Cape;
            if (def.Id.Contains("helmet", StringComparison.OrdinalIgnoreCase) || def.Id.Contains("hat", StringComparison.OrdinalIgnoreCase)) return EquipSlot.Helmet;
            if (def.Id.Contains("pant", StringComparison.OrdinalIgnoreCase) || def.Id.Contains("jean", StringComparison.OrdinalIgnoreCase)) return EquipSlot.Legs;
            if (def.Id.Contains("boot", StringComparison.OrdinalIgnoreCase) || def.Id.Contains("shoe", StringComparison.OrdinalIgnoreCase)) return EquipSlot.Feet;
            return def.EquipSlotHint == EquipSlotHint.Garment ? EquipSlot.Chest : EquipSlot.Primary;
        }

        private List<ItemDef> CollectOccupyingDefs(EquipSlot target)
        {
            var list = new List<ItemDef>();
            foreach (var (s, iid) in _equipped)
            {
                if (s == target) continue;
                var inst = FindPlayerInstance(iid);
                if (inst != null && _catalog.ItemCatalog.TryGet(inst.DefId, out var d)) list.Add(d);
            }
            return list;
        }
    }
}
