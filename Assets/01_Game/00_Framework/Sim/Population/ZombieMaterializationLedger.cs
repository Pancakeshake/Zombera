// ZombieMaterializationLedger.cs - O5: the Unity-free cap and id bookkeeping shared by ZombieManager,
// ZombiePopulationMaterializer and the legacy RegionZombieMaterializer route. The callers report the
// live body count they already track (ZombieManager.ActiveZombieCount); this file only decides.
using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>The one zombie ceiling every spawn route asks before a body appears.</summary>
    public static class ZombieCap
    {
        /// <summary>Ceiling supplied by MaterializationBudget for all serialized and ramped budgets.</summary>
        public static int HardCap { get; private set; } = MaterializationBudget.Fallback;

        public static void Configure(int cap) => HardCap = Math.Clamp(cap, MaterializationBudget.OverrideMin, MaterializationBudget.Ceiling);

        public static int ClampBudget(int budget) => Math.Clamp(budget, 0, HardCap);

        /// <summary>O6b: the ambient ramp tops out at the active cap; a serialized ceiling below it still wins.</summary>
        public static int RampCeiling(int baseBudget, int serializedCeiling) => Math.Max(baseBudget, Math.Min(serializedCeiling, HardCap));

        /// <summary>How many of <paramref name="wanted"/> new bodies fit under the budget and the hard cap.</summary>
        public static int Grant(int active, int wanted, int budget) =>
            Math.Max(0, Math.Min(Math.Max(0, wanted), ClampBudget(budget) - Math.Max(0, active)));
    }

    /// <summary>Global person id -> its one live body. A person with a live body is never materialized again.</summary>
    public sealed class ZombieMaterializationLedger<TBody> where TBody : class
    {
        private readonly Dictionary<int, TBody> _live = new();

        public int Count => _live.Count;

        public bool TryGet(int personId, out TBody body) => _live.TryGetValue(personId, out body);

        /// <summary>True when <paramref name="personId"/> has no live body and one more body fits under the cap.</summary>
        public bool CanMaterialize(int personId, int active) =>
            personId >= 0 && !_live.ContainsKey(personId) && ZombieCap.Grant(active, 1, ZombieCap.HardCap) == 1;

        /// <summary>Records the body. Refuses (false) a second body for a person that already has one.</summary>
        public bool MarkLive(int personId, TBody body) => personId >= 0 && body != null && _live.TryAdd(personId, body);

        public bool Release(int personId) => _live.Remove(personId);

        /// <summary>Releases only when <paramref name="body"/> is the one recorded, so a recycled body cannot free a newer one.</summary>
        public bool Release(int personId, TBody body) =>
            _live.TryGetValue(personId, out var live) && ReferenceEquals(live, body) && _live.Remove(personId);

        public void Clear() => _live.Clear();
    }
}
