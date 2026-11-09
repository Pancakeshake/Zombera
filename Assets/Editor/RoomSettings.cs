#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Per-room-type behavioural settings shared across all templates.
    ///     Controls which room types can be open-plan, which block front doors,
    ///     and global adjacency rules between room types.
    ///     Created via Assets → Create → Zombera → Building → Room Settings.
    /// </summary>
    [CreateAssetMenu(
        menuName = "Zombera/Building/Room Settings",
        fileName = "RoomSettings",
        order = 98)]
    public sealed class RoomSettings : ScriptableObject
    {
        [Header("Scriptable Objects")]
        [Tooltip("Optional prop placement config. When assigned, the generator places props into each room after assembly based on room type and placement rules.")]
        public InteriorPropConfig PropConfig;

        [Header("Hand-Authored Room Layouts")]
        [Tooltip("Room layout sets — whole room arrangements placed as one stamp, matched to the room by " +
                 "type and cell footprint. A room that receives a layout is NOT also filled by the " +
                 "prop-scatter path, so the two systems cannot dress the same room twice.")]
        public RoomLayoutSet[] LayoutSets = Array.Empty<RoomLayoutSet>();

        [Header("Room Type Configs")]
        [Tooltip("Per-room-type behavioural flags.")]
        public RoomTypeConfig[] RoomTypes = Array.Empty<RoomTypeConfig>();

        [Header("Global Adjacency Rules")]
        [Tooltip("Spatial relationship rules between room types, shared across all templates.")]
        public RoomAdjacencyRule[] AdjacencyRules = Array.Empty<RoomAdjacencyRule>();

        /// <summary>
        ///     Returns the config for a given room type, or a default if not found.
        /// </summary>
        public RoomTypeConfig GetConfig(RoomType type)
        {
            foreach (var cfg in RoomTypes)
                if (cfg.Type == type)
                    return cfg;
            return RoomTypeConfig.DefaultFor(type);
        }

        /// <summary>
        ///     Returns true if any config for the given type has AllowOpenPlan = false.
        /// </summary>
        public bool CanBeOpenPlan(RoomType type)
        {
            return GetConfig(type).AllowOpenPlan;
        }

        /// <summary>
        ///     Returns true if this room type should block exterior door placement.
        /// </summary>
        public bool BlocksFrontDoor(RoomType type)
        {
            return GetConfig(type).BlockFrontDoor;
        }

        /// <summary>
        ///     Minimum cells this room type needs to be usable at all — room for a bed, a counter, a
        ///     door swing.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Absolute rather than a percentage, because "does it fit?" does not scale with the floor.
        ///     The percentage band still decides how the floor left over after every minimum is shared
        ///     out; it is no longer the only input, which is what produced a one-cell LivingRoom beside a
        ///     nine-cell Bedroom on a fifteen-cell floor.
        ///     </para>
        ///     <para>
        ///     A configured value below 2 is treated as UNSET rather than honoured. The shipped asset
        ///     serializes no <c>MinTiles</c> at all, so 0 means "not authored" — but 1 is not a usable
        ///     room either, and reading 1 as a deliberate request is what sized the 5x3 Hallway as the
        ///     smallest space in the house and left it structurally a closet.
        ///     </para>
        /// </remarks>
        public int MinTilesFor(RoomType type)
        {
            var cfg = GetConfig(type);
            return cfg.MinTiles >= 2 ? cfg.MinTiles : DefaultMinTiles(type);
        }

        /// <summary>
        ///     Whether this room type may host the building's front door. The door picker only chooses
        ///     perimeter segments whose adjacent cell belongs to one of these types, so the rule "the front
        ///     door opens into a hallway or a living room" holds by construction rather than by inspection.
        /// </summary>
        public bool CanHostFrontDoor(RoomType type)
        {
            var cfg = GetConfig(type);
            return cfg.HostsFrontDoor || DefaultHostsFrontDoor(type);
        }

        /// <summary>Whether this room type should touch the footprint edge with at least one cell.</summary>
        public bool NeedsExternalWall(RoomType type) =>
            GetConfig(type).MinExternalWallCells >= 1 || DefaultNeedsExternalWall(type);

        /// <summary>Minimum cells on the footprint perimeter, or 0 when the room may sit anywhere.</summary>
        public int MinExternalWallCellsFor(RoomType type)
        {
            var cfg = GetConfig(type);
            return cfg.MinExternalWallCells >= 1
                ? cfg.MinExternalWallCells
                : DefaultNeedsExternalWall(type) ? 1 : 0;
        }

        /// <summary>Front-door hosts. Hallway first — it is the entry spine, not a closet.</summary>
        public static bool DefaultHostsFrontDoor(RoomType type)
        {
            if (type == RoomType.Reception) return true;
            type = ModularSingleLevelHouseGeneratorTool.HospitalPropFallback(type);
            return type == RoomType.Hallway || type == RoomType.LivingRoom;
        }

        /// <summary>Rooms that must reach an external wall. Private rooms, so they can have a window.</summary>
        /// <remarks>
        ///     Pharmacy joins the two private rooms because a dispensary is a street-facing shop and its
        ///     counter needs the frontage. The other survival-density types are deliberately absent: a
        ///     holding cell is internal by definition, a storage bay's only opening is its roll-up door, and
        ///     a workshop's light comes from a roof panel rather than a window.
        /// </remarks>
        public static bool DefaultNeedsExternalWall(RoomType type)
        {
            type = ModularSingleLevelHouseGeneratorTool.HospitalPropFallback(type);
            return type == RoomType.Bedroom || type == RoomType.Bathroom || type == RoomType.Pharmacy;
        }

        /// <summary>
        ///     Smallest allowed SHORT side of a room's seed rectangle, in cells.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A room one cell wide is a corridor, not a room. MEASURED on a generated 5x5, the LivingRoom came
        ///     out <c>1 x 5</c> — five cells in a single row — which is a hallway's shape given to a living
        ///     room. The Hallway beside it was also 1-wide, which is fine, because a corridor IS the one room
        ///     shape where a single-cell width reads correctly.
        ///     </para>
        ///     <para>
        ///     So the rule is a minimum of 2 on both sides for every room EXCEPT the circulation rooms, and
        ///     <see cref="RoomType.Hallway" /> is the deliberate exception rather than an oversight.
        ///     </para>
        /// </remarks>
        public int MinTileSideFor(RoomType type)
        {
            if (ModularSingleLevelHouseGeneratorTool.HospitalPropFallback(type) == RoomType.Hallway) return 1;

            var cfg = GetConfig(type);
            return cfg.MinTileSide >= 1 ? cfg.MinTileSide : 2;
        }

        /// <summary>
        ///     Adds any missing intended adjacency rule to this asset, leaving every authored rule alone.
        /// </summary>
        /// <remarks>
        ///     ADD-ONLY on purpose. The asset had drifted from the intent recorded in
        ///     <c>BuildingArchetypeDefaultsSetup</c> — it carried Bathroom↔Hallway as Preferred where the
        ///     intent is Required, and Bathroom↔Kitchen as Required where the intent is Avoid, which is the
        ///     exact inverse. Overwriting wholesale would have destroyed any deliberate hand-edit to fix
        ///     that. A rule that is already present is never touched; a rule that is absent is added and
        ///     reported, so the drift is visible rather than silent.
        /// </remarks>
        public int MergeMissingRules(RoomAdjacencyRule[] intended)
        {
            if (intended == null || intended.Length == 0)
                return 0;

            var present = new HashSet<(RoomType a, RoomType b)>();
            if (AdjacencyRules != null)
                foreach (var rule in AdjacencyRules)
                    present.Add(Order(rule.RoomA, rule.RoomB));

            var merged = new List<RoomAdjacencyRule>(AdjacencyRules ?? Array.Empty<RoomAdjacencyRule>());
            var added = 0;

            foreach (var rule in intended)
            {
                if (rule.RoomA == rule.RoomB) continue;
                if (!present.Add(Order(rule.RoomA, rule.RoomB))) continue;
                merged.Add(rule);
                added++;
            }

            if (added > 0)
                AdjacencyRules = merged.ToArray();

            return added;
        }

        private static (RoomType a, RoomType b) Order(RoomType a, RoomType b) =>
            (int)a <= (int)b ? (a, b) : (b, a);

        /// <summary>
        ///     The intended adjacency rules, as authored by <c>BuildingArchetypeDefaultsSetup</c>.
        /// </summary>
        public static RoomAdjacencyRule[] IntendedRules() => new[]
        {
            Rule(RoomType.LivingRoom, RoomType.Kitchen, AdjacencyType.Required),
            Rule(RoomType.Kitchen, RoomType.Dining, AdjacencyType.Preferred),
            Rule(RoomType.Bedroom, RoomType.Bathroom, AdjacencyType.Preferred),
            Rule(RoomType.Bathroom, RoomType.Hallway, AdjacencyType.Required),
            Rule(RoomType.Bathroom, RoomType.Kitchen, AdjacencyType.Avoid),
            Rule(RoomType.Garage, RoomType.Entry, AdjacencyType.Required),
        };

        private static RoomAdjacencyRule Rule(RoomType a, RoomType b, AdjacencyType adjacency) =>
            new() { RoomA = a, RoomB = b, Adjacency = adjacency };

        /// <summary>
        ///     Fallback minima, used when a config leaves MinTiles below 2 (= unset).
        /// </summary>
        /// <remarks>
        ///     The Hallway's 2 is a structural requirement, not a comfort one: a one-cell hallway cannot
        ///     distribute anything, so every route through the house passes through the same cell and the
        ///     room reads as a closet. Measured on a 5x3 it was the difference between
        ///     <c>req1=FAIL</c> and a hallway that can actually be an entry spine.
        /// </remarks>
        public static int DefaultMinTiles(RoomType type)
        {
            type = ModularSingleLevelHouseGeneratorTool.HospitalPropFallback(type);
            switch (type)
            {
                case RoomType.LivingRoom: return 3;
                case RoomType.Kitchen: return 2;
                case RoomType.Dining: return 2;
                case RoomType.Bedroom: return 3;
                case RoomType.Bathroom: return 1;
                case RoomType.Hallway: return 2;

                // A workshop is a counter run plus standing room; a chapel has to fit a row of benches
                // either side of a central aisle. A cell and a storage bay need only a bunk or a rack
                // against one wall, which is why they are the cheap end of this table rather than the dear.
                case RoomType.Workshop: return 3;
                case RoomType.Chapel: return 3;
                case RoomType.Auditorium: return 3;
                case RoomType.Concourse: return 1;
                case RoomType.StorageUnit: return 2;
                case RoomType.JailCell: return 2;
                case RoomType.Pharmacy: return 2;

                default: return 1;
            }
        }
    }

    /// <summary>
    ///     Behavioural flags for a single room type.
    /// </summary>
    [Serializable]
    public struct RoomTypeConfig
    {
        [Tooltip("The room type this config applies to.")]
        public RoomType Type;

        [Tooltip("When checked, this room type can be merged into open-plan areas.")]
        public bool AllowOpenPlan;

        [Tooltip("When checked, exterior doors will NOT be placed facing this room type.")]
        public bool BlockFrontDoor;

        [Tooltip("Minimum percentage of floor area this room type should occupy.")]
        [Range(0, 100)]
        public int FloorPercentageMin;

        [Tooltip("Maximum percentage of floor area this room type should occupy.")]
        [Range(0, 100)]
        public int FloorPercentageMax;

        [Tooltip("Minimum cells this room needs to be usable. 0 = use the built-in default for the type.")]
        public int MinTiles;

        [Tooltip("When checked, the building's front door may open directly into this room type. " +
                 "Hallway and LivingRoom are on by default — the others fall back to the built-in default.")]
        public bool HostsFrontDoor;

        [Tooltip("Minimum cells this room must own on the footprint edge, so it can have a window. " +
                 "Bedroom and Bathroom are 1 by default; 0 = use the built-in default.")]
        public int MinExternalWallCells;

        [Tooltip("Smallest allowed short side of this room's shape, in cells. 0 = use the built-in default " +
                 "of 2. Hallway is always 1 — a corridor is the one room a single-cell width suits.")]
        public int MinTileSide;

        public static RoomTypeConfig DefaultFor(RoomType type)
        {
            var requested = type;
            type = ModularSingleLevelHouseGeneratorTool.HospitalPropFallback(type);
            var cfg = new RoomTypeConfig
            {
                Type = requested,
                AllowOpenPlan = type != RoomType.Bathroom && type != RoomType.Stairwell
                                && type != RoomType.CommercialKitchen && type != RoomType.ChangeRoom
                                && type != RoomType.Office && type != RoomType.StaffRoom
                                && type != RoomType.Workshop && type != RoomType.StorageUnit
                                && type != RoomType.JailCell && type != RoomType.Pharmacy
                                && type != RoomType.Chapel
                                && type != RoomType.Auditorium,
                BlockFrontDoor = requested != RoomType.Reception && (type == RoomType.Bedroom || type == RoomType.Stairwell
                                 || type == RoomType.Stockroom || type == RoomType.CommercialKitchen
                                 || type == RoomType.ChangeRoom || type == RoomType.Office
                                 || type == RoomType.StaffRoom
                                 || type == RoomType.Workshop || type == RoomType.StorageUnit
                                 || type == RoomType.JailCell || type == RoomType.Pharmacy
                                 || type == RoomType.Chapel
                                 || type == RoomType.Auditorium),
                FloorPercentageMin = type == RoomType.Stairwell ? 0 : 5,
                FloorPercentageMax = type == RoomType.Stairwell ? 10 : 25
            };

            if (type == RoomType.SalesFloor)
            {
                cfg.FloorPercentageMin = 50;
                cfg.FloorPercentageMax = 80;
            }

            return cfg;
        }
    }
}
#endif
