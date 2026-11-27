// Pairs the generated placeholder visual with its inventory item where the shared catalog has a match.
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using Zombera.Inventory;
using System.Text.RegularExpressions;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
        private const string ItemFolder = "Assets/02_Shared/ScriptableObjects/Items/";
        private const string MaterialsFolder = "Crafting/Materials/";

        private static void ConfigureClutterPickup(GameObject visual, string prop, Transform house)
        {
            var path = prop switch
            {
                "Mug" => "clutter_mug",
                "Crushed can" => MaterialsFolder + "mat_can",
                "Loose papers" or "Packing paper" => MaterialsFolder + "mat_paper",
                "Shop rags" or "Dropped towel" or "Folded clothes" or "Loose socks" => MaterialsFolder + "mat_cloth",
                _ => "Clutter/clutter_" + Regex.Replace(prop.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_'),
            };
            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(ItemFolder + path + ".asset");
            var collider = visual.GetComponent<Collider>();
            if (item == null)
            {
                Debug.LogWarning($"[RoomProps] No item definition for '{prop}' at {ItemFolder}{path}.asset.");
                Object.DestroyImmediate(collider);
                return;
            }

            collider.isTrigger = true;
            Vector3? local = house == null ? null : house.InverseTransformPoint(visual.transform.position);
            visual.AddComponent<ItemPickup>().ConfigureGeneratedClutter(item, local);
        }
    }
}
#endif
