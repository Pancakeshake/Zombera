#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Room types used by the building archetype system. Each archetype specifies which
    ///     room types are required or optional, plus adjacency rules between them.
    /// </summary>
    public enum RoomType
    {
        LivingRoom,
        Kitchen,
        Bedroom,
        Bathroom,
        Hallway,
        Dining,
        Storage,
        Garage,
        Entry,
        Utility,

        /// <summary>Main retail area at the front of a shop (open plan, allows the street door).</summary>
        SalesFloor,

        /// <summary>Back-of-house storage for a shop.</summary>
        Stockroom,

        /// <summary>Food-prep kitchen for a commercial kitchen / bakery.</summary>
        CommercialKitchen,

        /// <summary>Customer fitting rooms (clothing stores only).</summary>
        ChangeRoom,

        /// <summary>Back office for a shop.</summary>
        Office,

        /// <summary>Staff break room.</summary>
        StaffRoom,

        /// <summary>Auto-generated room around stair transition cells. Gets walls on all sides except stair entrance/exit.</summary>
        Stairwell,

        // ── Survival-density rooms ────────────────────────────────────────────────────────────────
        //
        // APPENDED, NEVER INSERTED. InteriorPropConfig.asset and the house templates store a room type
        // as a bare integer (`roomType: 3`), so inserting a value anywhere above silently re-points
        // every serialized room entry at the wrong type. Everything in this block goes at the end.

        /// <summary>Bench-and-tool room — the home for the WorkbenchPack family, currently in the Hallway.</summary>
        Workshop,

        /// <summary>Self-storage locker bay: roll-up units, lockers, racking. Dense loot, no comfort.</summary>
        StorageUnit,

        /// <summary>Holding cell: bunk plus a sanitary fixture. A bathroom's palette with a bed in it.</summary>
        JailCell,

        /// <summary>Dispensary / clinic back room. Medical loot.</summary>
        Pharmacy,

        /// <summary>Chapel or meeting hall — benches facing one end. The natural survivor-camp set piece.</summary>
        Chapel,

        // ── Hospital rooms (hospital-layout, HB1) ── appended; serialized as ints.

        /// <summary>Hospital reception and information desk at the entrance.</summary>
        Reception = 22,

        /// <summary>Waiting area for patients and visitors.</summary>
        Waiting = 23,

        /// <summary>Emergency department: triage and treatment bays.</summary>
        Emergency = 24,

        /// <summary>Imaging suite: X-ray and scanner rooms.</summary>
        Imaging = 25,

        /// <summary>Laboratory / pathology bench room.</summary>
        Laboratory = 26,

        /// <summary>Consultation and examination room.</summary>
        ExamRoom = 27,

        /// <summary>Operating theatre.</summary>
        OperatingTheatre = 28,

        /// <summary>Scrub room adjoining an operating theatre.</summary>
        Scrub = 29,

        /// <summary>Post-anaesthesia recovery bay.</summary>
        Recovery = 30,

        /// <summary>Staffed nurse station coordinating a ward.</summary>
        NurseStation = 31,

        /// <summary>Clean utility / sterile supply store.</summary>
        CleanUtility = 32,

        /// <summary>Dirty utility / sluice room.</summary>
        DirtyUtility = 33,

        /// <summary>Inpatient ward with beds.</summary>
        Ward = 34,

        /// <summary>Staff or patient lounge.</summary>
        Lounge = 35,

        /// <summary>Physiotherapy / rehabilitation room.</summary>
        Physio = 36,

        /// <summary>Lift shaft: circulation only, no props or floor palette.</summary>
        LiftShaft = 37,

        // ── Police rooms (police-station, PS1) ── appended; serialized as ints.

        /// <summary>Staff briefing and muster room.</summary>
        Briefing = 38,

        /// <summary>Records and file store.</summary>
        Records = 39,

        /// <summary>Evidence store.</summary>
        Evidence = 40,

        /// <summary>Booking desk and charge area.</summary>
        Booking = 41,

        /// <summary>Custody or public interview room.</summary>
        Interview = 42, // police-station dispatch

        /// <summary>Teaching room: desks, board and storage.</summary>
        Classroom = 43,

        /// <summary>Book stacks and reading area.</summary>
        Library = 44,

        /// <summary>Shared: any gym, fitness or weights room.</summary>
        Gym = 45,

        /// <summary>Shared: apparatus hall, ambulance bay or any indoor vehicle bay (Garage stays residential).</summary>
        VehicleBay = 46,

        /// <summary>Shared: gear room, staff or student lockers.</summary>
        LockerRoom = 47,

        /// <summary>Shared: cold store, freezer or walk-in.</summary>
        ColdRoom = 48,

        /// <summary>Shared: any large public circulation or arcade.</summary>
        Concourse = 49,

        /// <summary>Shared: cinema, school hall or assembly, lecture theatre (prop fallback Chapel).</summary>
        Auditorium = 50,

        /// <summary>Shared: locked staff-side display (gun rack, ammunition, pharmacy cage, jewellery).</summary>
        SecureDisplay = 51,

        /// <summary>Shared: factory floor, assembly or packing hall, warehouse racking hall (prop fallback Workshop).</summary>
        ProductionHall = 52,

        /// <summary>Shared: roofed semi-outdoor stock area inside the footprint (prop fallback Stockroom).</summary>
        Yard = 53,

        /// <summary>Shared: bank vault, strongroom, safe-deposit or safe room, armoury (prop fallback Evidence).</summary>
        Vault = 54 // large-building shared block (roomtype-allocation.md)
    }

    /// <summary>
    ///     How strongly two room types should (or should not) be placed next to each other.
    /// </summary>
    public enum AdjacencyType
    {
        /// <summary>Layout must place these room types adjacent. If impossible, the template is invalid for this grid.</summary>
        Required,

        /// <summary>Layout should try to place these adjacent, but it's not a hard failure if it can't.</summary>
        Preferred,

        /// <summary>Layout should avoid placing these adjacent (e.g. bathroom next to kitchen).</summary>
        Avoid
    }

    /// <summary>
    ///     Pairwise rule defining how two room types should relate spatially.
    /// </summary>
    [Serializable]
    public struct RoomAdjacencyRule
    {
        [Tooltip("First room type in the pair.")]
        public RoomType RoomA;

        [Tooltip("Second room type in the pair.")]
        public RoomType RoomB;

        [Tooltip("Required = must touch, Preferred = should touch, Avoid = should not touch.")]
        public AdjacencyType Adjacency;
    }

    /// <summary>
    ///     Describes one room slot in a house template — what type and how many.
    ///     Sizing and behaviour come from the shared <see cref="RoomSettings"/> SO.
    /// </summary>
    [Serializable]
    public struct RoomTemplateEntry
    {
        [Tooltip("What kind of room this is.")]
        public RoomType RoomType;

        [Tooltip("Minimum instances of this room type.")]
        [Min(0)]
        public int MinCount;

        [Tooltip("Maximum instances of this room type.")]
        [Min(0)]
        public int MaxCount;

        /// <summary>
        ///     Resolves the target count for this entry using the given random source.
        ///     Clamped so MaxCount >= MinCount.
        /// </summary>
        public readonly int ResolveCount(System.Random random)
        {
            var min = Mathf.Max(0, MinCount);
            var max = Mathf.Max(min, MaxCount);
            if (min >= max)
                return min;

            return min + random.Next(0, max - min + 1);
        }
    }
}
#endif
