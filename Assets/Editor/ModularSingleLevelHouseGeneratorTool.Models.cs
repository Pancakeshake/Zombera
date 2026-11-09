using System;

#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.Data;
using Zombera.Interiors;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static readonly HashSet<int> s_EmptyIntSet = new();

        private static readonly string[] s_DefaultRoomNames =
        {
            "Lounge", "Kitchen", "Bathroom", "Bedroom", "Hallway", "Dining", "Storage"
        };

        /// <summary>
        ///     Maps a default room NAME to the <see cref="RoomType" /> it stands for.
        /// </summary>
        /// <remarks>
        ///     WHY THIS EXISTS. The BSP partitioner draws its room names from <see cref="s_DefaultRoomNames" />
        ///     and used to build each region with the 5-argument <c>RoomRegion</c> constructor, which hardcodes
        ///     <c>RoomType.LivingRoom</c>. Production only kept the NAME, so every generated room was typed
        ///     LivingRoom while being labelled Kitchen or Bathroom — measured on a 5-room Residential: all five
        ///     logged as <c>(LivingRoom)</c>. That silently defeated every per-room-type lookup built on top,
        ///     including <c>InteriorPropConfig.GetEntryForRoom</c>, which returned the 329-prop LivingRoom list
        ///     for a bathroom. The name was already correct here; only the type was being thrown away.
        /// </remarks>
        private static readonly Dictionary<string, RoomType> s_RoomTypeByName = new()
        {
            ["Lounge"] = RoomType.LivingRoom,
            ["Kitchen"] = RoomType.Kitchen,
            ["Bathroom"] = RoomType.Bathroom,
            ["Bedroom"] = RoomType.Bedroom,
            ["Hallway"] = RoomType.Hallway,
            ["Dining"] = RoomType.Dining,
            ["Storage"] = RoomType.Storage,
            ["Workshop"] = RoomType.Workshop,
            ["StorageUnit"] = RoomType.StorageUnit,
            ["JailCell"] = RoomType.JailCell,
            ["Pharmacy"] = RoomType.Pharmacy,
            ["Chapel"] = RoomType.Chapel,
            ["Reception"] = RoomType.Reception,
            ["Waiting"] = RoomType.Waiting,
            ["Emergency"] = RoomType.Emergency,
            ["Imaging"] = RoomType.Imaging,
            ["Laboratory"] = RoomType.Laboratory,
            ["ExamRoom"] = RoomType.ExamRoom,
            ["OperatingTheatre"] = RoomType.OperatingTheatre,
            ["Scrub"] = RoomType.Scrub,
            ["Recovery"] = RoomType.Recovery,
            ["NurseStation"] = RoomType.NurseStation,
            ["CleanUtility"] = RoomType.CleanUtility,
            ["DirtyUtility"] = RoomType.DirtyUtility,
            ["Ward"] = RoomType.Ward,
            ["Physio"] = RoomType.Physio,
            ["LiftShaft"] = RoomType.LiftShaft,
            ["Concourse"] = RoomType.Concourse,
            ["Auditorium"] = RoomType.Auditorium,
        };

        /// <summary>Resolves a default room name to its type, falling back to LivingRoom for unknown names.</summary>
        private static RoomType ResolveRoomTypeForName(string name) =>
            name != null && s_RoomTypeByName.TryGetValue(name, out var type) ? type : RoomType.LivingRoom;

        /// <summary>
        ///     Editor-visualisation colours for each RoomType so designers can distinguish
        ///     rooms on the floor plan at a glance.
        /// </summary>
        private static readonly Dictionary<RoomType, Color> RoomTypeColors = new Dictionary<RoomType, Color>
        {
            [RoomType.LivingRoom] = new Color(0.95f, 0.78f, 0.46f, 0.55f),  // warm gold
            [RoomType.Kitchen] = new Color(0.90f, 0.55f, 0.35f, 0.55f),    // terracotta
            [RoomType.Bedroom] = new Color(0.38f, 0.68f, 0.90f, 0.55f),    // soft blue
            [RoomType.Bathroom] = new Color(0.50f, 0.80f, 0.85f, 0.55f),   // aqua
            [RoomType.Hallway] = new Color(0.82f, 0.82f, 0.82f, 0.55f),    // light grey
            [RoomType.Dining] = new Color(0.85f, 0.62f, 0.50f, 0.55f),     // warm peach
            [RoomType.Storage] = new Color(0.65f, 0.60f, 0.72f, 0.55f),    // muted lavender
            [RoomType.Garage] = new Color(0.55f, 0.55f, 0.60f, 0.55f),     // grey
            [RoomType.Entry] = new Color(0.72f, 0.80f, 0.68f, 0.55f),      // sage
            [RoomType.Utility] = new Color(0.58f, 0.65f, 0.72f, 0.55f),    // steel blue
            [RoomType.SalesFloor] = new Color(0.35f, 0.85f, 0.70f, 0.55f), // mint
            [RoomType.Stockroom] = new Color(0.62f, 0.52f, 0.40f, 0.55f),  // brown-grey
            [RoomType.CommercialKitchen] = new Color(0.95f, 0.45f, 0.25f, 0.55f), // deep orange
            [RoomType.ChangeRoom] = new Color(0.95f, 0.60f, 0.75f, 0.55f), // pink
            [RoomType.Office] = new Color(0.55f, 0.65f, 0.85f, 0.55f),     // blue-grey
            [RoomType.StaffRoom] = new Color(0.45f, 0.80f, 0.85f, 0.55f),   // teal
            [RoomType.Workshop] = new Color(0.80f, 0.62f, 0.35f, 0.55f),    // brass / sawdust
            [RoomType.StorageUnit] = new Color(0.70f, 0.70f, 0.68f, 0.55f), // bare concrete
            [RoomType.JailCell] = new Color(0.52f, 0.58f, 0.66f, 0.55f),    // institutional slate
            [RoomType.Pharmacy] = new Color(0.80f, 0.90f, 0.88f, 0.55f),    // clinical white-green
            [RoomType.Chapel] = new Color(0.88f, 0.82f, 0.62f, 0.55f),      // candlelight
            [RoomType.Reception] = new Color(0.98f, 0.91f, 0.78f, 0.55f),   // circulation cream
            [RoomType.Waiting] = new Color(0.98f, 0.91f, 0.78f, 0.55f),     // circulation cream
            [RoomType.Emergency] = new Color(0.96f, 0.79f, 0.69f, 0.55f),   // treatment orange
            [RoomType.Imaging] = new Color(0.87f, 0.82f, 0.95f, 0.55f),     // surgery/imaging purple
            [RoomType.Laboratory] = new Color(0.77f, 0.86f, 0.96f, 0.55f),  // support blue
            [RoomType.ExamRoom] = new Color(0.78f, 0.92f, 0.77f, 0.55f),    // patient care green
            [RoomType.OperatingTheatre] = new Color(0.87f, 0.82f, 0.95f, 0.55f), // surgery/imaging purple
            [RoomType.Scrub] = new Color(0.87f, 0.82f, 0.95f, 0.55f),       // surgery/imaging purple
            [RoomType.Recovery] = new Color(0.87f, 0.82f, 0.95f, 0.55f),    // surgery/imaging purple
            [RoomType.NurseStation] = new Color(0.98f, 0.91f, 0.78f, 0.55f), // circulation cream
            [RoomType.CleanUtility] = new Color(0.77f, 0.86f, 0.96f, 0.55f), // support blue
            [RoomType.DirtyUtility] = new Color(0.77f, 0.86f, 0.96f, 0.55f), // support blue
            [RoomType.Ward] = new Color(0.78f, 0.92f, 0.77f, 0.55f),        // patient care green
            [RoomType.Lounge] = new Color(0.78f, 0.92f, 0.77f, 0.55f),      // patient care green
            [RoomType.Physio] = new Color(0.87f, 0.82f, 0.95f, 0.55f),      // surgery/imaging purple
            [RoomType.LiftShaft] = new Color(0.62f, 0.62f, 0.62f, 0.55f),   // grey
            [RoomType.Concourse] = new Color(0.99f, 0.95f, 0.84f, 0.55f),   // circulation cream
            [RoomType.Auditorium] = new Color(0.87f, 0.83f, 0.93f, 0.55f)   // cinema lilac
        };

        private static Color ResolveRoomTypeColor(RoomType type)
        {
            return RoomTypeColors.TryGetValue(type, out var c) ? c : new Color(0.75f, 0.75f, 0.75f, 0.55f);
        }

        /// <summary>
        ///     Returns the base room type colour with a slight random hue and saturation
        ///     shift so each room instance looks distinct, even within the same type.
        ///     Alpha is preserved from the base colour.
        /// </summary>
        private static Color ResolveRandomizedRoomColor(RoomType type, string roomName)
        {
            var baseColor = ResolveRoomTypeColor(type);
            float h, s, v;
            Color.RGBToHSV(baseColor, out h, out s, out v);

            // Seeded from the room name, not UnityEngine.Random: a regenerate must keep the same debug tint.
            var random = new System.Random(HouseRegenerationPolicy.SeedFor(roomName));
            h = (h + (float)(random.NextDouble() * 0.08 - 0.04) + 1f) % 1f;
            s = Mathf.Clamp01(s + (float)(random.NextDouble() * 0.16 - 0.08));
            v = Mathf.Clamp01(v + (float)(random.NextDouble() * 0.12 - 0.06));

            var randomized = Color.HSVToRGB(h, s, v);
            randomized.a = baseColor.a; // preserve alpha from base
            return randomized;
        }

        private readonly struct FloorCell : IEquatable<FloorCell>
        {
            public readonly int Level;
            public readonly int Ix;
            public readonly int Iz;

            public FloorCell(int level, int ix, int iz)
            {
                Level = level;
                Ix = ix;
                Iz = iz;
            }

            public bool Equals(FloorCell other) =>
                Level == other.Level && Ix == other.Ix && Iz == other.Iz;

            public override bool Equals(object obj)
            {
                return obj is FloorCell other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(Level, Ix, Iz);
            }
        }

        private readonly struct StairTransition
        {
            public readonly int LowerLevel;
            public readonly int Ix;
            public readonly int Iz;
            public readonly float RotationY;

            public StairTransition(int lowerLevel, int ix, int iz, float rotationY)
            {
                LowerLevel = lowerLevel;
                Ix = ix;
                Iz = iz;
                RotationY = rotationY;
            }
        }

        private readonly struct WallSegment
        {
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;

            public WallSegment(Vector3 position, Quaternion rotation)
            {
                Position = position;
                Rotation = rotation;
            }
        }

        private readonly struct InteriorWallSegment
        {
            public readonly WallSegment Segment;
            public readonly bool AllowDoorway;

            public InteriorWallSegment(WallSegment segment, bool allowDoorway)
            {
                Segment = segment;
                AllowDoorway = allowDoorway;
            }
        }

        private readonly struct RoomRegion
        {
            public readonly int Ix0;
            public readonly int Iz0;
            public readonly int Ix1;
            public readonly int Iz1;
            public readonly string Name;
            public readonly RoomType RoomType;

            /// <summary>
            ///     Legacy constructor for BSP rooms (no explicit room type).
            /// </summary>
            public RoomRegion(int ix0, int iz0, int ix1, int iz1, string name)
            {
                Ix0 = ix0;
                Iz0 = iz0;
                Ix1 = ix1;
                Iz1 = iz1;
                Name = name;
                RoomType = RoomType.LivingRoom; // fallback
            }

            /// <summary>
            ///     Template-driven constructor with explicit room type.
            /// </summary>
            public RoomRegion(int ix0, int iz0, int ix1, int iz1, string name, RoomType roomType)
            {
                Ix0 = ix0;
                Iz0 = iz0;
                Ix1 = ix1;
                Iz1 = iz1;
                Name = name;
                RoomType = roomType;
            }
        }

        /// <summary>
        ///     A concrete room slot resolved from a template, carrying only a target floor percentage.
        ///     Every cell is always filled — rooms may expand beyond their target if needed.
        /// </summary>
        private readonly struct RoomSlot
        {
            public readonly RoomType Type;
            public readonly int TargetPct;

            public RoomSlot(RoomType type, int targetPct)
            {
                Type = type;
                TargetPct = targetPct;
            }
        }

        private readonly struct PlannedPerimeterSegment
        {
            public readonly WallSegment Segment;
            public readonly int SegmentIndex;
            public readonly bool IsDoor;
            public readonly bool IsWindow;
            /// <summary>Ring segment facing a cut cell: index and draw kept, no wall piece emitted.</summary>
            public readonly bool IsNoWall;
            /// <summary>An existing ring door marked as a vehicle door; the door count and draw are unchanged.</summary>
            public readonly bool IsVehicleDoor;
            /// <summary>No solid wall on this ring edge; the ring index and its draw are unchanged.</summary>
            public readonly bool IsOpenEdge;

            public PlannedPerimeterSegment(WallSegment segment, int segmentIndex, bool isDoor, bool isWindow,
                bool isNoWall = false, bool isVehicleDoor = false, bool isOpenEdge = false)
            {
                Segment = segment;
                SegmentIndex = segmentIndex;
                IsDoor = isDoor;
                IsWindow = isWindow;
                IsNoWall = isNoWall;
                IsVehicleDoor = isVehicleDoor;
                IsOpenEdge = isOpenEdge;
            }
        }

        private readonly struct PlannedInteriorWallSegment
        {
            public readonly WallSegment Segment;
            public readonly int RoomA;
            public readonly int RoomB;
            public readonly int SegmentIndex;
            public readonly bool IsDoorway;

            public PlannedInteriorWallSegment(WallSegment segment, int roomA, int roomB, int segmentIndex,
                bool isDoorway)
            {
                Segment = segment;
                RoomA = roomA;
                RoomB = roomB;
                SegmentIndex = segmentIndex;
                IsDoorway = isDoorway;
            }
        }

        private sealed class LevelWallPlan
        {
            internal int Level;
            internal float WallY;
            internal readonly List<PlannedPerimeterSegment> Segments = new();
            /// <summary>Owned/cut seam walls, placed like ring walls; no door can live on them.</summary>
            internal readonly List<PlannedCutSegment> CutSegments = new();
        }

        private sealed class FloorRoomPlan
        {
            internal int Level;
            internal float FloorY;
            internal int FloorPlanWidth;
            internal int FloorPlanDepth;
            internal List<RoomRegion> Rooms = new();
            internal List<PlannedInteriorWallSegment> InteriorWalls = new();
            /// <summary>Open-plan dividers, assembled from the arch kit. Empty when open plan is off.</summary>
            internal List<ArchSpan> ArchSpans = new();
            /// <summary>
            ///     The wall segments <see cref="BuildArchSpans" /> DROPPED to make room for the spans —
            ///     kept because no surviving container holds them, so without this they are
            ///     indistinguishable from walls that were never planned at all.
            /// </summary>
            internal List<PlannedInteriorWallSegment> ArchRemovedWalls = new();
            /// <summary>Per-cell room ownership grid: -1 = unowned, otherwise the region index into Rooms.</summary>
            internal int[,] RoomAt;
        }

        /// <summary>
        ///     One open-plan divider, placed from the arch kit rather than from a wall piece.
        /// </summary>
        /// <remarks>
        ///     <see cref="Position"/> and <see cref="Rotation"/> are the FIRST tile's — identical to what a
        ///     centre-pivoted wall piece would have used — so the span maths lives in one place and the
        ///     half-tile shift that the edge-pivoted arch kit needs is applied at placement.
        ///     <see cref="Toward"/> carries the same 0.05 thickness pull as the surrounding walls, or the
        ///     arch would stand off the wall line it butts against.
        /// </remarks>
        private readonly struct ArchSpan
        {
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;
            public readonly Vector3 Toward;
            public readonly int Tiles;
            public readonly int RoomA;
            public readonly int RoomB;

            /// <summary>Which span this is between this room pair. Two rooms can meet along several
            /// disjoint edges, and without this every such span would name its pieces identically.</summary>
            public readonly int Ordinal;

            /// <summary>
            ///     True when <see cref="RoomA"/>/<see cref="RoomB"/> came from <c>RoomsAcrossSegment</c>
            ///     rather than from the grouping key — i.e. the boundary walk and the grid disagreed about
            ///     which rooms this span sits between.
            /// </summary>
            /// <remarks>
            ///     A regrouped span is the authority on its own pair, and no piece-size test can second-guess
            ///     it: the key it overrode is exactly what was wrong. So a pass that filters pieces by room
            ///     pair must SKIP the filter for these spans rather than reject pieces the pair disagrees
            ///     with, or it would re-introduce the very mismatch the regrouping corrects.
            /// </remarks>
            public readonly bool IsRegrouped;

            public ArchSpan(Vector3 position, Quaternion rotation, Vector3 toward,
                int tiles, int roomA, int roomB, int ordinal, bool isRegrouped = false)
            {
                Position = position;
                Rotation = rotation;
                Toward = toward;
                Tiles = tiles;
                RoomA = roomA;
                RoomB = roomB;
                Ordinal = ordinal;
                IsRegrouped = isRegrouped;
            }
        }

        private sealed class GenerationPlan
        {
            internal int Width;
            internal int Depth;
            internal int FloorCount;
            internal bool NeedsStairs;
            /// <summary>Per-level holes in the footprint; -1 cells inside them are outside, not unowned.</summary>
            internal List<RectInt>[] CutoutsByLevel;
            /// <summary>Lab-only synthetic mask, copied from the settings once before stair planning.</summary>
            internal List<(int Level, RectInt Rect)> FootprintCutoutOverride;
            /// <summary>Large-program fixtures per level; empty unless a type or lab dispatcher returns some.</summary>
            internal Dictionary<int, List<LargeFixture>> LargeFixtures = new();
            // read by the loot system (planned); the lab writes it to plan-json
            internal Dictionary<int, Dictionary<int, string>> LargeLootTags = new();
            internal StairTransition[] StairTransitions = Array.Empty<StairTransition>();
            internal HashSet<FloorCell> SkipUpperLandingFloors = new();
            internal HashSet<int> GroundDoorIndices = s_EmptyIntSet;

            /// <summary>Perimeter segment index of the primary ground door (the building's front).</summary>
            internal int PrimaryDoorSegmentIndex = -1;

            /// <summary>True when the storefront glass continues around a corner onto one side wall.</summary>
            internal bool CornerStorefront;

            /// <summary>When <see cref="CornerStorefront"/>, true = glass wraps the left corner.</summary>
            internal bool CornerSideIsLeft;
            internal readonly List<LevelWallPlan> PerimeterWallPlans = new();
            internal readonly List<FloorRoomPlan> FloorRoomPlans = new();

            // Skyscraper mode — per-floor footprint shrinkage
            internal bool SkyscraperMode;
            internal int[] FloorWidths = Array.Empty<int>();
            internal int[] FloorDepths = Array.Empty<int>();
            internal Vector3[] FloorOffsets = Array.Empty<Vector3>();
            internal int MinFootprintWidth;
            internal int MinFootprintDepth;

            /// <summary>
            /// Number of stair transitions to place. In skyscraper mode this is capped at
            /// the shrink start floor since stairs only exist in the full-footprint zone;
            /// upper tapered floors are decorative only.
            /// </summary>
            internal int EffectiveStairCount;
        }

        private sealed class PrefabDependencies
        {
            internal string FoundationPath;
            internal string FloorPath;
            internal string WallPath;
            internal string DoorwayPath;
            internal string ExteriorDoorPath;
            internal string InteriorDoorPath;
            internal string WindowPath;
            internal string ShopGlassFullPath;
            internal string ShopGlassCapLeftPath;
            internal string ShopGlassCapRightPath;
            internal string ShopGlassCapBothPath;
            internal string StairPath;
            internal string UpperFloorPath;
            internal string RoofPath;
            internal string RoofRidgePath;
            internal string RoofPanelPath;
            internal string RoofGablePath;
            internal string ExteriorStairsPath;
            internal string WindowClosedPath;
            internal string WindowMouldingPath;
            internal string WindowCrackedPath;
            internal string WindowBrokenPath;
            internal string Gutter3mPath;
            internal string GutterBracketsPath;
            internal string DownpipePath;
            internal string ArchStandardPath;
            internal string ArchLeftPath;
            internal string ArchMiddlePath;
            internal string ArchRightPath;

            internal GameObject Foundation;
            internal GameObject Floor;
            internal GameObject Wall;
            internal GameObject Doorway;
            internal GameObject ExteriorDoor;
            internal GameObject InteriorDoor;
            internal GameObject Window;
            internal GameObject ShopGlassFull;
            internal GameObject ShopGlassCapLeft;
            internal GameObject ShopGlassCapRight;
            internal GameObject ShopGlassCapBoth;
            internal GameObject Stair;
            internal GameObject UpperFloor;
            internal GameObject Roof;
            internal GameObject RoofRidge;
            internal GameObject RoofPanel;
            internal GameObject RoofGable;
            internal GameObject ExteriorStairs;
            internal GameObject WindowClosed;
            internal GameObject WindowMoulding;
            internal GameObject WindowCracked;
            internal GameObject WindowBroken;
            internal GameObject Gutter3m;
            internal GameObject GutterBrackets;
            internal GameObject Downpipe;
            internal GameObject ArchStandard;
            internal GameObject ArchLeft;
            internal GameObject ArchMiddle;
            internal GameObject ArchRight;
        }

        private sealed class GenerationContext
        {
            internal GeneratorSettings Settings;
            internal GenerationRandom Random;

            /// <summary>The seed actually handed to <see cref="Random"/> — fixed or the time seed that was rolled.</summary>
            internal int RandomSeed;

            internal string KitFolder;
            internal string OutputFolder;
            internal readonly GenerationPlan Plan = new();
            internal readonly PrefabDependencies Prefabs = new();
            internal CityDistrictType BuildingCategory = CityDistrictType.Residential;
            internal string AssetFileName;
            internal string AssetPath;

            /// <summary>
            ///     The active <see cref="ResidentialHouseTemplate"/> resolved from the ArchetypeLibrary
            ///     and SelectedTemplateIndex. Null when using legacy manual room counts.
            /// </summary>
            internal ResidentialHouseTemplate ActiveTemplate;

            /// <summary>Cached material shared across all interior override doors for this generation.</summary>
            internal Material CachedInteriorDoorMaterial;

            /// <summary>
            ///     The resolved <see cref="RoofTypeConfig"/> for this generation.
            ///     Picked randomly from <see cref="ResidentialHouseTemplate.AllowedRoofTypes"/>
            ///     when the active template has entries; null falls back to BuildingKitConfig defaults.
            /// </summary>
            internal RoofTypeConfig ActiveRoofType;

            /// <summary>
            ///     Every <see cref="RoomVolume"/> written this generation, collected as the labels are
            ///     placed rather than rediscovered by a hierarchy walk.
            /// </summary>
            /// <remarks>
            ///     A room emits ONE volume per cell RECTANGLE it occupies, so this is the authoritative
            ///     per-rectangle description of the floor each room owns — unlike <c>RoomRegion</c>, whose
            ///     rectangle is the planner's intent and is never reconciled against grid ownership. Room
            ///     layout placement keys on this for exactly that reason.
            /// </remarks>
            internal readonly List<RoomVolume> RoomVolumes = new();
        }

        private sealed class GenerationRandom
        {
            private readonly System.Random _random;

            internal GenerationRandom(int seed)
            {
                _random = new System.Random(seed);
            }

            internal int RangeExclusive(int minInclusive, int maxExclusive)
            {
                if (maxExclusive <= minInclusive)
                    return minInclusive;

                return _random.Next(minInclusive, maxExclusive);
            }

            internal int RangeInclusive(int minInclusive, int maxInclusive)
            {
                if (maxInclusive <= minInclusive)
                    return minInclusive;

                return _random.Next(minInclusive, maxInclusive + 1);
            }

            internal float Value01()
            {
                return (float)_random.NextDouble();
            }

            internal System.Random ToSystemRandom()
            {
                return _random;
            }
        }

        private sealed class UnityRandomStateScope : IDisposable
        {
            private readonly UnityEngine.Random.State _captured;

            public UnityRandomStateScope()
            {
                _captured = UnityEngine.Random.state;
            }

            public void Dispose()
            {
                UnityEngine.Random.state = _captured;
            }
        }
    }

    /// <summary>See ModularSingleLevelHouseGeneratorTool.Regenerate.cs.</summary>
    public sealed partial class GeneratorSettings
    {
        /// <summary>
        ///     When set, generation writes exactly this prefab path instead of resolving a unique name.
        ///     Overwriting an existing asset keeps its .meta and GUID; the category and WxD folders in the
        ///     path must match the resolved building, or generation fails rather than writing elsewhere.
        /// </summary>
        public string OverwritePrefabPath;
    }
}
#endif
