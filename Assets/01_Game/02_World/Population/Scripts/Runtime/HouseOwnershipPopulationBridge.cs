// HouseOwnershipPopulationBridge.cs — STAGED, COPIED ONLY AFTER house-interior's ownership API is applied.
// (tools/offline/population-apply/Runtime → A:\Zombera\Assets\01_Game\02_World\Population\Scripts\Runtime\)
//
// Scope: the ONE file that talks to Zombera.Interiors' ownership API. It is kept out of the worktree's Assets/
// because that API (HouseOwner, HouseRegistry.IsOwned/GetOwner/TryGetPlayerHome/OwnerChanged) is not in
// A:\Zombera yet, so this file cannot compile there. The population host only sees
// IPopulationOwnershipSource, so installing this bridge is the whole apply step.
//
// Contract it implements (names fixed by the house-interior task):
//   namespace Zombera.Interiors
//   enum HouseOwner { None, Player, Faction }
//   HouseRegistry.IsOwned(int houseId)                 // owner != None
//   HouseRegistry.GetOwner(int houseId)
//   HouseRegistry.TryGetPlayerHome(out int houseId)
//   event HouseRegistry.OwnerChanged(int houseId, HouseOwner owner)
//
// Seed time: the host asks IsOwned for every HouseRecord before generation, so an already-owned house gets no
// NPC family. Late time: OwnerChanged is forwarded as the host's ownership event; the host queues it and
// applies it on the next zone-driver step. Dispose unsubscribes, as the event is static.

using System;
using System.Globalization;
using UnityEngine;
using Zombera.Interiors;

namespace Zombera.World.Population
{
    /// <summary>Bridges <see cref="HouseRegistry" /> ownership into the population host.</summary>
    public sealed class HouseOwnershipPopulationBridge : IPopulationOwnershipSource, IDisposable
    {
        private const string RegisteredPrefix = "house-";

        public HouseOwnershipPopulationBridge()
        {
            HouseRegistry.OwnerChanged += OnOwnerChanged;
        }

        public event Action<string, bool> OwnershipChanged;

        public bool IsOwned(string houseRecordId)
        {
            return TryParseRegisteredId(houseRecordId, out var houseId) && HouseRegistry.IsOwned(houseId);
        }

        public void Dispose()
        {
            HouseRegistry.OwnerChanged -= OnOwnerChanged;
        }

        private void OnOwnerChanged(int houseId, HouseOwner owner)
        {
            var handler = OwnershipChanged;
            if (handler == null || houseId == 0) return;
            handler(RegisteredPrefix + houseId.ToString(CultureInfo.InvariantCulture), owner != HouseOwner.None);
        }

        /// <summary>
        ///     HouseRegistryPopulationSource names a registered record <c>house-&lt;id&gt;</c>; anything else
        ///     (unregistered lots, workplaces with no registry id) is never owned.
        /// </summary>
        private static bool TryParseRegisteredId(string houseRecordId, out int houseId)
        {
            houseId = 0;
            if (string.IsNullOrEmpty(houseRecordId)
                || !houseRecordId.StartsWith(RegisteredPrefix, StringComparison.Ordinal)) return false;
            return int.TryParse(houseRecordId.Substring(RegisteredPrefix.Length), NumberStyles.Integer,
                       CultureInfo.InvariantCulture, out houseId)
                   && houseId != 0;
        }
    }

    /// <summary>Installs the bridge before the population host polls for houses.</summary>
    public static class HouseOwnershipPopulationBridgeRegistration
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            PopulationOwnershipSources.Register(new HouseOwnershipPopulationBridge());
        }
    }
}
