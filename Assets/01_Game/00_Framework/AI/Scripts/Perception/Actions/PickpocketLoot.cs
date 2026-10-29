// Pickpocket loot seam (revised, supersedes the earlier int-returning shape): Inventory or Money Trade registers
// ONE implementation; the built-in pocket-table fallback stays for a session without either.
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.AI.Perception.Actions
{
    /// <summary>Everything a loot source needs for one successful pickpocket.</summary>
    public struct PickpocketLootRequest
    {
        public Unit Thief;
        public Unit VictimOrNull;
        public int CivilianPersonId;
        public int ThievingLevel;
        public uint Seed;
        public IRandomSource Random;
        public Vector3 Position;
    }

    /// <summary>Transfers loot and returns how many items the thief received.</summary>
    public interface IPickpocketLootSource
    {
        int TransferPickpocketLoot(in PickpocketLootRequest request);
    }
}
