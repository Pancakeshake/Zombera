#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static bool TryNormalizeLayoutSizes(
            float[] source, float grid, string field, out float[] sizes, out string error)
        {
            sizes = null;
            error = null;
            if (source == null || source.Length == 0)
            {
                error = field + ": at least one size is required";
                return false;
            }

            var copy = new float[source.Length];
            for (var i = 0; i < source.Length; i++)
            {
                var size = source[i];
                var units = size / grid;
                if (size <= 0f || Math.Abs(units - Math.Round(units)) > 1e-4)
                {
                    error = field + "[" + i + "]: " + size + " is not a positive multiple of grid " + grid;
                    return false;
                }

                copy[i] = size;
            }

            Array.Sort(copy);
            Array.Reverse(copy);
            sizes = copy;
            return true;
        }

        private static bool TryNormalizeLayoutLengths(
            float[] source, string field, out float[] sizes, out string error)
        {
            sizes = null;
            error = null;
            if (source == null || source.Length == 0)
            {
                error = field + ": at least one length is required";
                return false;
            }

            var copy = new float[source.Length];
            for (var i = 0; i < source.Length; i++)
            {
                if (source[i] <= 0f)
                {
                    error = field + "[" + i + "]: " + source[i] + " is not positive";
                    return false;
                }

                copy[i] = source[i];
            }

            Array.Sort(copy);
            Array.Reverse(copy);
            sizes = copy;
            return true;
        }
    }

    public sealed partial class GeneratorSettings
    {
        /// <summary>Optional layout JSON. Empty keeps the 3 m generator path byte-for-byte unchanged.</summary>
        public string LayoutJsonPath = string.Empty;

        /// <summary>Theoretical kit folder; ids are resolved as &lt;folder&gt;/&lt;id&gt;.prefab.</summary>
        public string LayoutKitFolder = "Assets/02_Shared/Prefabs/Building/Layout_Kit";

        /// <summary>Wall piece widths in metres; sorted longest first by the plan.</summary>
        public float[] LayoutWallWidths = { 3f, 2f, 1.5f, 1f, 0.5f };

        /// <summary>Floor tile widths/depths in metres; sorted longest first by the plan.</summary>
        public float[] LayoutFloorSizes = { 3f, 2f, 1.5f, 1f, 0.5f };

        /// <summary>Roof panel plan sizes along the eave × up the slope (metres).</summary>
        public float[] LayoutRoofPanelSizes = { 3f, 2f, 1.5f, 1f, 0.5f };

        /// <summary>Roof trim piece lengths in metres; sorted longest first by the plan.</summary>
        public float[] LayoutTrimLengths = { 3f, 2f, 1.5f, 1f, 0.5f };

        /// <summary>Shortest trim piece in metres; every run remainder snaps to a standard length.</summary>
        public float LayoutTrimMinPiece = 0.25f;

        /// <summary>Shortest roof-cut plan extent (metres); a smaller piece merges into a same-plane neighbour.</summary>
        public float LayoutRoofCutMinPiece = 0.25f;

        /// <summary>Roof slab thickness along its normal (metres).</summary>
        public float LayoutRoofThickness = 0.1f;

        /// <summary>Foundation top above ground when the layout has no <c>foundation</c> field (metres).</summary>
        public float LayoutFoundationHeight = 0.5f;

        /// <summary>Guard-rail height at a floor hole (metres).</summary>
        public float LayoutGuardHeight = 0.9f;

        /// <summary>Porch post section, square (metres).</summary>
        public float LayoutPostSize = 0.15f;

        /// <summary>Porch rail height above the deck (metres).</summary>
        public float LayoutPorchRailHeight = 0.9f;

        /// <summary>Largest step riser; porch step count is ceil(foundation / this) (metres).</summary>
        public float LayoutMaxRiser = 0.18f;

        /// <summary>Window sill above the level floor (metres); a layout opening's sill overrides it.</summary>
        public float LayoutWindowSill = 0.9f;

        /// <summary>Window head above the level floor (metres).</summary>
        public float LayoutWindowHead = 2.1f;

        /// <summary>Door head above the level floor (metres).</summary>
        public float LayoutDoorHead = 2.1f;

        /// <summary>Arch head above the level floor (metres).</summary>
        public float LayoutArchHead = 2.4f;

        /// <summary>Storefront glass bottom above the level floor (metres); a layout opening overrides it.</summary>
        public float LayoutStorefrontSill = 0.0f;

        /// <summary>Storefront glass top above the level floor (metres).</summary>
        public float LayoutStorefrontHead = 3.0f;

        /// <summary>Preferred storefront glazing panel width (metres).</summary>
        public float LayoutStorefrontBay = 1.5f;

        /// <summary>Canopy slab depth (metres); a canopy's <c>thickness</c> overrides it.</summary>
        public float LayoutCanopyThickness = 0.3f;

        /// <summary>Sign band panel thickness, proud of the wall face (metres).</summary>
        public float LayoutSignBandThickness = 0.1f;

        [NonSerialized] internal ModularSingleLevelHouseGeneratorTool.LayoutPlan LayoutPlan;
    }
}
#endif
