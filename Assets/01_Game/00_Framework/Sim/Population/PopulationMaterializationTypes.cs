using System;

namespace Zombera.World.Population
{
    /// <summary>Where one person sits in the materialisation lifecycle. Data is the only resting state.</summary>
    public enum MaterializationState : byte
    {
        Data = 0,
        Requested = 1,
        Live = 2,
        Despawning = 3
    }

    /// <summary>One host-facing instruction produced by <see cref="MaterializationPlanner" />. Never allocated per step.</summary>
    public enum MaterializationCommandKind : byte
    {
        SpawnCrowd = 0,
        SpawnZombie = 1,
        SpawnDormant = 2,
        CancelCrowd = 3,
        DespawnCrowd = 4,
        DespawnZombie = 5,
        AddProxy = 6,
        RemoveProxy = 7
    }

    /// <summary>One command; <see cref="Person" /> indexes the city store, <see cref="BodyIndex" /> the body catalog.</summary>
    public readonly struct MaterializationCommand
    {
        public readonly int Person;
        public readonly int BodyIndex;
        public readonly MaterializationCommandKind Kind;

        public MaterializationCommand(int person, int bodyIndex, MaterializationCommandKind kind)
        {
            Person = person;
            BodyIndex = bodyIndex;
            Kind = kind;
        }
    }

    /// <summary>Per-step inputs the host supplies once. Fields are primitives so the struct is allocation-free.</summary>
    public readonly struct PopulationUpdateContext
    {
        public readonly int CityCount;
        public readonly double Time;
        public readonly float FocusX;
        public readonly float FocusZ;
        public readonly float FacingX;
        public readonly float FacingZ;
        public readonly bool HasFacing;
        public readonly float HourOfDay;

        public PopulationUpdateContext(int cityCount, double time, float focusX, float focusZ, float facingX,
            float facingZ, bool hasFacing, float hourOfDay)
        {
            CityCount = cityCount;
            Time = time;
            FocusX = focusX;
            FocusZ = focusZ;
            FacingX = facingX;
            FacingZ = facingZ;
            HasFacing = hasFacing;
            HourOfDay = hourOfDay;
        }
    }

    /// <summary>The host's answer for one city index: its records, its tier grid and its footprint.</summary>
    public readonly struct PopulationCityView
    {
        public readonly string Id;
        public readonly PopulationStore Store;
        public readonly MaterializationZones Zones;
        public readonly float CenterX;
        public readonly float CenterZ;
        public readonly float HalfExtentX;
        public readonly float HalfExtentZ;

        /// <summary>Seed the city's planner was created with; the read API uses it for the body-variant rule.</summary>
        public readonly int PlanSeed;

        public PopulationCityView(string id, PopulationStore store, MaterializationZones zones, float centerX,
            float centerZ, float halfExtentX, float halfExtentZ, int planSeed = 0)
        {
            Id = id;
            Store = store;
            Zones = zones;
            CenterX = centerX;
            CenterZ = centerZ;
            HalfExtentX = halfExtentX;
            HalfExtentZ = halfExtentZ;
            PlanSeed = planSeed;
        }

        public bool IsValid => Store != null && Zones != null;
    }

    /// <summary>What the runtime materialisers need from the host; keeps the planners free of Unity types.</summary>
    public interface IPopulationCityViewProvider
    {
        int CityCount { get; }

        bool TryGetCity(int index, out PopulationCityView view);

        /// <summary>Resolves a crowd/zombie person id back to its city record, or false when it is unknown.</summary>
        bool TryFindPerson(int personId, out PopulationCityView view, out int personIndex);
    }

    public enum PopulationZombieEventKind : byte
    {
        Death = 0,
        Collapsed = 1,
        Turned = 2
    }

    /// <summary>One turning-layer event, copied into a preallocated buffer by the staged zombie materialiser.</summary>
    public readonly struct PopulationZombieEvent
    {
        public readonly int PersonId;
        public readonly PopulationZombieEventKind Kind;
        public readonly float X;
        public readonly float Z;
        public readonly string BodyId;

        public PopulationZombieEvent(PopulationZombieEventKind kind, int personId, float x, float z, string bodyId)
        {
            Kind = kind;
            PersonId = personId;
            X = x;
            Z = z;
            BodyId = bodyId;
        }
    }

    /// <summary>
    ///     The staged zombie seam. The implementation needs the feat/uma-zombies types, so it lives in
    ///     <c>tools/offline/population-apply/Runtime/</c> and installs itself through
    ///     <see cref="PopulationZombieMaterializerFactory" /> when that branch is applied.
    /// </summary>
    public interface IPopulationZombieMaterializer : IDisposable
    {
        bool IsAvailable { get; }

        void BeginStep(double time, in PopulationCityView view);

        bool TrySpawnTurned(int personIndex, string bodyId, float x, float z);

        bool TrySpawnDormant(int personIndex, string bodyId, float x, float z, int seed);

        /// <summary>
        ///     Returns the live body known for <paramref name="personIndex" /> to the pool and reports its last
        ///     position. False when no live body is known (already gone, or not spawned by this materialiser).
        /// </summary>
        bool TryDespawn(int personIndex, out float x, out float z);

        /// <summary>Copies up to <paramref name="buffer" />.Length pending events and clears the queue.</summary>
        int DrainEvents(PopulationZombieEvent[] buffer);
    }

    /// <summary>
    ///     Optional cleanup half of a zombie materialiser, separate from <see cref="IPopulationZombieMaterializer" />
    ///     so an implementation that does not track its bodies still satisfies the main seam.
    /// </summary>
    public interface IPopulationZombieStoreCleanup
    {
        /// <summary>
        ///     Returns every body this materialiser spawned for <paramref name="store" /> to the host pool. The
        ///     host calls it before replacing a city's store, so no old person index stays in the scene.
        /// </summary>
        void DespawnFor(PopulationStore store);
    }

}
