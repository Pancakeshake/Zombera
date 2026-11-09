using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    /// <summary>
    /// Model to save-v2 DTO capture and DTO to model restore. Capture writes untouched containers
    /// as nothing; restore keeps the allocator monotonic and never throws on unknown ids.
    /// </summary>
    public static class InventorySaveRestore
    {
        public static InventorySaveDataV2 Capture(
            ItemInstanceIdAllocator ids,
            IEnumerable<ContainerRecord> containers,
            IEnumerable<InventorySaveSource> units)
        {
            if (ids == null)
            {
                throw new ArgumentNullException(nameof(ids));
            }

            var data = new InventorySaveDataV2 { version = 2, nextInstanceId = ids.NextId };
            data.containers = CaptureContainers(containers);
            data.units = CaptureUnits(units);
            return data;
        }

        public static ContainerSaveData CaptureContainer(ContainerRecord record)
        {
            if (!record.Touched)
            {
                return null;
            }

            var data = new ContainerSaveData
            {
                containerId = record.ContainerId,
                kind = (int)record.Kind,
                ownerKind = (int)record.Owner.Kind,
                ownerKey = record.Owner.Key,
                ownerPersonId = record.Owner.PersonId,
                x = record.Position.X,
                y = record.Position.Y,
                z = record.Position.Z,
                baseId = record.BaseId
            };

            var generation = record.Generation;
            if (generation != null)
            {
                data.hasGeneration = true;
                data.generationSeed = generation.Seed;
                data.generationStage = (int)generation.Stage;
                data.generationWealthTier = generation.WealthTier;
                data.generationTableId = generation.TableId;
                data.generationTableVersion = generation.TableVersion;
            }

            data.items = CaptureItems(record.Store == null ? null : record.Store.Contents);
            return data;
        }

        public static UnitInventorySaveData CaptureUnit(InventorySaveSource source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            var data = new UnitInventorySaveData
            {
                unitSaveId = source.UnitSaveId,
                bag = CaptureItems(source.Bag == null ? null : source.Bag.Contents)
            };

            var equipment = source.Equipment;
            if (equipment == null)
            {
                return data;
            }

            var buffer = new List<KeyValuePair<EquipSlot, ItemInstance>>();
            equipment.CopyEquipped(buffer);
            var equipped = new EquippedSaveData[buffer.Count];
            for (var i = 0; i < buffer.Count; i++)
            {
                equipped[i] = new EquippedSaveData
                {
                    slot = (int)buffer[i].Key,
                    item = ToSave(buffer[i].Value)
                };
            }

            data.equipped = equipped;
            data.activeSlot = (int)equipment.ActiveSlot;
            return data;
        }

        /// <summary>Applies a document; returns the number of instances restored.</summary>
        public static int Apply(InventorySaveDataV2 data, InventoryRestoreContext context)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            context.BeginApply();
            ObserveIds(data, context.Ids);
            var restored = ApplyContainers(data.containers, context);
            restored += ApplyUnits(data.units, context);
            return restored;
        }

        internal static ItemInstanceSaveDataV2 ToSave(ItemInstance item)
        {
            return new ItemInstanceSaveDataV2
            {
                id = item.InstanceId,
                defId = item.DefId,
                qty = item.Quantity,
                quality = (byte)item.Quality,
                condition = item.Condition,
                maxCondition = item.MaxCondition,
                loadedRounds = item.LoadedRounds,
                stolenFrom = item.StolenFromOwnerKey,
                flags = (int)item.Flags
            };
        }

        private static ContainerSaveData[] CaptureContainers(IEnumerable<ContainerRecord> records)
        {
            var output = new List<ContainerSaveData>();
            if (records == null)
            {
                return output.ToArray();
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var record in records)
            {
                if (!seen.Add(record.ContainerId))
                {
                    continue;
                }

                var data = CaptureContainer(record);
                if (data != null)
                {
                    output.Add(data);
                }
            }

            return output.ToArray();
        }

        private static UnitInventorySaveData[] CaptureUnits(IEnumerable<InventorySaveSource> sources)
        {
            var output = new List<UnitInventorySaveData>();
            if (sources == null)
            {
                return output.ToArray();
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in sources)
            {
                if (source == null || !seen.Add(source.UnitSaveId))
                {
                    continue;
                }

                output.Add(CaptureUnit(source));
            }

            return output.ToArray();
        }

        private static ItemInstanceSaveDataV2[] CaptureItems(IReadOnlyList<ItemInstance> items)
        {
            if (items == null || items.Count == 0)
            {
                return Array.Empty<ItemInstanceSaveDataV2>();
            }

            var output = new ItemInstanceSaveDataV2[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                output[i] = ToSave(items[i]);
            }

            return output;
        }

        private static void ObserveIds(InventorySaveDataV2 data, ItemInstanceIdAllocator ids)
        {
            if (data.nextInstanceId > 1L)
            {
                ids.Observe(data.nextInstanceId - 1L);
            }

            if (data.units != null)
            {
                for (var i = 0; i < data.units.Length; i++)
                {
                    var unit = data.units[i];
                    if (unit == null)
                    {
                        continue;
                    }

                    Observe(unit.bag, ids);
                    Observe(unit.equipped, ids);
                }
            }

            if (data.containers == null)
            {
                return;
            }

            for (var i = 0; i < data.containers.Length; i++)
            {
                var container = data.containers[i];
                if (container != null)
                {
                    Observe(container.items, ids);
                }
            }
        }

        private static void Observe(ItemInstanceSaveDataV2[] items, ItemInstanceIdAllocator ids)
        {
            if (items == null)
            {
                return;
            }

            for (var i = 0; i < items.Length; i++)
            {
                if (items[i] != null && items[i].id > 0L)
                {
                    ids.Observe(items[i].id);
                }
            }
        }

        private static void Observe(EquippedSaveData[] equipped, ItemInstanceIdAllocator ids)
        {
            if (equipped == null)
            {
                return;
            }

            for (var i = 0; i < equipped.Length; i++)
            {
                if (equipped[i] != null && equipped[i].item != null && equipped[i].item.id > 0L)
                {
                    ids.Observe(equipped[i].item.id);
                }
            }
        }

        private static int ApplyContainers(ContainerSaveData[] containers, InventoryRestoreContext context)
        {
            if (containers == null)
            {
                return 0;
            }

            var restored = 0;
            for (var i = 0; i < containers.Length; i++)
            {
                var data = containers[i];
                if (data == null || string.IsNullOrEmpty(data.containerId))
                {
                    context.Skip();
                    continue;
                }

                var container = context.ResolveContainer(data);
                if (container == null)
                {
                    context.Skip();
                    continue;
                }

                restored += RestoreContainer(data, container, context);
            }

            return restored;
        }

        private static int RestoreContainer(
            ContainerSaveData data,
            ItemContainer container,
            InventoryRestoreContext context)
        {
            container.RemoveAll(null);
            var restored = AddItems(data.items, container, context);
            if (data.hasGeneration)
            {
                container.SetGeneration(new ContainerGenerationRecord(
                    data.containerId,
                    data.generationSeed,
                    (OutbreakStage)data.generationStage,
                    data.generationWealthTier,
                    data.generationTableId,
                    data.generationTableVersion));
            }

            container.MarkTouchedForRestore();
            return restored;
        }

        private static int ApplyUnits(UnitInventorySaveData[] units, InventoryRestoreContext context)
        {
            if (units == null)
            {
                return 0;
            }

            var restored = 0;
            for (var i = 0; i < units.Length; i++)
            {
                var data = units[i];
                if (data == null)
                {
                    context.Skip();
                    continue;
                }

                restored += RestoreUnit(data, context);
            }

            return restored;
        }

        private static int RestoreUnit(UnitInventorySaveData data, InventoryRestoreContext context)
        {
            var bag = context.BagFor == null ? null : context.BagFor(data.unitSaveId);
            if (bag == null)
            {
                context.Skip();
                return 0;
            }

            bag.RemoveAll(null);
            var restored = AddItems(data.bag, bag, context);
            var equipment = context.EquipmentFor == null
                ? null
                : context.EquipmentFor(data.unitSaveId);
            if (equipment == null)
            {
                context.Skip(data.equipped == null ? 0 : data.equipped.Length);
                return restored;
            }

            equipment.ClearForRestore();
            restored += RestoreEquipment(data, equipment, context);
            return restored;
        }

        private static int RestoreEquipment(
            UnitInventorySaveData data,
            UnitEquipment equipment,
            InventoryRestoreContext context)
        {
            var restored = 0;
            if (data.equipped != null)
            {
                for (var i = 0; i < data.equipped.Length; i++)
                {
                    var equipped = data.equipped[i];
                    if (equipped == null || equipped.item == null)
                    {
                        context.Skip();
                        continue;
                    }

                    if (!TryCreateInstance(equipped.item, context, out var instance))
                    {
                        context.Skip();
                        continue;
                    }

                    if (!equipment.TryRestore((EquipSlot)equipped.slot, instance))
                    {
                        context.Skip();
                        continue;
                    }

                    restored++;
                }
            }

            equipment.RestoreActiveSlot((EquipSlot)data.activeSlot);
            return restored;
        }

        private static int AddItems(
            ItemInstanceSaveDataV2[] items,
            ItemContainer container,
            InventoryRestoreContext context)
        {
            if (items == null)
            {
                return 0;
            }

            var restored = 0;
            for (var i = 0; i < items.Length; i++)
            {
                if (!TryCreateInstance(items[i], context, out var instance))
                {
                    context.Skip();
                    continue;
                }

                if (container.TryAdd(instance, out _))
                {
                    restored++;
                }
                else
                {
                    context.Skip();
                }
            }

            return restored;
        }

        private static bool TryCreateInstance(
            ItemInstanceSaveDataV2 data,
            InventoryRestoreContext context,
            out ItemInstance instance)
        {
            instance = null;
            if (data == null || string.IsNullOrEmpty(data.defId) ||
                !context.Catalog.TryGet(data.defId, out var definition))
            {
                return false;
            }

            var id = data.id > 0L ? data.id : context.Ids.Allocate();
            var quantity = data.qty < 1 ? 1 : data.qty;
            instance = new ItemInstance(
                id,
                definition.Id,
                quantity,
                (ItemQuality)data.quality,
                data.condition,
                data.maxCondition)
            {
                LoadedRounds = data.loadedRounds,
                StolenFromOwnerKey = data.stolenFrom,
                Flags = (ItemFlags)data.flags
            };
            return true;
        }
    }
}
