#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private const float LayoutCeilingThickness = 0.05f;

        private static void PlaceLayoutFloors(
            LayoutLevelPlan level, LayoutPlan plan, Dictionary<string, GameObject> kit,
            Transform floorsParent, Transform ceilingsParent)
        {
            foreach (var tile in level.FloorTiles)
            {
                var go = InstantiateLayoutPiece(kit, tile.Key, floorsParent);
                if (go == null)
                    continue;
                go.name = "Floor_" + F(tile.X) + "_" + F(tile.Z) + "_" + F(tile.Width);
                go.transform.localPosition = new Vector3(
                    tile.X + tile.Width * 0.5f,
                    level.SurfaceY - FloorSlabTopAboveRoot,
                    tile.Z + tile.Depth * 0.5f);
                go.transform.localRotation = Quaternion.identity;
            }

            foreach (var tile in level.CeilingTiles)
            {
                var go = InstantiateLayoutPiece(kit, tile.Key, ceilingsParent);
                if (go == null)
                    continue;
                go.name = "Ceiling_" + F(tile.X) + "_" + F(tile.Z) + "_" + F(tile.Width);
                go.transform.localPosition = new Vector3(
                    tile.X + tile.Width * 0.5f,
                    tile.Y,
                    tile.Z + tile.Depth * 0.5f);
                go.transform.localRotation = Quaternion.identity;
            }
        }

        private static GameObject InstantiateLayoutPiece(
            Dictionary<string, GameObject> kit, string key, Transform parent)
        {
            if (!kit.TryGetValue(key, out var prefab) || prefab == null)
                return null;
            return PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
        }
    }
}
#endif
