#if UNITY_EDITOR
// C4 editor registrar: hooks one extra HousePropTagStamper pass so every prop whose prefab name matches
// FoundStationTable also carries a FoundStationHost with the same prop index the HousePropTag got. The
// hook only fires while a bake/placement tool is stamping, and Configure is idempotent, so a re-bake does
// not add a second component.
using System;
using UnityEditor;
using UnityEngine;
using Zombera.Crafting;
using Zombera.Gameplay;
using Zombera.Inventory;

namespace Zombera.Editor
{
    [InitializeOnLoad]
    public static class FoundStationRegistrar
    {
        private static bool _registered;

        static FoundStationRegistrar()
        {
            Register();
        }

        /// <summary>Registers the stamp hook once per domain. Safe to call again.</summary>
        public static void Register()
        {
            if (_registered)
            {
                return;
            }

            _registered = true;
            HousePropTagStamper.RegisterExtraStamper(StampFoundStation);
        }

        private static void StampFoundStation(GameObject prop, HousePropTag tag)
        {
            if (prop == null || tag == null)
            {
                return;
            }

            string stationTypeId;
            int tier;
            if (!FoundStationTable.TryMatch(CleanName(prop.name), out stationTypeId, out tier))
            {
                return;
            }

            var host = prop.GetComponent<FoundStationHost>();
            if (host == null)
            {
                host = prop.AddComponent<FoundStationHost>();
            }

            host.Configure(stationTypeId, tier, HouseKeyOf(prop), tag.PropIndex);
        }

        /// <summary>
        ///     Baked fallback only: the runtime host prefers the parent house's live stable save key. Keeping
        ///     this deterministic makes a second bake write identical bytes.
        /// </summary>
        private static string HouseKeyOf(GameObject prop)
        {
            var root = prop.transform.root;
            return root != null ? "baked:" + CleanName(root.name) : string.Empty;
        }

        private static string CleanName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            const string cloneSuffix = "(Clone)";
            return name.EndsWith(cloneSuffix, StringComparison.Ordinal)
                ? name.Substring(0, name.Length - cloneSuffix.Length).TrimEnd()
                : name;
        }
    }
}
#endif
