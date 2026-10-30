using System;
using System.Collections.Generic;
using Zombera.Core;

namespace Zombera.Inventory
{
    public static class ContainerLootGenerator
    {
        private const ulong FnvOffset = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;

        /// <summary>Stable FNV-1a64 over the world seed bytes then the container id.</summary>
        public static ulong SeedFor(int worldSeed, string containerId)
        {
            return SeedFor(unchecked((uint)worldSeed), containerId);
        }

        public static ulong SeedFor(uint worldSeed, string containerId)
        {
            var hash = FnvOffset;
            hash = HashByte(hash, (byte)worldSeed);
            hash = HashByte(hash, (byte)(worldSeed >> 8));
            hash = HashByte(hash, (byte)(worldSeed >> 16));
            hash = HashByte(hash, (byte)(worldSeed >> 24));
            var id = containerId ?? string.Empty;
            for (var i = 0; i < id.Length; i++)
            {
                var c = id[i];
                hash = HashByte(hash, (byte)(c & 0xFF));
                hash = HashByte(hash, (byte)(c >> 8));
            }

            return hash == 0UL ? 1UL : hash;
        }

        public static ContainerGenerationRecord Generate(
            ItemContainer container,
            in LootRollContext ctx,
            LootTableSet tables,
            ItemFactory factory,
            IRandomSource rng)
        {
            if (container == null)
            {
                throw new ArgumentNullException(nameof(container));
            }

            if (container.Generation != null)
            {
                return container.Generation;
            }

            var table = tables == null
                ? LootTableDef.Empty
                : tables.For(ctx.Kind, ctx.RoomType, ctx.ArchetypeKey, ctx.Stage, ctx.WealthTier);
            var seed = SeedFor(ctx.WorldSeed, ctx.ContainerId);
            var record = new ContainerGenerationRecord(
                ctx.ContainerId,
                seed,
                ctx.Stage,
                ctx.WealthTier,
                table.Id,
                table.Version);
            container.SetGeneration(record);

            if (factory == null)
            {
                return record;
            }

            var random = rng ?? new InventoryRandom(seed);
            var rolled = new List<ItemInstance>(table.Rolls * 2);
            table.Roll(in ctx, random, rolled, factory);
            for (var i = 0; i < rolled.Count; i++)
            {
                var item = rolled[i];
                if (container.CanAdd(item, item.Quantity))
                {
                    container.TryAdd(item, out _);
                }
            }

            return record;
        }

        private static ulong HashByte(ulong hash, byte value)
        {
            unchecked
            {
                hash ^= value;
                return hash * FnvPrime;
            }
        }
    }
}
