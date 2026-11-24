#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     Builds and saves the layout shell. Called only when the plan came from a layout file;
        ///     the 3 m <see cref="BuildHierarchyAndSavePrefab"/> body is untouched.
        /// </summary>
        private static string BuildLayoutHierarchyAndSavePrefab(GenerationContext context)
        {
            var plan = context.Settings != null ? context.Settings.LayoutPlan : null;
            if (plan == null)
            {
                Debug.LogError("[ModularSingleLevelHouseGeneratorTool] layout build without a layout plan");
                return null;
            }

            if (!TryLoadLayoutKit(plan, context.Settings.LayoutKitFolder, out var kit, out var error))
                return FailGeneration(error);

            var root = new GameObject(context.AssetFileName);
            try
            {
                foreach (var level in plan.Levels)
                {
                    var levelRoot = new GameObject("Level" + level.Level);
                    levelRoot.transform.SetParent(root.transform, false);

                    var walls = new GameObject("Walls");
                    walls.transform.SetParent(levelRoot.transform, false);
                    var exterior = new GameObject("Exterior");
                    exterior.transform.SetParent(walls.transform, false);
                    var interior = new GameObject("Interior");
                    interior.transform.SetParent(walls.transform, false);
                    PlaceLayoutWalls(level, plan, kit, exterior.transform, interior.transform);

                    var floors = new GameObject("Floors");
                    floors.transform.SetParent(levelRoot.transform, false);
                    var ceilings = new GameObject("Ceilings");
                    ceilings.transform.SetParent(levelRoot.transform, false);
                    PlaceLayoutFloors(level, plan, kit, floors.transform, ceilings.transform);
                }

                PlaceLayoutShell(plan, kit, root.transform);
                ApplyRoofCorrections(root, plan);
                if (plan.SkippedWallGaps.Count > 0)
                    Debug.LogWarning("[ModularSingleLevelHouseGeneratorTool] wall gaps under 1 cm " +
                                     "not filled (" + plan.SkippedWallGaps.Count + "):\n- " +
                                     string.Join("\n- ", plan.SkippedWallGaps));
                PrefabUtility.SaveAsPrefabAsset(root, context.AssetPath);
                return context.AssetPath;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void PlaceLayoutShell(
            LayoutPlan plan, Dictionary<string, GameObject> kit, Transform root)
        {
            var groups = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (var placement in plan.ShellPieces)
            {
                var parent = LayoutShellGroup(root, groups, placement.Group);
                var go = InstantiateLayoutPiece(kit, placement.Key, parent);
                if (go == null)
                    continue;
                go.name = placement.Name;
                go.transform.localPosition = placement.Position;
                go.transform.localRotation = placement.Rotation;
                go.transform.localScale = placement.Scale;
            }
        }

        private static Transform LayoutShellGroup(
            Transform root, Dictionary<string, Transform> groups, string path)
        {
            if (groups.TryGetValue(path, out var cached))
                return cached;
            var slash = path.LastIndexOf('/');
            var parent = slash < 0 ? root : LayoutShellGroup(root, groups, path.Substring(0, slash));
            var go = new GameObject(slash < 0 ? path : path.Substring(slash + 1));
            go.transform.SetParent(parent, false);
            groups[path] = go.transform;
            return go.transform;
        }

        private static void PlaceLayoutWalls(
            LayoutLevelPlan level, LayoutPlan plan, Dictionary<string, GameObject> kit,
            Transform exteriorParent, Transform interiorParent)
        {
            foreach (var run in level.Runs)
            {
                var parent = run.Exterior ? exteriorParent : interiorParent;
                foreach (var piece in run.Pieces)
                {
                    if (!kit.TryGetValue(piece.Key, out var prefab) || prefab == null)
                        continue;
                    var go = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
                    if (go == null)
                        continue;
                    go.name = LayoutWallName(run, piece);
                    go.transform.localPosition = LayoutWallPosition(level, run, piece);
                    go.transform.localRotation = run.Axis == "x"
                        ? Quaternion.identity
                        : Quaternion.Euler(0f, -90f, 0f);
                }
            }
        }

        private static Vector3 LayoutWallPosition(LayoutLevelPlan level, LayoutRunPlan run, LayoutPiecePlan piece) =>
            run.Axis == "x"
                ? new Vector3(piece.Start + piece.Width * 0.5f, level.SurfaceY + piece.Bottom, run.Line)
                : new Vector3(run.Line, level.SurfaceY + piece.Bottom, piece.Start + piece.Width * 0.5f);

        private static string LayoutWallName(LayoutRunPlan run, LayoutPiecePlan piece)
        {
            var prefix = piece.Prefix == "wall_ext" ? "Wall_Ext" :
                piece.Prefix == "wall_int" ? "Wall_Int" :
                piece.Prefix == "window" ? "Window" :
                piece.Prefix == "arch" ? "Arch" :
                piece.Prefix == "storefront" ? "Storefront" :
                piece.Prefix == "storefront_door" ? "StorefrontDoor" :
                piece.Prefix == "storefront_transom" ? "StorefrontTransom" : "Door";
            var suffix = string.IsNullOrEmpty(piece.Suffix) ? string.Empty : "_" + piece.Suffix;
            return prefix + "_" + run.Axis + "_" +
                   F(run.Line) + "_" + F(piece.Start) + "_" + F(piece.Width) + "_y" +
                   F(piece.Bottom) + suffix;
        }

        private static string F(float value)
        {
            var text = value.ToString("0.###", CultureInfo.InvariantCulture);
            return (text == "-0" ? "0" : text).Replace('-', 'n');
        }
    }
}
#endif
