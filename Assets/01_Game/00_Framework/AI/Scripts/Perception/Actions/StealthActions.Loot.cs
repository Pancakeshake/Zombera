// StealthActions — built-in pickpocket loot fallback. A registered IPickpocketLootSource replaces this entirely;
// otherwise a Unit victim loses one carried item, and a civilian gives 1-3 items off the configured pocket table.
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Inventory;
using Zombera.Perception;

namespace Zombera.AI.Perception.Actions
{
    public static partial class StealthActions
    {
        private static int GrantPickpocketLoot(
            Unit thief,
            Unit victim,
            int civilianId,
            int personId,
            int thievingLevel,
            Vector3 position)
        {
            if (thief == null || thief.Inventory == null) return 0;

            var personForSeed = personId >= 0 ? personId : civilianId;
            var seed = ThieveryModel.PocketSeed(personForSeed, CurrentWorldSeed);

            var source = _lootSource;
            if (source != null)
            {
                var request = new PickpocketLootRequest
                {
                    Thief = thief,
                    VictimOrNull = victim,
                    CivilianPersonId = personId,
                    ThievingLevel = thievingLevel,
                    Seed = seed,
                    Random = CurrentRandom,
                    Position = position
                };
                return source.TransferPickpocketLoot(in request);
            }

            var rng = new XorShiftPerceptionRandom(seed);
            return victim != null ? StealCarriedItem(thief, victim, rng) : RollPocketTable(thief, rng);
        }

        /// <summary>A Unit victim loses one random carried item instead of rolling a pocket table.</summary>
        private static int StealCarriedItem(Unit thief, Unit victim, IRandomSource rng)
        {
            var victimInventory = victim.Inventory;
            if (victimInventory == null || victimInventory.Items.Count == 0) return RollPocketTable(thief, rng);

            var index = (int)(rng.NextFloat01() * victimInventory.Items.Count);
            if (index >= victimInventory.Items.Count) index = victimInventory.Items.Count - 1;

            var item = victimInventory.Items[index].item;
            if (item == null) return 0;
            if (!victimInventory.RemoveItem(item, 1)) return 0;

            if (thief.Inventory.TryAddItem(item, 1)) return 1;

            // Too heavy to carry: the attempt still happened, but the item stays on the victim.
            victimInventory.TryAddItem(item, 1);
            return 0;
        }

        /// <summary>1-3 single items off the configured pocket table, each subject to the thief's weight limit.</summary>
        private static int RollPocketTable(Unit thief, IRandomSource rng)
        {
            var table = _pocketTable;
            if (table == null || table.Length == 0) return 0;

            var count = 1 + (int)(rng.NextFloat01() * 3f);
            var given = 0;
            for (var i = 0; i < count; i++)
            {
                var index = (int)(rng.NextFloat01() * table.Length);
                if (index >= table.Length) index = table.Length - 1;

                var item = table[index];
                if (item == null) continue;
                if (thief.Inventory.TryAddItem(item, 1)) given++;
            }

            return given;
        }
    }
}
