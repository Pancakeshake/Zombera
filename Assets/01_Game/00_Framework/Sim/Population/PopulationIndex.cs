using System;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Per-cell bookkeeping for the aggregate outbreak step. The exposed list is maintained with a
    ///     swap-remove, so infecting a person costs O(1) and an outbreak tick never scans the whole city.
    ///     "Exposed" here means <see cref="PopulationStates.IsCellExposed" /> (Alive outside): a household
    ///     member Sheltering behind barricades is deliberately absent from the cell lists.
    /// </summary>
    public sealed class PopulationIndex
    {
        public readonly int CellCount;
        public readonly int[] CellPersons;
        public readonly int[] ExposedCount;
        public readonly int[][] Exposed;
        public int[] ExposedSlot;
        public readonly int[] TurnedCount;
        public readonly int[] InfectedCount;
        public int ExposedTotal;

        private readonly int[] _cellByPerson;

        public PopulationIndex(PopulationStore store, int cellCount)
        {
            _cellByPerson = store.CellId;
            CellCount = Math.Max(1, cellCount);
            CellPersons = new int[CellCount];
            ExposedCount = new int[CellCount];
            Exposed = new int[CellCount][];
            ExposedSlot = new int[store.PersonCount];
            TurnedCount = new int[CellCount];
            InfectedCount = new int[CellCount];
            Rebuild(store);
        }

        /// <summary>
        ///     Recomputes every cell count and the exposed lists from the store. Call after a delta save is applied,
        ///     because <see cref="PopulationDeltaCodec" /> changes states and cells behind this index.
        /// </summary>
        public void Rebuild(PopulationStore store)
        {
            Array.Clear(CellPersons, 0, CellPersons.Length);
            Array.Clear(ExposedCount, 0, ExposedCount.Length);
            Array.Clear(TurnedCount, 0, TurnedCount.Length);
            Array.Clear(InfectedCount, 0, InfectedCount.Length);
            ExposedTotal = 0;
            ExposedSlot = new int[store.PersonCount];

            for (var i = 0; i < store.PersonCount; i++)
            {
                var cell = store.CellId[i];
                if (cell >= 0 && cell < CellCount) CellPersons[cell]++;

                ExposedSlot[i] = -1;
                if (!PopulationStates.IsCellExposed(store.State[i])) continue;
                if (cell < 0 || cell >= CellCount) continue;
                ExposedCount[cell]++;
                ExposedTotal++;
            }

            for (var cell = 0; cell < CellCount; cell++)
                Exposed[cell] = ExposedCount[cell] == 0 ? Array.Empty<int>() : new int[ExposedCount[cell]];

            var fill = new int[CellCount];
            for (var i = 0; i < store.PersonCount; i++)
            {
                if (!PopulationStates.IsCellExposed(store.State[i])) continue;
                var cell = store.CellId[i];
                if (cell < 0 || cell >= CellCount) continue;
                var slot = fill[cell]++;
                Exposed[cell][slot] = i;
                ExposedSlot[i] = slot;
            }

            for (var i = 0; i < store.PersonCount; i++)
            {
                var cell = store.CellId[i];
                if (cell < 0 || cell >= CellCount) continue;
                var state = store.State[i];
                if (state == (int)PersonState.Turned) TurnedCount[cell]++;
                else if (state == (int)PersonState.Infected || state == (int)PersonState.Collapsed)
                    InfectedCount[cell]++;
            }
        }

        /// <summary>Removes a person from its cell's exposed list. Returns false when it was not exposed.</summary>
        public bool RemoveExposed(int person) => RemoveExposedFrom(person, ResolveCell(person));

        /// <summary>The <see cref="PopulationStore.PersonMoved" /> hook: moves one record's counts and exposed slot
        /// from <paramref name="from" /> to <paramref name="to" />, so the index matches a Rebuild without one.</summary>
        public void Move(int person, int state, int from, int to)
        {
            AddCounts(from, state, -1);
            AddCounts(to, state, 1);
            if (!PopulationStates.IsCellExposed(state)) return;
            RemoveExposedFrom(person, from);
            AddExposed(person, to);
        }

        private void AddCounts(int cell, int state, int delta)
        {
            if (cell < 0 || cell >= CellCount) return;
            CellPersons[cell] += delta;
            if (state == (int)PersonState.Turned) TurnedCount[cell] += delta;
            else if (state == (int)PersonState.Infected || state == (int)PersonState.Collapsed) InfectedCount[cell] += delta;
        }

        private void AddExposed(int person, int cell)
        {
            if (cell < 0 || cell >= CellCount || person >= ExposedSlot.Length) return;
            var count = ExposedCount[cell];
            if (count == Exposed[cell].Length) Array.Resize(ref Exposed[cell], Math.Max(4, count * 2));
            Exposed[cell][count] = person;
            ExposedSlot[person] = count;
            ExposedCount[cell] = count + 1;
            ExposedTotal++;
        }

        private bool RemoveExposedFrom(int person, int cell)
        {
            var slot = ExposedSlot[person];
            if (slot < 0) return false;
            if (cell < 0) return false;

            var list = Exposed[cell];
            var last = --ExposedCount[cell];
            var moved = list[last];
            list[slot] = moved;
            ExposedSlot[moved] = slot;
            ExposedSlot[person] = -1;
            ExposedTotal--;
            return true;
        }

        public int PickExposed(int cell, DeterministicRng rng)
        {
            var count = ExposedCount[cell];
            if (count <= 0) return -1;
            return Exposed[cell][rng.NextInt(count)];
        }

        public int CellOf(int person)
        {
            return ResolveCell(person);
        }

        private int ResolveCell(int person)
        {
            if (_cellByPerson == null) return -1;
            if (person < 0 || person >= _cellByPerson.Length) return -1;
            var cell = _cellByPerson[person];
            return cell >= 0 && cell < CellCount ? cell : -1;
        }
    }
}
