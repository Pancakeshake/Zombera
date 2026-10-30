using System;
using System.Collections.Generic;
using Zombera.Core;

namespace Zombera.Inventory
{
    public sealed class LootTableDef
    {
        private static readonly LootEntry[] _noEntries = Array.Empty<LootEntry>();
        private static readonly LootRuleModifier[] _noModifiers = Array.Empty<LootRuleModifier>();
        private readonly LootEntry[] _entries;
        private readonly LootRuleModifier[] _modifiers;

        public LootTableDef(
            string id,
            IReadOnlyList<LootEntry> entries,
            IReadOnlyList<LootRuleModifier> modifiers,
            int rolls = 1,
            int version = 1,
            ContainerKind kind = ContainerKind.None,
            string roomType = "",
            string archetypeKey = "")
        {
            Id = id ?? string.Empty;
            _entries = Copy(entries);
            _modifiers = Copy(modifiers);
            Rolls = rolls < 1 ? 1 : rolls;
            Version = version < 1 ? 1 : version;
            Kind = kind;
            RoomType = roomType ?? string.Empty;
            ArchetypeKey = archetypeKey ?? string.Empty;
        }

        public static LootTableDef Empty
        {
            get
            {
                return new LootTableDef(
                    "empty",
                    _noEntries,
                    _noModifiers,
                    1,
                    1,
                    ContainerKind.None,
                    string.Empty,
                    string.Empty);
            }
        }

        public string Id { get; }
        public int Rolls { get; }
        public int Version { get; }
        public ContainerKind Kind { get; }
        public string RoomType { get; }
        public string ArchetypeKey { get; }
        public IReadOnlyList<LootEntry> Entries { get { return _entries; } }
        public IReadOnlyList<LootRuleModifier> Modifiers { get { return _modifiers; } }

        public int Roll(
            in LootRollContext ctx,
            IRandomSource rng,
            List<ItemInstance> output,
            ItemFactory factory)
        {
            if (output == null || rng == null || factory == null || _entries.Length == 0)
            {
                return 0;
            }

            var rolls = EffectiveRolls(Rolls, ctx.Stage);
            var total = 0;
            for (var i = 0; i < rolls; i++)
            {
                total += RollOne(ctx, rng, output, factory);
            }

            return total;
        }

        private int RollOne(
            in LootRollContext ctx,
            IRandomSource rng,
            List<ItemInstance> output,
            ItemFactory factory)
        {
            var entry = PickEntry(rng);
            var def = ResolveDef(entry, factory, rng);
            if (def == null)
            {
                return 0;
            }

            var modifier = FindModifier(ctx.Stage, def);
            var chance = entry.Chance * Multiplier(modifier, true);
            if (rng.NextFloat01() > chance)
            {
                return 0;
            }

            var quantity = NextQuantity(rng, entry, modifier);
            var quality = NextQuality(rng, entry, modifier);
            return AppendStacks(def, quantity, quality, output, factory);
        }

        private static int EffectiveRolls(int rolls, OutbreakStage stage)
        {
            if (stage == OutbreakStage.Outbreak)
            {
                var outbreak = (int)Math.Round(rolls * 0.8, MidpointRounding.AwayFromZero);
                return outbreak < 1 ? 1 : outbreak;
            }

            if (stage == OutbreakStage.Collapse)
            {
                var collapse = (int)Math.Round(rolls * 0.55, MidpointRounding.AwayFromZero);
                return collapse < 1 ? 1 : collapse;
            }

            return rolls;
        }

        private LootEntry PickEntry(IRandomSource rng)
        {
            var totalWeight = 0;
            for (var i = 0; i < _entries.Length; i++)
            {
                totalWeight += _entries[i].Weight;
            }

            if (totalWeight <= 0)
            {
                return default;
            }

            var target = (int)(rng.NextFloat01() * totalWeight);
            for (var i = 0; i < _entries.Length; i++)
            {
                target -= _entries[i].Weight;
                if (target < 0)
                {
                    return _entries[i];
                }
            }

            return _entries[_entries.Length - 1];
        }

        private static ItemDef ResolveDef(LootEntry entry, ItemFactory factory, IRandomSource rng)
        {
            if (entry.DefId.Length > 0)
            {
                factory.Catalog.TryGet(entry.DefId, out var def);
                return def;
            }

            if (entry.Tag.Length == 0)
            {
                return null;
            }

            var defs = factory.Catalog.ByTag(entry.Tag);
            if (defs.Count == 0)
            {
                return null;
            }

            var index = (int)(rng.NextFloat01() * defs.Count);
            return defs[index < 0 ? 0 : (index >= defs.Count ? defs.Count - 1 : index)];
        }

        private LootRuleModifier FindModifier(OutbreakStage stage, ItemDef def)
        {
            for (var i = 0; i < _modifiers.Length; i++)
            {
                if (_modifiers[i].Matches(stage, def))
                {
                    return _modifiers[i];
                }
            }

            return null;
        }

        private static float Multiplier(LootRuleModifier modifier, bool chance)
        {
            if (modifier == null)
            {
                return 1f;
            }

            return chance ? modifier.ChanceMultiplier : modifier.QuantityMultiplier;
        }

        private static int NextQuantity(
            IRandomSource rng,
            LootEntry entry,
            LootRuleModifier modifier)
        {
            var range = entry.MaxQty - entry.MinQty + 1;
            var rolled = entry.MinQty + (int)(rng.NextFloat01() * range);
            var scaled = (int)Math.Round(
                rolled * Multiplier(modifier, false),
                MidpointRounding.AwayFromZero);
            return scaled < 1 ? 1 : scaled;
        }

        private static ItemQuality NextQuality(
            IRandomSource rng,
            LootEntry entry,
            LootRuleModifier modifier)
        {
            var min = (int)entry.MinQuality;
            var max = (int)entry.MaxQuality;
            var rolled = min + (int)(rng.NextFloat01() * (max - min + 1));
            var shift = modifier == null ? 0 : modifier.QualityShift;
            rolled += shift;
            if (rolled < 0)
            {
                rolled = 0;
            }

            if (rolled > (int)ItemQuality.Masterwork)
            {
                rolled = (int)ItemQuality.Masterwork;
            }

            return (ItemQuality)rolled;
        }

        private static int AppendStacks(
            ItemDef def,
            int quantity,
            ItemQuality quality,
            List<ItemInstance> output,
            ItemFactory factory)
        {
            var remaining = quantity;
            var added = 0;
            while (remaining > 0)
            {
                var chunk = Math.Min(remaining, def.MaxStack);
                output.Add(factory.CreateStack(def.Id, chunk, quality, 0L));
                remaining -= chunk;
                added += chunk;
            }

            return added;
        }

        private static LootEntry[] Copy(IReadOnlyList<LootEntry> entries)
        {
            if (entries == null || entries.Count == 0)
            {
                return _noEntries;
            }

            var copy = new LootEntry[entries.Count];
            for (var i = 0; i < entries.Count; i++)
            {
                copy[i] = entries[i];
            }

            return copy;
        }

        private static LootRuleModifier[] Copy(IReadOnlyList<LootRuleModifier> modifiers)
        {
            if (modifiers == null || modifiers.Count == 0)
            {
                return _noModifiers;
            }

            var copy = new LootRuleModifier[modifiers.Count];
            for (var i = 0; i < modifiers.Count; i++)
            {
                copy[i] = modifiers[i];
            }

            return copy;
        }
    }
}
