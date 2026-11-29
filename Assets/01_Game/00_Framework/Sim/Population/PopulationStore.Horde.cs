using System;

namespace Zombera.World.Population
{
    // PopulationStore.Horde.cs - the horde claim bridge (docs/zombie-hordes-design.md section 2). The horde layer
    // claims Turned records instead of counting them, and moves members only through MovePerson, so the cell
    // index, the per-cell lists and later spawn positions follow the records by construction.
    public sealed partial class PopulationStore
    {
        /// <summary>Raised by <see cref="MovePerson" /> when a record changes cell: (person, fromCell, toCell).</summary>
        public event Action<int, int, int> PersonMoved;

        public bool IsHordeMember(int person) => (Flags[person] & (int)PersonFlags.HordeMember) != 0;

        /// <summary>Claims up to <paramref name="count" /> unclaimed Turned records in <paramref name="cell" />,
        /// writes their store indices to <paramref name="buffer" /> and returns how many were claimed.</summary>
        public int TryClaimZombies(int cell, int count, int[] buffer)
        {
            if (PeopleByCell == null) throw new InvalidOperationException("BuildPeopleByCell before claiming zombies.");
            if (buffer == null || cell < 0 || cell >= PeopleByCell.Length) return 0;

            var limit = Math.Min(count, buffer.Length);
            var people = PeopleByCell[cell];
            var claimed = 0;
            for (var i = 0; i < people.Length && claimed < limit; i++)
            {
                var person = people[i];
                if (State[person] != (int)PersonState.Turned || IsHordeMember(person)) continue;
                Flags[person] |= (int)PersonFlags.HordeMember;
                buffer[claimed++] = person;
            }

            return claimed;
        }

        /// <summary>Clears the claim on the first <paramref name="count" /> ids. Returns how many were claimed.</summary>
        public int ReleaseZombies(int[] ids, int count)
        {
            var released = 0;
            for (var i = 0; i < count; i++)
            {
                var person = ids[i];
                if (person < 0 || person >= PersonCount || !IsHordeMember(person)) continue;
                Flags[person] &= ~(int)PersonFlags.HordeMember;
                released++;
            }

            return released;
        }

        /// <summary>The only way a record changes place after generation: keeps <see cref="PeopleByCell" /> and
        /// every <see cref="PersonMoved" /> listener (the outbreak index) in step with the record.</summary>
        public void MovePerson(int person, int cell, float x, float z)
        {
            if (person < 0 || person >= PersonCount) return;
            X[person] = x;
            Z[person] = z;
            var from = CellId[person];
            if (from == cell) return;

            CellId[person] = cell;
            MoveInPeopleByCell(person, from, cell);
            PersonMoved?.Invoke(person, from, cell);
        }

        /// <summary>One horde drift step: shifts every member by (dx, dz), clamped inside the field.</summary>
        public void ShiftMembers(int[] ids, int count, float dx, float dz, DensityField field)
        {
            var maxX = field.MinX + field.Columns * field.CellSizeMeters - 0.01f;
            var maxZ = field.MinZ + field.Rows * field.CellSizeMeters - 0.01f;
            for (var i = 0; i < count; i++)
            {
                var person = ids[i];
                var x = Math.Clamp(X[person] + dx, field.MinX, maxX);
                var z = Math.Clamp(Z[person] + dz, field.MinZ, maxZ);
                MovePerson(person, field.CellIndexAt(x, z), x, z);
            }
        }

        // shortcut: copies the two cell lists per crossing to keep BuildPeopleByCell's ascending order;
        // switch to slack-capacity lists if crossings show up in a profile.
        private void MoveInPeopleByCell(int person, int from, int to)
        {
            if (PeopleByCell == null) return;
            if (from >= 0 && from < PeopleByCell.Length) PeopleByCell[from] = Without(PeopleByCell[from], person);
            if (to >= 0 && to < PeopleByCell.Length) PeopleByCell[to] = With(PeopleByCell[to], person);
        }

        private static int[] Without(int[] people, int person)
        {
            var at = Array.BinarySearch(people, person);
            if (at < 0) return people;
            var result = people.Length == 1 ? Array.Empty<int>() : new int[people.Length - 1];
            Array.Copy(people, 0, result, 0, at);
            Array.Copy(people, at + 1, result, at, people.Length - at - 1);
            return result;
        }

        private static int[] With(int[] people, int person)
        {
            var at = Array.BinarySearch(people, person);
            if (at >= 0) return people;
            at = ~at;
            var result = new int[people.Length + 1];
            Array.Copy(people, 0, result, 0, at);
            result[at] = person;
            Array.Copy(people, at, result, at + 1, people.Length - at);
            return result;
        }
    }
}
