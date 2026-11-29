using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Struct-of-arrays population records. One person is a fixed set of primitive columns and one
    ///     household is a contiguous member range, so an outbreak tick touches only the arrays it changes.
    ///     Pure C# on purpose: this type can move into Assets/ unchanged.
    /// </summary>
    public sealed partial class PopulationStore
    {
        private const int InitialCapacity = 256;

        public int PersonCount;
        public int[] PersonId = new int[InitialCapacity];
        public int[] HouseholdId = new int[InitialCapacity];

        /// <summary>
        ///     Ordinal this store was generated with. <see cref="PersonId" /> packs it into the high bits, so a
        ///     person id is unique across every city of the world; the arrays themselves stay local-indexed.
        /// </summary>
        public int CityOrdinal;

        /// <summary>Index into the city's <see cref="HouseRecord" /> list of this person's home.</summary>
        public int[] HomeHouseId = new int[InitialCapacity];

        public int[] BodyId = new int[InitialCapacity];
        public int[] State = new int[InitialCapacity];
        public int[] CellId = new int[InitialCapacity];
        public float[] X = new float[InitialCapacity];
        public float[] Z = new float[InitialCapacity];
        public float[] RiseAt = new float[InitialCapacity];
        public int[] Flags = new int[InitialCapacity];

        /// <summary>Index of the daytime workplace house, or -1. Workers are always residents too.</summary>
        public int[] WorkHouse = new int[InitialCapacity];

        /// <summary>
        ///     One <see cref="PersonOccupation" /> value per record. Derived at generation and deliberately NOT
        ///     part of the delta save, so a restored city regenerates the same officers from the seed.
        /// </summary>
        public byte[] Occupation = new byte[InitialCapacity];

        public int HouseholdCount;
        public int[] HouseholdHouseId = new int[InitialCapacity];
        public int[] HouseholdCell = new int[InitialCapacity];
        public int[] MemberStart = new int[InitialCapacity];
        public int[] MemberCount = new int[InitialCapacity];
        public int[] SummaryState = new int[InitialCapacity];
        public bool[] Barricaded = new bool[InitialCapacity];

        /// <summary>
        ///     All persons grouped by cell: built after generation, and rebuilt only when the owned-house clamp
        ///     moves a record to another cell.
        /// </summary>
        public int[][] PeopleByCell;

        /// <summary>Density grid the records were generated in; needed to refresh a cell after a move.</summary>
        public DensityField Field;

        /// <summary>
        ///     The city's live house list (set by <see cref="PopulationGenerator" />), so the outbreak step can
        ///     clamp records out of an owned house without the host threading the list through every call.
        /// </summary>
        public IList<HouseRecord> Houses;

        /// <summary>Records moved out of an owned house's footprint + margin. Reporting/diagnostics only.</summary>
        public int OwnedHouseExclusionMoves;

        /// <summary>Owned-house moves counted by the state the record kept (index = <see cref="PersonState" />).</summary>
        public readonly int[] OwnedHouseExclusionMovesByState = new int[PopulationStates.Count];

        public int AddPerson(int personId, int householdId, int homeHouseId, int bodyId, int state, int cellId,
            float x, float z, float riseAt, int flags)
        {
            EnsurePersonCapacity(PersonCount + 1);
            var index = PersonCount++;
            PersonId[index] = personId;
            HouseholdId[index] = householdId;
            HomeHouseId[index] = homeHouseId;
            BodyId[index] = bodyId;
            State[index] = state;
            CellId[index] = cellId;
            X[index] = x;
            Z[index] = z;
            RiseAt[index] = riseAt;
            Flags[index] = flags;
            WorkHouse[index] = -1;
            Occupation[index] = (byte)PersonOccupation.None;
            return index;
        }

        public void SetWorkHouse(int person, int houseIndex)
        {
            if (person < 0 || person >= PersonCount) return;
            WorkHouse[person] = houseIndex;
            if (houseIndex >= 0) Flags[person] |= (int)PersonFlags.DaytimeOccupant;
        }

        public int AddHousehold(int houseIndex, int houseCell, int memberStart, int memberCount, bool barricaded,
            int summaryState)
        {
            EnsureHouseholdCapacity(HouseholdCount + 1);
            var index = HouseholdCount++;
            HouseholdHouseId[index] = houseIndex;
            HouseholdCell[index] = houseCell;
            MemberStart[index] = memberStart;
            MemberCount[index] = memberCount;
            Barricaded[index] = barricaded;
            SummaryState[index] = summaryState;
            return index;
        }

        public void BuildPeopleByCell(int cellCount)
        {
            var counts = new int[cellCount];
            for (var i = 0; i < PersonCount; i++)
            {
                var cell = CellId[i];
                if (cell >= 0 && cell < cellCount) counts[cell]++;
            }

            PeopleByCell = new int[cellCount][];
            for (var cell = 0; cell < cellCount; cell++)
                PeopleByCell[cell] = counts[cell] == 0 ? Array.Empty<int>() : new int[counts[cell]];

            var fill = new int[cellCount];
            for (var i = 0; i < PersonCount; i++)
            {
                var cell = CellId[i];
                if (cell < 0 || cell >= cellCount) continue;
                PeopleByCell[cell][fill[cell]++] = i;
            }
        }

        public int CountState(int state)
        {
            var count = 0;
            for (var i = 0; i < PersonCount; i++)
                if (State[i] == state) count++;
            return count;
        }

        public int CountFlag(int flag)
        {
            var count = 0;
            for (var i = 0; i < PersonCount; i++)
                if ((Flags[i] & flag) != 0) count++;
            return count;
        }

        public int CountExposed()
        {
            var count = 0;
            for (var i = 0; i < PersonCount; i++)
                if (PopulationStates.IsExposed(State[i])) count++;
            return count;
        }

        /// <summary>Ever-infected people who did NOT start in a barricaded household.</summary>
        public int CountEverInfectedRegular()
        {
            var count = 0;
            for (var i = 0; i < PersonCount; i++)
            {
                if ((Flags[i] & (int)PersonFlags.Barricaded) != 0) continue;
                var state = State[i];
                if (state == (int)PersonState.Infected || state == (int)PersonState.Collapsed
                    || state == (int)PersonState.Turned || state == (int)PersonState.Dead) count++;
            }

            return count;
        }

        /// <summary>Fills <paramref name="counts" /> (length 7) with the state histogram and returns its sum.</summary>
        public int CollectStateCounts(int[] counts)
        {
            Array.Clear(counts, 0, PopulationStates.Count);
            for (var i = 0; i < PersonCount; i++)
            {
                var state = State[i];
                if (state >= 0 && state < PopulationStates.Count) counts[state]++;
            }

            var total = 0;
            for (var i = 0; i < PopulationStates.Count; i++) total += counts[i];
            return total;
        }

        /// <summary>
        ///     Applies a house ownership change and, when the house becomes owned, evicts its NPC family with the
        ///     one documented rule (rehome first, Fled when no free residential house exists). The house record's
        ///     <see cref="HouseRecord.OwnedByPlayer" /> is updated before any destination is chosen.
        /// </summary>
        public OwnershipEviction OnHouseOwnershipChanged(IList<HouseRecord> houses, int houseId, bool ownedByPlayer)
        {
            return HouseOwnership.Apply(this, houses, houseId, ownedByPlayer);
        }

        /// <summary>
        ///     Re-clamps every record out of every owned house. Called at the top of an outbreak tick so a drift
        ///     (or any other host-side placement) can never leave a record inside a house the spawner refuses.
        ///     Returns the number of records moved.
        /// </summary>
        public int ClampOwnedHouseExclusions()
        {
            if (Houses == null || !OwnedHouseExclusion.HasOwnedHouse(Houses)) return 0;
            return OwnedHouseExclusion.Apply(this, Houses).Moved;
        }

        /// <summary>Recomputes one household's summary from its members. Returns the new summary state.</summary>
        public int RefreshHouseholdState(int householdId)
        {
            var start = MemberStart[householdId];
            var count = MemberCount[householdId];
            var exposed = 0;
            var infected = 0;
            var turned = 0;
            for (var m = 0; m < count; m++)
            {
                var state = State[start + m];
                if (PopulationStates.IsExposed(state)) exposed++;
                else if (state == (int)PersonState.Infected || state == (int)PersonState.Collapsed) infected++;
                else if (state == (int)PersonState.Turned) turned++;
            }

            int summary;
            if (exposed == 0 && infected == 0 && turned == 0) summary = (int)HouseholdState.Empty;
            else if (turned > 0) summary = (int)HouseholdState.Overrun;
            else if (infected > 0) summary = (int)HouseholdState.Infected;
            else if (Barricaded[householdId]) summary = (int)HouseholdState.Barricaded;
            else summary = (int)HouseholdState.Safe;

            SummaryState[householdId] = summary;
            return summary;
        }

        private void EnsurePersonCapacity(int required)
        {
            if (required <= PersonId.Length) return;
            var previous = PersonId.Length;
            var next = Math.Max(required, previous * 2);
            Array.Resize(ref PersonId, next);
            Array.Resize(ref HouseholdId, next);
            Array.Resize(ref HomeHouseId, next);
            Array.Resize(ref BodyId, next);
            Array.Resize(ref State, next);
            Array.Resize(ref CellId, next);
            Array.Resize(ref X, next);
            Array.Resize(ref Z, next);
            Array.Resize(ref RiseAt, next);
            Array.Resize(ref Flags, next);
            Array.Resize(ref WorkHouse, next);
            Array.Resize(ref Occupation, next);
            for (var i = previous; i < next; i++)
            {
                WorkHouse[i] = -1;
                Occupation[i] = (byte)PersonOccupation.None;
            }
        }

        private void EnsureHouseholdCapacity(int required)
        {
            if (required <= HouseholdHouseId.Length) return;
            var next = Math.Max(required, HouseholdHouseId.Length * 2);
            Array.Resize(ref HouseholdHouseId, next);
            Array.Resize(ref HouseholdCell, next);
            Array.Resize(ref MemberStart, next);
            Array.Resize(ref MemberCount, next);
            Array.Resize(ref SummaryState, next);
            Array.Resize(ref Barricaded, next);
        }
    }
}
