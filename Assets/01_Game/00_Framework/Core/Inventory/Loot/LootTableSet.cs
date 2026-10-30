using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed class LootTableSet
    {
        private readonly Dictionary<string, LootTableDef> _byKey =
            new Dictionary<string, LootTableDef>(StringComparer.Ordinal);

        public LootTableSet(IEnumerable<LootTableDef> tables)
        {
            if (tables == null)
            {
                return;
            }

            foreach (var table in tables)
            {
                if (table == null)
                {
                    continue;
                }

                var key = Key(table.Kind, table.RoomType, table.ArchetypeKey);
                if (_byKey.ContainsKey(key))
                {
                    throw new InvalidOperationException("Duplicate loot table key: " + key);
                }

                _byKey.Add(key, table);
            }
        }

        public int Count { get { return _byKey.Count; } }

        public LootTableDef For(
            ContainerKind kind,
            string roomType,
            string archetypeKey,
            OutbreakStage stage,
            int wealthTier)
        {
            var room = roomType ?? string.Empty;
            var archetype = archetypeKey ?? string.Empty;
            if (Try(kind, room, archetype, out var table) ||
                Try(kind, room, string.Empty, out table) ||
                Try(kind, string.Empty, archetype, out table) ||
                Try(kind, string.Empty, string.Empty, out table) ||
                Try(ContainerKind.None, room, string.Empty, out table) ||
                Try(ContainerKind.None, string.Empty, archetype, out table))
            {
                return table;
            }

            return LootTableDef.Empty;
        }

        private bool Try(ContainerKind kind, string room, string archetype, out LootTableDef table)
        {
            return _byKey.TryGetValue(Key(kind, room, archetype), out table);
        }

        private static string Key(ContainerKind kind, string room, string archetype)
        {
            return ((byte)kind).ToString(System.Globalization.CultureInfo.InvariantCulture) +
                   "|" + (room ?? string.Empty) + "|" + (archetype ?? string.Empty);
        }
    }
}
