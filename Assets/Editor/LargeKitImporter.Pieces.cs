// LargeKitImporter.Pieces.cs
//
// The 50-part table for tiers 1-3 and the 13 shared surfaces the kit uses.
// Counts are 14 / 21 / 15, matching parts_tier1.py, parts_tier2.py and
// parts_tier3.py PARTS.
//
// IDENTITY is copied from the nearest shipped prefab, named before each group:
//   Window.prefab     category Wall    wallType Window  maxHealth 100
//   Wall.prefab       category Wall    wallType Full    maxHealth 150
//   Doorway.prefab    category Wall    wallType Door    maxHealth 150
//   Floor.prefab      category Floor   wallType Full    maxHealth 200
//   Front_Stairs.prefab category Utility wallType Full  maxHealth 120
//   Roof_Panel.prefab category Roof    wallType Full    maxHealth 150
// Other has no prefab of its own; it copies Wall's wallType/health and overrides
// only the category, which is what the brief asks for.
//
// PIVOTX / BASEY are the local bounds each part is authored around. They are 0
// for normal base-centred parts, and non-zero only where parts_tier*.py says so
// (corner pivots, base_z offsets). Re-anchoring targets these values.

#if UNITY_EDITOR
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    public static partial class LargeKitImporter
    {
        /// <summary>
        ///     One shared surface material. Values are copied from kit_conventions.py
        ///     MATERIALS and the tier EXTRA_MATERIALS with one conversion: Blender
        ///     authors ROUGHNESS and URP wants SMOOTHNESS, so smoothness = 1 - roughness.
        /// </summary>
        private readonly struct Slot
        {
            public readonly string Name;
            public readonly Color Colour;
            public readonly float Metallic;
            public readonly float Smoothness;
            public readonly bool Transparent;

            public Slot(string name, float r, float g, float b, float metallic,
                float smoothness, float alpha = 1f)
            {
                Name = name;
                Colour = new Color(r, g, b, alpha);
                Metallic = metallic;
                Smoothness = smoothness;
                Transparent = alpha < 1f;
            }
        }

        /// <summary>
        ///     Base surfaces in kit_conventions.py order, then tier 2's Rubber and tier
        ///     3's Slate, Timber, Rebar, FasciaRed and Hoarding. Matching is by name,
        ///     never position: each part assigns slots in its own order.
        /// </summary>
        private static readonly Slot[] Slots =
        {
            new("M_LargeKit_Exterior", 0.55f, 0.54f, 0.52f, 0.00f, 0.15f),
            new("M_LargeKit_Interior", 0.80f, 0.78f, 0.74f, 0.00f, 0.10f),
            new("M_LargeKit_Concrete", 0.62f, 0.61f, 0.58f, 0.00f, 0.05f),
            new("M_LargeKit_Steel", 0.62f, 0.64f, 0.66f, 0.80f, 0.55f),
            new("M_LargeKit_DarkMetal", 0.12f, 0.12f, 0.13f, 0.60f, 0.50f),
            new("M_LargeKit_DoorPaint", 0.30f, 0.36f, 0.42f, 0.00f, 0.40f),
            new("M_LargeKit_Glass", 0.55f, 0.68f, 0.72f, 0.00f, 0.95f, 0.35f),
            new("M_LargeKit_Rubber", 0.05f, 0.05f, 0.05f, 0.00f, 0.10f),
            new("M_LargeKit_Slate", 0.22f, 0.24f, 0.27f, 0.00f, 0.30f),
            new("M_LargeKit_Timber", 0.55f, 0.42f, 0.25f, 0.00f, 0.20f),
            new("M_LargeKit_Rebar", 0.35f, 0.22f, 0.15f, 0.50f, 0.30f),
            new("M_LargeKit_FasciaRed", 0.70f, 0.10f, 0.08f, 0.00f, 0.50f),
            new("M_LargeKit_Hoarding", 0.15f, 0.30f, 0.20f, 0.00f, 0.20f),
        };

        /// <summary>
        ///     BuildPiece identity, authored pivot and tier for one part.
        ///
        ///     PivotX / BaseY are the local bounds the piece is authored around: 0 for
        ///     every base-centred piece, the outside-corner bounds centre for the two
        ///     corner pieces, and the declared base_z for the coping, dock leveller and
        ///     pitched roof.
        /// </summary>
        private readonly struct Piece
        {
            public readonly int Tier;
            public readonly string Name;
            public readonly BuildPieceCategory Category;
            public readonly WallPieceType WallType;
            public readonly float Health;
            public readonly float PivotX;
            public readonly float BaseY;

            public Piece(int tier, string name, BuildPieceCategory category,
                WallPieceType wallType, float health, float pivotX = 0f,
                float baseY = 0f)
            {
                Tier = tier;
                Name = name;
                Category = category;
                WallType = wallType;
                Health = health;
                PivotX = pivotX;
                BaseY = baseY;
            }
        }

        private static readonly Piece[] Pieces =
        {
            // ---------------------------------------------------------------- tier 1

            // Doorway.prefab: category Wall (0), wallType Door (2), maxHealth 150.
            new(1, "RollerDoor_3m", BuildPieceCategory.Wall, WallPieceType.Door, 150f),
            new(1, "RollerDoor_4_5m", BuildPieceCategory.Wall, WallPieceType.Door, 150f),

            // Wall.prefab: category Wall (0), wallType Full (0), maxHealth 150.
            new(1, "Parapet_Straight_3m", BuildPieceCategory.Wall, WallPieceType.Full, 150f),
            new(1, "Parapet_EndCap", BuildPieceCategory.Wall, WallPieceType.Full, 150f),
            // The corner's pivot is the outside corner, not its bounds centre.
            new(1, "Parapet_Corner", BuildPieceCategory.Wall, WallPieceType.Full, 150f,
                pivotX: -0.25f),
            // Coping is Other; wallType/health still come from Wall.prefab.
            // base_z=-0.02 is its authored drip lip.
            new(1, "Parapet_Coping_3m", BuildPieceCategory.Other, WallPieceType.Full, 150f,
                baseY: -0.02f),

            // Doorway.prefab: category Wall (0), wallType Door (2), maxHealth 150.
            new(1, "Door_DoubleGlass_3m", BuildPieceCategory.Wall, WallPieceType.Door, 150f),
            new(1, "Door_SingleSolid_3m", BuildPieceCategory.Wall, WallPieceType.Door, 150f),

            // Front_Stairs.prefab: category Utility (3), wallType Full (0), maxHealth 120.
            new(1, "StairCore_DogLeg_3m", BuildPieceCategory.Utility, WallPieceType.Full, 120f),

            // Floor.prefab: category Floor (1), wallType Full (0), maxHealth 200.
            new(1, "FloorSlab_Stairwell_3x6", BuildPieceCategory.Floor, WallPieceType.Full, 200f),

            // Wall.prefab: category Wall (0), wallType Full (0), maxHealth 150.
            new(1, "LiftShaft_Wall_3m", BuildPieceCategory.Wall, WallPieceType.Full, 150f),
            // Doorway.prefab: category Wall (0), wallType Door (2), maxHealth 150.
            new(1, "LiftShaft_DoorWall_3m", BuildPieceCategory.Wall, WallPieceType.Door, 150f),

            // Wall.prefab: category Wall (0), wallType Full (0), maxHealth 150.
            new(1, "Partition_3m", BuildPieceCategory.Wall, WallPieceType.Full, 150f),
            // Doorway.prefab: category Wall (0), wallType Door (2), maxHealth 150.
            new(1, "Partition_Doorway_3m", BuildPieceCategory.Wall, WallPieceType.Door, 150f),

            // ---------------------------------------------------------------- tier 2

            // Window.prefab: category Wall (0), wallType Window (1), maxHealth 100.
            new(2, "Window_Ribbon_3m", BuildPieceCategory.Wall, WallPieceType.Window, 100f),
            new(2, "CurtainWall_Panel_3m", BuildPieceCategory.Wall, WallPieceType.Window, 100f),
            new(2, "Window_TallArched_3m", BuildPieceCategory.Wall, WallPieceType.Window, 100f),

            // Wall.prefab: category Wall (0), wallType Full (0), maxHealth 150.
            new(2, "Cladding_Corrugated_3m", BuildPieceCategory.Wall, WallPieceType.Full, 150f),
            new(2, "Wall_ConcreteBlock_3m", BuildPieceCategory.Wall, WallPieceType.Full, 150f),

            // Front_Stairs.prefab: category Utility (3), wallType Full (0), maxHealth 120.
            new(2, "Column_SteelSquare_3m", BuildPieceCategory.Utility, WallPieceType.Full, 120f),
            new(2, "Column_SteelSquare_6m", BuildPieceCategory.Utility, WallPieceType.Full, 120f),
            new(2, "Column_SteelRound_3m", BuildPieceCategory.Utility, WallPieceType.Full, 120f),
            new(2, "Column_SteelRound_6m", BuildPieceCategory.Utility, WallPieceType.Full, 120f),
            new(2, "Column_ConcreteSquare_3m", BuildPieceCategory.Utility, WallPieceType.Full, 120f),
            new(2, "Column_ConcreteSquare_6m", BuildPieceCategory.Utility, WallPieceType.Full, 120f),
            new(2, "Column_ConcreteRound_3m", BuildPieceCategory.Utility, WallPieceType.Full, 120f),
            new(2, "Column_ConcreteRound_6m", BuildPieceCategory.Utility, WallPieceType.Full, 120f),

            // Floor.prefab: category Floor (1), wallType Full (0), maxHealth 200.
            new(2, "LoadingDock_Edge_3m", BuildPieceCategory.Floor, WallPieceType.Full, 200f),
            // parts_tier2.py LEV_MIN_Z = -0.10148 (the hinged lip's bottom).
            new(2, "DockLeveller_Plate", BuildPieceCategory.Floor, WallPieceType.Full, 200f,
                baseY: -0.101483f),

            // Window.prefab: category Wall (0), wallType Window (1), maxHealth 100.
            new(2, "SecurityShutter_Window_2m", BuildPieceCategory.Wall,
                WallPieceType.Window, 100f),
            // Doorway.prefab: category Wall (0), wallType Door (2), maxHealth 150.
            new(2, "SecurityShutter_Door_2m", BuildPieceCategory.Wall,
                WallPieceType.Door, 150f),
            // Floor.prefab: category Floor (1), wallType Full (0), maxHealth 200.
            new(2, "Ramp_Accessible_6m", BuildPieceCategory.Floor, WallPieceType.Full, 200f),

            // Other: category Other (4); wallType Full (0) and maxHealth 150 from Wall.
            new(2, "Railing_Straight_3m", BuildPieceCategory.Other, WallPieceType.Full, 150f),
            // Pivot is the outside corner; bounds centre is x=0.2395.
            new(2, "Railing_Corner", BuildPieceCategory.Other, WallPieceType.Full, 150f,
                pivotX: 0.2395f),
            new(2, "Railing_StairFlight", BuildPieceCategory.Other, WallPieceType.Full, 150f),

            // ---------------------------------------------------------------- tier 3

            // Doorway.prefab: category Wall (0), wallType Door (2), maxHealth 150.
            new(3, "VaultDoor_3m", BuildPieceCategory.Wall, WallPieceType.Door, 150f),

            // Wall.prefab: category Wall (0), wallType Full (0), maxHealth 150.
            new(3, "CellFront_Barred_3m", BuildPieceCategory.Wall, WallPieceType.Full, 150f),
            // Doorway.prefab: category Wall (0), wallType Door (2), maxHealth 150.
            new(3, "CellFront_BarredDoor_3m", BuildPieceCategory.Wall,
                WallPieceType.Door, 150f),

            // Floor.prefab: category Floor (1), wallType Full (0), maxHealth 200.
            new(3, "Canopy_Panel_6m", BuildPieceCategory.Floor, WallPieceType.Full, 200f),

            // Other: category Other (4); wallType Full (0) and maxHealth 150 from Wall.
            new(3, "Canopy_Fascia_6m", BuildPieceCategory.Other, WallPieceType.Full, 150f),
            new(3, "BellTower_3x3", BuildPieceCategory.Other, WallPieceType.Full, 150f),

            // Roof_Panel.prefab: category Roof (2), wallType Full (0), maxHealth 150.
            // parts_tier3.py base_z=-0.15 is the eave slab's underside.
            new(3, "Roof_Nave_Pitched_3m", BuildPieceCategory.Roof,
                WallPieceType.Full, 150f, baseY: -0.15f),
            new(3, "Roof_Nave_Gable_9m", BuildPieceCategory.Roof,
                WallPieceType.Full, 150f),

            // Front_Stairs.prefab: category Utility (3), wallType Full (0), maxHealth 120.
            new(3, "Scaffold_Bay_3m", BuildPieceCategory.Utility, WallPieceType.Full, 120f),

            // Wall.prefab: category Wall (0), wallType Full (0), maxHealth 150.
            new(3, "SlabEdge_Exposed_3m", BuildPieceCategory.Wall, WallPieceType.Full, 150f),
            // Front_Stairs.prefab: category Utility (3), wallType Full (0), maxHealth 120.
            new(3, "RebarStubs_Column", BuildPieceCategory.Utility, WallPieceType.Full, 120f),
            // Wall.prefab: category Wall (0), wallType Full (0), maxHealth 150.
            new(3, "Hoarding_Panel_3m", BuildPieceCategory.Wall, WallPieceType.Full, 150f),

            // Other: category Other (4); wallType Full (0) and maxHealth 150 from Wall.
            new(3, "HVAC_Unit", BuildPieceCategory.Other, WallPieceType.Full, 150f),

            // Roof_Panel.prefab: category Roof (2), wallType Full (0), maxHealth 150.
            new(3, "Skylight_Panel_2_4m", BuildPieceCategory.Roof,
                WallPieceType.Full, 150f),
            new(3, "RoofHatch_1m", BuildPieceCategory.Roof, WallPieceType.Full, 150f),
        };
    }
}
#endif
