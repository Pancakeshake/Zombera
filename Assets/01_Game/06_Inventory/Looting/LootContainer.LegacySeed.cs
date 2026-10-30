using System;
using UnityEngine;

namespace Zombera.Inventory
{
    /// <summary>
    ///     First-access seeding for a legacy <see cref="LootContainer" />, plus the deterministic seed it
    ///     uses. The container has ONE shared <see cref="ItemContainer" />; whichever path touches it
    ///     first — <see cref="OpenContainer" />, <see cref="TransferAllTo" /> or the timed
    ///     <see cref="ContainerSearch" /> — must fill it and every later access must see that same loot.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A container WITH a legacy <see cref="LootTable" /> rolls that table exactly as the old instant
    ///     path did: <c>RollLoot(locationType, scaledRollCount, deterministicSeed)</c>, converted to core
    ///     instances. Only a container WITHOUT a legacy table falls back to the installed core tables.
    ///     </para>
    ///     <para>
    ///     The core marks generation through its frozen <see cref="ContainerGenerationRecord" />. There is
    ///     no public "mark generated without rolling" API, so a legacy roll records the freeze by calling
    ///     <see cref="ContainerLootGenerator.Generate" /> with no factory: it writes the record and adds
    ///     nothing. That record is what stops <see cref="ContainerSearch" /> from rolling core loot on top
    ///     of the legacy result, and it is what makes a second access a no-op.
    ///     </para>
    /// </remarks>
    public sealed partial class LootContainer
    {
        private static readonly LootTableSet _emptyTables = new LootTableSet(Array.Empty<LootTableDef>());

        private int _legacySeed;

        /// <summary>True when the legacy prefab has an authored <see cref="LootLocationType" /> table.</summary>
        public bool HasLegacyTable { get { return lootTableSystem != null; } }

        /// <summary>
        ///     The seed used when a caller passes 0 (no explicit seed). It is derived from the container id,
        ///     so search-first and open-first roll the same items for the same container.
        /// </summary>
        public int LegacySeed
        {
            get
            {
                EnsureIdAndStore();
                if (_legacySeed == 0)
                {
                    _legacySeed = DeriveLegacySeed(ContainerId);
                }

                return _legacySeed;
            }
        }

        /// <summary>
        ///     Authoring/test hook: sets the identity, roll count and legacy table before the component is
        ///     first enabled. Calling it after registration does not re-register the container.
        /// </summary>
        public void ConfigureLegacyLoot(string id, LootLocationType location, int rolls, LootTable table)
        {
            containerId = id ?? string.Empty;
            if (!string.IsNullOrEmpty(containerId))
            {
                _resolvedId = containerId;
            }

            locationType = location;
            rollCount = rolls < 1 ? 1 : rolls;
            lootTableSystem = table;
        }

        /// <summary>
        ///     Called by <see cref="InventoryWorld" /> just before a timed search begins. A container that
        ///     already has contents (restored from a save, opened, or transferred) is FROZEN so the search
        ///     cannot top it up with core loot; a never-touched container with a legacy table is seeded
        ///     from that table. A table-less container is left to the search's own core generation so both
        ///     paths use the same core seed. The store reference is the identity: a duplicate container id
        ///     can never seed somebody else's loot.
        /// </summary>
        internal static void SeedFirstAccessForSearch(ItemContainer store)
        {
            if (store == null)
            {
                return;
            }

            var active = ActiveList;
            for (var i = 0; i < active.Count; i++)
            {
                var container = active[i];
                if (container == null || !ReferenceEquals(container._store, store))
                {
                    continue;
                }

                if (container.HasGeneratedLoot || (container._store != null && container._store.Touched))
                {
                    container._hasGeneratedLoot = true;
                    container.FreezeGenerationRecord();
                    return;
                }

                if (container.HasLegacyTable)
                {
                    container.EnsureFirstAccess(container.LegacySeed, 1f);
                }

                return;
            }
        }

        /// <summary>
        ///     Marks a store that already has contents as generated without rolling anything, so
        ///     <see cref="ContainerSearch" /> sees a frozen record and cannot add core loot on top.
        /// </summary>
        private void FreezeGenerationRecord()
        {
            if (_store == null || _store.Generation != null)
            {
                return;
            }

            MarkGenerated(LegacySeed);
        }

        private void EnsureFirstAccess(int deterministicSeed, float rollMultiplier)
        {
            EnsureIdAndStore();
            if (HasGeneratedLoot || _store.Touched)
            {
                _hasGeneratedLoot = true;
                return;
            }

            if (lootTableSystem != null)
            {
                SeedFromLegacy(deterministicSeed, rollMultiplier);
                return;
            }

            SeedFromCore();
        }

        private void SeedFromLegacy(int deterministicSeed, float rollMultiplier)
        {
            var seed = deterministicSeed == 0 ? LegacySeed : deterministicSeed;
            var scaledRollCount = Mathf.Max(1, Mathf.RoundToInt(rollCount * Mathf.Max(1f, rollMultiplier)));
            var rolled = lootTableSystem.RollLoot(locationType, scaledRollCount, seed);
            for (var i = 0; i < rolled.Count; i++)
            {
                var stack = rolled[i];
                if (stack.item == null || stack.quantity <= 0)
                {
                    continue;
                }

                if (!InventoryRuntime.TryGetDef(stack.item.itemId, out var def))
                {
                    continue;
                }

                _store.TryAdd(def.Id, stack.quantity);
            }

            MarkGenerated(seed);
            CompleteGeneration();
        }

        private void SeedFromCore()
        {
            // The registry stores WorldSeed 0 for a legacy container, so this is the same context and
            // seed ContainerSearch builds for it; open-first and search-first therefore agree.
            var context = new LootRollContext(
                ContainerId,
                _kind,
                string.Empty,
                locationType.ToString(),
                string.Empty,
                StageAtPosition(),
                0,
                0u);
            var random = new InventoryRandom(ContainerLootGenerator.SeedFor(0u, ContainerId));
            ContainerLootGenerator.Generate(_store, in context, InventoryWorld.Tables, InventoryRuntime.Factory, random);
            CompleteGeneration();
        }

        /// <summary>Freezes generation without adding items; see the class remarks for why this exists.</summary>
        private void MarkGenerated(int seed)
        {
            var context = new LootRollContext(
                ContainerId,
                _kind,
                string.Empty,
                locationType.ToString(),
                string.Empty,
                StageAtPosition(),
                0,
                unchecked((uint)seed));
            ContainerLootGenerator.Generate(_store, in context, _emptyTables, null, null);
        }

        private void CompleteGeneration()
        {
            _hasGeneratedLoot = true;
            _projectedVersion = -1;
            SyncProjection();
            PublishLootGenerated();
        }

        private OutbreakStage StageAtPosition()
        {
            var source = InventorySeams.OutbreakStageSource;
            if (source == null)
            {
                return OutbreakStage.PreOutbreak;
            }

            var position = transform.position;
            return source.GetStage(new WorldPoint(position.x, position.y, position.z));
        }

        private static int DeriveLegacySeed(string containerId)
        {
            var raw = ContainerLootGenerator.SeedFor(0u, containerId);
            var folded = unchecked((int)(raw ^ (raw >> 32)));
            return folded == 0 ? 1 : folded;
        }
    }
}
