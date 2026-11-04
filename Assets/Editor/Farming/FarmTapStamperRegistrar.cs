#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Inventory;
using Zombera.Inventory.Farming;
using Zombera.Interiors;
using Zombera.Needs;
using Zombera.World.City.Interiors;

namespace Zombera.Editor
{
    /// <summary>
    ///     Registers the sink tap stamper at domain load. One tap per prop group: an existing host on the
    ///     prop, an ancestor, a descendant or a sibling inside the same fitted run is left alone.
    /// </summary>
    [InitializeOnLoad]
    public static class FarmTapStamperRegistrar
    {
        private const float HouseSearchRadiusM = 10f;

        static FarmTapStamperRegistrar()
        {
            HousePropTagStamper.RegisterExtraStamper(Stamp);
        }

        private static void Stamp(GameObject prop, HousePropTag tag)
        {
            if (prop == null || tag == null)
            {
                return;
            }

            if (!SinkTapTable.ShouldTap(prop.name, tag.Role))
            {
                return;
            }

            var houseKey = ResolveHouseKey(prop.transform);
            var existing = prop.GetComponent<FoundTapHost>();
            if (existing != null)
            {
                existing.Configure(houseKey);
                return;
            }

            if (string.IsNullOrEmpty(houseKey) || HasTapInPropGroup(prop.transform))
            {
                return;
            }

            prop.AddComponent<FoundTapHost>().Configure(houseKey);
        }

        private static string ResolveHouseKey(Transform prop)
        {
            var key = HouseKeyLookup.At(prop.position, HouseSearchRadiusM);
            if (!string.IsNullOrEmpty(key))
            {
                return key;
            }

            // A bake runs against prefab instances, where the registry is not live yet. The house's
            // own identity can still produce the same stable key without registering anything.
            for (var current = prop; current != null; current = current.parent)
            {
                var identity = current.GetComponent<HouseIdentity>();
                if (identity != null)
                {
                    return HouseOwnershipStore.BuildStableKey(identity.CreateInstance());
                }
            }

            return string.Empty;
        }

        private static bool HasTapInPropGroup(Transform prop)
        {
            if (prop == null)
            {
                return false;
            }

            if (prop.GetComponentInChildren<FoundTapHost>(true) != null)
            {
                return true;
            }

            for (var current = prop.parent; current != null; current = current.parent)
            {
                if (current.GetComponent<FoundTapHost>() != null)
                {
                    return true;
                }

                // A fitted run or a tagged prop owns its children as ONE prop. Everything else (a room
                // folder) owns independent props, so a sibling there is a different sink and gets its own tap.
                if (current.GetComponent<RoomLayoutSet>() == null && current.GetComponent<HousePropTag>() == null)
                {
                    continue;
                }

                return current.GetComponentInChildren<FoundTapHost>(true) != null;
            }

            return false;
        }
    }
}
#endif
