// C6 helper doubles: a real Inventory-backed bag plus the expect-fail control stores.
using System;
using System.Collections.Generic;
using Zombera.Core;
using Zombera.Crafting;
using Zombera.Inventory;

namespace Zombera.OfflineCrafting.Lab
{
    public static partial class C6Command
    {
        private sealed class FakeProvider
        {
            public readonly int Priority;

            public FakeProvider(int priority)
            {
                Priority = priority;
            }
        }

        private static class Resolver
        {
            public static FakeProvider Pick(FakeProvider first, FakeProvider second)
            {
                var best = first;
                if (second != null && (best == null || second.Priority > best.Priority))
                {
                    best = second;
                }

                return best;
            }
        }

        private static ItemContainer BuildContainer(string id)
        {
            var def = new ItemDef(
                "mat_cloth", "Cloth", ItemCategory.Material, new[] { "cloth" },
                0.1f, 0.1f, true, 50, 0, 0, 1, "", "", 0f, EquipSlotHint.None);
            var catalog = new ItemCatalog(new[] { def });
            return new ItemContainer(
                id, ItemOwner.None, new WeightCapacity(() => 100f),
                new ItemInstanceIdAllocator(), catalog);
        }

        private static ContainerRecord Record(string id, ItemContainer container)
        {
            return new ContainerRecord(
                id, ContainerKind.Crate, ItemOwner.None, new WorldPoint(0f, 0f, 0f),
                0, container, "", "", "", 0u);
        }

        private sealed class FixedDraw : IRandomSource
        {
            private readonly float _value;

            public FixedDraw(float value)
            {
                _value = value;
            }

            public float NextFloat01()
            {
                return _value;
            }
        }

        private sealed class LabTools : IToolProvider
        {
            public int HighestToolTier(string tag)
            {
                return tag == "tool_hammer" ? 1 : -1;
            }
        }

        /// <summary>A real Inventory container adapter with the same seams the game uses.</summary>
        private sealed class LabStores : ICraftStores, IItemInstances
        {
            private readonly ItemContainer _container;
            private readonly InventoryCraftStores _adapter;

            public LabStores()
            {
                var defs = new[]
                {
                    Def("weapon_katana", ItemCategory.Weapon, "blade"),
                    Def("weapon_spiked_bat", ItemCategory.Weapon, "blunt"),
                    Def("mat_scrap_metal", ItemCategory.Material, "scrap"),
                    Def("mat_wood", ItemCategory.Material, "wood"),
                    Def("mat_nails", ItemCategory.Material, "nails"),
                    Def("mat_cloth", ItemCategory.Material, "cloth")
                };
                _container = new ItemContainer(
                    "c6:bag", ItemOwner.None, new WeightCapacity(() => 1000f),
                    new ItemInstanceIdAllocator(), new ItemCatalog(defs));
                _adapter = new InventoryCraftStores(new ItemStoreSet(new IItemStore[] { _container }));
            }

            public ItemInstance Seed(string defId, int qty, string tag, float condition, float maxCondition)
            {
                _container.TryAdd(defId, qty, ItemQuality.Common);
                for (var i = 0; i < _container.Contents.Count; i++)
                {
                    var item = _container.Contents[i];
                    if (item.DefId == defId)
                    {
                        item.Condition = condition;
                        item.MaxCondition = maxCondition;
                        return item;
                    }
                }

                return null;
            }

            public bool Contains(long instanceId)
            {
                ItemInstanceState state;
                return _adapter.TryGetInstance(instanceId, out state);
            }

            public int Count(string defId)
            {
                return _adapter.Count(defId);
            }

            public bool CanTakeAll(IReadOnlyList<IngredientLine> lines)
            {
                return _adapter.CanTakeAll(lines);
            }

            public bool TryTakeAll(IReadOnlyList<IngredientLine> lines, List<TakenItem> taken)
            {
                return _adapter.TryTakeAll(lines, taken);
            }

            public bool TryAdd(string defId, int qty, int qualityTier)
            {
                return _adapter.TryAdd(defId, qty, qualityTier);
            }

            public int CountTag(string tag)
            {
                return _adapter.CountTag(tag);
            }

            public bool TryGetInstance(long instanceId, out ItemInstanceState instance)
            {
                return _adapter.TryGetInstance(instanceId, out instance);
            }

            public bool TryFindInstance(string defId, out ItemInstanceState instance)
            {
                return _adapter.TryFindInstance(defId, out instance);
            }

            public bool TryFindInstanceWithTag(string tag, out ItemInstanceState instance)
            {
                return _adapter.TryFindInstanceWithTag(tag, out instance);
            }

            public bool TryTakeInstance(long instanceId, int quantity, out ItemInstanceState taken)
            {
                return _adapter.TryTakeInstance(instanceId, quantity, out taken);
            }

            public bool TrySetCondition(long instanceId, float condition, float maxCondition)
            {
                return _adapter.TrySetCondition(instanceId, condition, maxCondition);
            }

            private static ItemDef Def(string id, ItemCategory category, string tag)
            {
                return new ItemDef(
                    id, id, category, new[] { tag }, 0.1f, 0.1f, false, 1, 0, 0, 1,
                    "", "", 0f, EquipSlotHint.None);
            }
        }

        /// <summary>Control: a store that consumes the target instead of repairing it.</summary>
        private sealed class TargetEatingStores : IItemInstances
        {
            private readonly LabStores _inner;

            public TargetEatingStores(LabStores inner)
            {
                _inner = inner;
            }

            public bool TryGetInstance(long instanceId, out ItemInstanceState instance)
            {
                return _inner.TryGetInstance(instanceId, out instance);
            }

            public bool TryFindInstance(string defId, out ItemInstanceState instance)
            {
                return _inner.TryFindInstance(defId, out instance);
            }

            public bool TryFindInstanceWithTag(string tag, out ItemInstanceState instance)
            {
                return _inner.TryFindInstanceWithTag(tag, out instance);
            }

            public bool TryTakeInstance(long instanceId, int quantity, out ItemInstanceState taken)
            {
                return _inner.TryTakeInstance(instanceId, quantity, out taken);
            }

            public bool TrySetCondition(long instanceId, float condition, float maxCondition)
            {
                ItemInstanceState taken;
                _inner.TryTakeInstance(instanceId, 1, out taken);
                return false;
            }
        }
    }
}
