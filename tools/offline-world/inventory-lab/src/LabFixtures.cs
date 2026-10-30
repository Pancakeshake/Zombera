using System;
using System.Collections.Generic;
using System.Text;
using Zombera.Core;
using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    internal sealed class LabContainer
    {
        public LabContainer(
            ItemContainer container,
            ContainerRecord record,
            ContainerKindDef kind,
            ItemInstanceIdAllocator ids,
            ItemFactory factory)
        {
            Container = container;
            Record = record;
            Kind = kind;
            Ids = ids;
            Factory = factory;
        }

        public ItemContainer Container { get; }
        public ContainerRecord Record { get; }
        public ContainerKindDef Kind { get; }
        public ItemInstanceIdAllocator Ids { get; }
        public ItemFactory Factory { get; }
    }

    internal static class LabFixtures
    {
        public static LabContainer Create(
            LabData data,
            string id,
            ContainerKind kind,
            ItemOwner owner,
            uint worldSeed,
            WorldPoint position,
            string roomType,
            string roomRole,
            string archetypeKey,
            int baseId = 0,
            ItemInstanceIdAllocator ids = null)
        {
            var def = data.Kinds.Get(kind);
            var allocator = ids ?? new ItemInstanceIdAllocator();
            var filter = CopyTags(def.FilterTags);
            var capacity = new VolumeCapacity(def.VolumeL, filter);
            var container = new ItemContainer(id, owner, capacity, allocator, data.Catalog);
            var record = new ContainerRecord(
                id,
                kind,
                owner,
                in position,
                baseId,
                container,
                roomType,
                roomRole,
                archetypeKey,
                worldSeed);
            return new LabContainer(
                container,
                record,
                def,
                allocator,
                new ItemFactory(data.Catalog, allocator));
        }

        public static ContainerGenerationRecord Generate(
            LabContainer fixture,
            LabData data,
            OutbreakStage stage,
            int wealthTier,
            IRandomSource rng = null)
        {
            var record = fixture.Record;
            var ctx = new LootRollContext(
                record.ContainerId,
                record.Kind,
                record.RoomType,
                record.RoomRole,
                record.ArchetypeKey,
                stage,
                wealthTier,
                record.WorldSeed);
            var random = rng ?? new InventoryRandom(
                ContainerLootGenerator.SeedFor(record.WorldSeed, record.ContainerId));
            return ContainerLootGenerator.Generate(
                fixture.Container,
                in ctx,
                data.Tables,
                fixture.Factory,
                random);
        }

        public static string Signature(ItemContainer container)
        {
            var builder = new StringBuilder();
            var contents = container.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                if (i > 0)
                {
                    builder.Append('|');
                }

                builder.Append(item.DefId).Append(':')
                    .Append(item.Quantity).Append(':')
                    .Append((byte)item.Quality);
            }

            return builder.ToString();
        }

        public static int TotalQuantity(ItemContainer container)
        {
            var total = 0;
            var contents = container.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                total += contents[i].Quantity;
            }

            return total;
        }

        public static int StackCount(ItemContainer container)
        {
            return container.Contents.Count;
        }

        public static float FillRatio(LabContainer fixture)
        {
            return fixture.Kind.VolumeL <= 0f
                ? 0f
                : fixture.Container.UsedVolumeL / fixture.Kind.VolumeL;
        }

        public static void Add(LabContainer fixture, string defId, int quantity, long stolen = 0L)
        {
            var key = new ItemStackKey(defId, (byte)ItemQuality.Common, stolen);
            if (!fixture.Container.TryAdd(key, quantity))
            {
                throw new InvalidOperationException("Could not add fixture item " + defId);
            }
        }

        public static ItemContainer NewBag(
            LabData data,
            string id,
            ItemOwner owner,
            float volumeL,
            ItemInstanceIdAllocator ids)
        {
            return new ItemContainer(
                id,
                owner,
                new VolumeCapacity(volumeL, Array.Empty<string>()),
                ids,
                data.Catalog);
        }

        private static string[] CopyTags(IReadOnlyList<string> tags)
        {
            if (tags == null || tags.Count == 0)
            {
                return Array.Empty<string>();
            }

            var copy = new string[tags.Count];
            for (var i = 0; i < tags.Count; i++)
            {
                copy[i] = tags[i];
            }

            return copy;
        }
    }
}
