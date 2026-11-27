// Adds independently identifiable clutter objects to the generated furniture instance.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
        private static void PlaceSurfaceClutter(
            string roomType, int seed, IReadOnlyList<RoomPropModule> modules,
            in RoomPropPlacement placement, GameObject furniture, Transform house = null)
        {
            var props = RoomPropClutter.Select(roomType, placement.Prefab, seed, out var surface);
            if (props.IsEmpty)
                return;

            foreach (var module in modules)
            {
                if (module.Prefab != placement.Prefab)
                    continue;
                CreateSurfaceProps(furniture.transform, module, surface, props, house);
                return;
            }
        }

        private static void CreateSurfaceProps(
            Transform furniture, in RoomPropModule module, RoomPropClutter.Surface surface,
            System.ReadOnlySpan<RoomPropClutter.Prop> props, Transform house)
        {
            // shortcut: use standalone primitive visuals until a clutter asset and loot item are paired.
            foreach (var prop in props)
            {
                var instance = GameObject.CreatePrimitive(prop.Round ? PrimitiveType.Cylinder : PrimitiveType.Cube);
                instance.name = prop.Name;
                instance.transform.SetParent(furniture, false);
                instance.transform.SetPositionAndRotation(
                    furniture.position + furniture.rotation * RoomPropClutter.CentreOnSurface(module, surface, prop),
                    furniture.rotation * Quaternion.Euler(0f, surface.Facing, 0f));

                // The catalog dimensions are in metres, including on furniture with a scaled imported root.
                var scale = furniture.lossyScale;
                var meshHeight = prop.Round ? prop.Height * .5f : prop.Height;
                instance.transform.localScale = new Vector3(prop.Width / scale.x, meshHeight / scale.y,
                    prop.Depth / scale.z);
                ConfigureClutterPickup(instance, prop.Name, house);
            }
        }
    }
}
#endif
