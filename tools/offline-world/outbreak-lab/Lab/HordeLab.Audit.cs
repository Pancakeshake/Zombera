// HordeLab.Audit.cs - the O2 gate: no phantom or double claims, no claimed non-Turned record (a death never
// counts twice), every member's cell matches its position, and the outbreak index plus PeopleByCell equal a
// fresh recount after MovePerson. AuditSelfCheck/ContractCheck are the negative controls and API contract.
using System;
using Zombera.Tests.Population;
using Zombera.World.Population;

namespace Zombera.OutbreakLab
{
    internal sealed partial class HordeLab
    {
        private bool[] _seen;
        private int[] _persons, _turned, _infected, _exposed;

        private void InitAudit()
        {
            _seen = new bool[_store.PersonCount];
            var cells = _index.CellCount;
            _persons = new int[cells];
            _turned = new int[cells];
            _infected = new int[cells];
            _exposed = new int[cells];
        }

        public void Audit()
        {
            AuditMembers();
            Recount();
            AuditIndexCounts();
            AuditExposedLists();
            AuditPeopleByCell();
        }

        private void Fail(string what)
        {
            Violations++;
            FirstViolation ??= what;
        }

        private void AuditMembers()
        {
            Array.Clear(_seen, 0, _seen.Length);
            var held = 0;
            foreach (var horde in Hordes)
            {
                for (var i = 0; i < horde.count; i++) AuditMember(horde.ids[i]);
                held += horde.count;
            }

            var flagged = _store.CountFlag((int)PersonFlags.HordeMember);
            if (held != flagged) Fail($"phantom claim: {flagged} flagged vs {held} held");
        }

        private void AuditMember(int id)
        {
            if (_seen[id]) Fail($"double claim: person {id}");
            _seen[id] = true;
            if (!_store.IsHordeMember(id)) Fail($"unflagged member {id}");
            if (_store.State[id] != (int)PersonState.Turned) Fail($"member {id} not Turned (state {_store.State[id]})");
            if (_store.CellId[id] != _field.CellIndexAt(_store.X[id], _store.Z[id])) Fail($"member {id} cell off its position");
        }

        private void Recount()
        {
            Array.Clear(_persons, 0, _persons.Length);
            Array.Clear(_turned, 0, _turned.Length);
            Array.Clear(_infected, 0, _infected.Length);
            Array.Clear(_exposed, 0, _exposed.Length);
            for (var person = 0; person < _store.PersonCount; person++)
            {
                var cell = _store.CellId[person];
                if (cell < 0 || cell >= _persons.Length) continue;
                var state = _store.State[person];
                _persons[cell]++;
                if (state == (int)PersonState.Turned) _turned[cell]++;
                if (state == (int)PersonState.Infected || state == (int)PersonState.Collapsed) _infected[cell]++;
                if (PopulationStates.IsCellExposed(state)) _exposed[cell]++;
            }
        }

        private void AuditIndexCounts()
        {
            var exposedTotal = 0;
            for (var cell = 0; cell < _persons.Length; cell++)
            {
                exposedTotal += _exposed[cell];
                if (_index.CellPersons[cell] != _persons[cell]) Fail($"cell {cell} persons {_index.CellPersons[cell]} != {_persons[cell]}");
                if (_index.TurnedCount[cell] != _turned[cell]) Fail($"cell {cell} turned {_index.TurnedCount[cell]} != {_turned[cell]}");
                if (_index.InfectedCount[cell] != _infected[cell]) Fail($"cell {cell} infected {_index.InfectedCount[cell]} != {_infected[cell]}");
                if (_index.ExposedCount[cell] != _exposed[cell]) Fail($"cell {cell} exposed {_index.ExposedCount[cell]} != {_exposed[cell]}");
            }

            if (_index.ExposedTotal != exposedTotal) Fail($"exposed total {_index.ExposedTotal} != {exposedTotal}");
        }

        private void AuditExposedLists()
        {
            for (var cell = 0; cell < _persons.Length; cell++)
            {
                for (var slot = 0; slot < _index.ExposedCount[cell]; slot++)
                {
                    var person = _index.Exposed[cell][slot];
                    if (_store.CellId[person] != cell || _index.ExposedSlot[person] != slot) Fail($"exposed list cell {cell} slot {slot} stale");
                }
            }
        }

        // Equal to a fresh BuildPeopleByCell: same length, ascending, and every entry in its own cell.
        private void AuditPeopleByCell()
        {
            for (var cell = 0; cell < _persons.Length; cell++)
            {
                var people = _store.PeopleByCell[cell];
                if (people.Length != _persons[cell]) Fail($"PeopleByCell[{cell}] holds {people.Length} != {_persons[cell]}");
                for (var i = 0; i < people.Length; i++)
                {
                    if (_store.CellId[people[i]] != cell || (i > 0 && people[i] <= people[i - 1])) Fail($"PeopleByCell[{cell}] entry {i} wrong");
                }
            }
        }

        /// <summary>Negative control: each injected fault must be caught, and a clean primed run must pass.</summary>
        public static bool AuditSelfCheck()
        {
            return Catches(lab => lab._store.Flags[FirstInState(lab._store, PersonState.Alive)] |= (int)PersonFlags.HordeMember)
                && Catches(lab => lab._store.CellId[lab.Hordes[0].ids[0]] = (lab._store.CellId[lab.Hordes[0].ids[0]] + 1) % lab._index.CellCount)
                && Catches(lab => lab.Hordes.Add(CopyOfFirstMember(lab)))
                && Catches(lab => lab._store.State[lab.Hordes[0].ids[0]] = (int)PersonState.Dead);
        }

        private static bool Catches(Action<HordeLab> fault)
        {
            var lab = Primed(1);
            lab.Audit();
            if (lab.Violations != 0 || lab.Hordes.Count == 0) return false;
            fault(lab);
            lab.Audit();
            return lab.Violations > 0;
        }

        /// <summary>Claim, re-claim, release and same-cell move behave as the design's claim API.</summary>
        public static bool ContractCheck()
        {
            var lab = Primed(2);
            var store = lab._store;
            foreach (var horde in lab.Hordes) store.ReleaseZombies(horde.ids, horde.count);
            lab.Hordes.Clear();
            if (store.CountFlag((int)PersonFlags.HordeMember) != 0) return false;

            lab.SortCellsByTurned();
            var cell = lab._order[0];
            var turned = lab._index.TurnedCount[cell];
            var first = new int[1000];
            var claimed = store.TryClaimZombies(cell, first.Length, first);
            var again = store.TryClaimZombies(cell, first.Length, new int[1000]);
            var released = store.ReleaseZombies(first, claimed);
            var releasedTwice = store.ReleaseZombies(first, claimed);
            var crossings = lab.Crossings;
            store.MovePerson(first[0], store.CellId[first[0]], store.X[first[0]], store.Z[first[0]]);
            lab.Audit();
            return turned > 0 && claimed == turned && again == 0 && released == claimed && releasedTwice == 0
                && lab.Crossings == crossings && lab.Violations == 0;
        }

        private static HordeLab Primed(int seed)
        {
            var field = PopulationTestFixture.Field();
            var store = OutbreakSweep.NewCity(seed, field);
            var step = new OutbreakStep(store, field, seed);
            var lab = new HordeLab(step, seed);
            var now = 0f;
            for (var day = 1; day <= 30 && lab.Hordes.Count == 0; day++) now = OutbreakSweep.RunDay(step, day, now);
            return lab;
        }

        private static int FirstInState(PopulationStore store, PersonState state)
        {
            for (var i = 0; i < store.PersonCount; i++)
            {
                if (store.State[i] == (int)state) return i;
            }

            return 0;
        }

        private static LabHorde CopyOfFirstMember(HordeLab lab)
        {
            var copy = new LabHorde { count = 1 };
            copy.ids[0] = lab.Hordes[0].ids[0];
            return copy;
        }
    }
}
