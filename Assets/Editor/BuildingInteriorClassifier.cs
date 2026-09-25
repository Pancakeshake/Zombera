#if UNITY_EDITOR
// BuildingInteriorClassifier.cs
// Decides whether a piece of an assembled building is INTERIOR (culled at distance, so a distant building
// is a hollow shell) or SHELL (always drawn). Consumed by the proxy baker at bake time.
//
// WHY THE HIERARCHY AND NOT THE MATERIALS. The generator already emits a semantic hierarchy, verified on a
// freshly generated Residential_1_Bedroom_3x3:
//
//   Floors/Ground Floor/Floor_L0_0_0/SM_Floor          <- INTERIOR
//   Floors/Ground Floor/Foundation_L0_0_0/SM_Foundation <- SHELL
//   Ceilings/Ground Floor/Ceiling_Bedroom_L0_0_0/SM_Floor      <- INTERIOR
//   Walls/External/Wall_L0_00_Wall/SM_Wall                     <- SHELL
//   Walls/Internal/IntWall_1_2_00/SM_Wall                      <- INTERIOR
//   Walls/Internal/IntWall_Door_0_3/Door                       <- INTERIOR
//   Walls/External/Wall_L0_08_Door/Door                        <- SHELL
//   Stairs/...   Roof/...                                      <- SHELL
//
// Materials CANNOT make that split: SM_Floor carries both the interior floor slabs and the interior
// ceilings, and Door_3_Milk is used by an interior door and an exterior door alike. The hierarchy
// separates them exactly, and the two cases the naive reading gets wrong - Foundation_* sitting INSIDE the
// Floors group, and Walls splitting into External/Internal - are both name-level, not group-level.
//
// A material fallback runs only for prefabs that have none of these groups (older hand-authored or legacy
// sets), so the split degrades to no-split rather than to guessing on a generated building.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Classifies building parts as interior (cullable at distance) or shell.</summary>
    internal static class BuildingInteriorClassifier
    {
        /// <summary>Group whose whole subtree is interior (ceiling tiles).</summary>
        private const string CeilingsGroup = "Ceilings";

        /// <summary>Parent/child pair marking interior walls and the doors inside them.</summary>
        private const string WallsGroup = "Walls";
        private const string InternalGroup = "Internal";

        /// <summary>Prefix of the interior floor-slab wrapper, e.g. Floor_L0_0_0. Foundation_* is SHELL.</summary>
        private const string FloorSlabPrefix = "Floor_";

        /// <summary>
        ///     Substrings marking a material as interior, used ONLY as a fallback for prefabs that have no
        ///     recognisable generator groups. Deliberately conservative: a wrongly-culled surface is a hole
        ///     in the building, which is far worse than a few extra draws.
        /// </summary>
        private static readonly string[] FallbackInteriorMaterialKeywords =
        {
            "linoleum", "interior", "plaster", "carpet", "ceiling", "grid", "wallpaper", "laminate",
            "wood_floor", "floor_tile"
        };

        /// <summary>
        ///     True when <paramref name="node"/> belongs to the interior of the building it sits in.
        ///     Walks up the chain because the renderer (SM_Floor, Door) is a child of the object that carries
        ///     the meaning (Floor_L0_0_0, IntWall_Door_0_3).
        /// </summary>
        internal static bool IsInterior(Transform node)
        {
            if (node == null)
                return false;

            for (var current = node; current != null; current = current.parent)
            {
                var name = current.name;

                if (string.Equals(name, CeilingsGroup, System.StringComparison.OrdinalIgnoreCase))
                    return true;

                if (string.Equals(name, InternalGroup, System.StringComparison.OrdinalIgnoreCase) &&
                    current.parent != null &&
                    string.Equals(current.parent.name, WallsGroup, System.StringComparison.OrdinalIgnoreCase))
                    return true;

                if (name.StartsWith(FloorSlabPrefix, System.StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     True when the prefab uses the generator's group naming at all. When false, the caller should
        ///     fall back to <see cref="IsInteriorMaterial"/> instead of treating everything as shell.
        /// </summary>
        internal static bool UsesGeneratorGroups(Transform root)
        {
            if (root == null)
                return false;

            for (var i = 0; i < root.childCount; i++)
            {
                var name = root.GetChild(i).name;
                if (string.Equals(name, CeilingsGroup, System.StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, WallsGroup, System.StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "Floors", System.StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>Fallback for prefabs with no generator groups. See the keyword list's note.</summary>
        internal static bool IsInteriorMaterial(Material material)
        {
            if (material == null || string.IsNullOrEmpty(material.name))
                return false;

            for (var i = 0; i < FallbackInteriorMaterialKeywords.Length; i++)
                if (material.name.IndexOf(FallbackInteriorMaterialKeywords[i],
                        System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;

            return false;
        }

        /// <summary>The fallback keyword list, for reporting what the classifier would treat as interior.</summary>
        internal static IReadOnlyList<string> FallbackKeywords => FallbackInteriorMaterialKeywords;
    }
}
#endif
