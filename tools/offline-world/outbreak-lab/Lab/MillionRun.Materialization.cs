// Fixed-player spatial queries and independent body ledgers for the million-person run.
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Zombera.World.Population;

namespace Zombera.OutbreakLab
{
    internal static partial class MillionRun
    {
        internal struct DayCounts
        {
            public int day, cap, alive, infected, dead, materialized;
        }

        internal sealed class Materialization
        {
            public readonly Tier[] Tiers = new Tier[Program.Tiers.Length];
            public int MaxEligible { get; private set; }
            private readonly PopulationStore _store;
            private readonly int[] _cells;
            private readonly int[] _requests;
            private readonly float _playerX, _playerZ, _radiusSquared;

            public Materialization(PopulationStore store, DensityField field, float radius)
            {
                _store = store;
                var densest = 0;
                for (var cell = 1; cell < field.CellCount; cell++)
                    if (store.PeopleByCell[cell].Length > store.PeopleByCell[densest].Length) densest = cell;

                _playerX = field.CellCenterX(densest);
                _playerZ = field.CellCenterZ(densest);
                _radiusSquared = radius * radius;
                _cells = NearbyCells(field, radius);
                _requests = new int[store.PersonCount];
                for (var i = 0; i < Tiers.Length; i++)
                    Tiers[i] = new Tier(Program.Tiers[i], store.PersonCount);
            }

            private int[] NearbyCells(DensityField field, float radius)
            {
                var min = field.CellIndexAt(_playerX - radius, _playerZ - radius);
                var max = field.CellIndexAt(_playerX + radius, _playerZ + radius);
                var minColumn = min % field.Columns;
                var maxColumn = max % field.Columns;
                var height = max / field.Columns - min / field.Columns + 1;
                var cells = new int[(maxColumn - minColumn + 1) * height];
                var index = 0;
                for (var row = min / field.Columns; row <= max / field.Columns; row++)
                    for (var col = minColumn; col <= maxColumn; col++)
                        cells[index++] = row * field.Columns + col;
                return cells;
            }

            internal bool Eligible(int person)
            {
                if (_store.State[person] != (int)PersonState.Turned) return false;
                var dx = _store.X[person] - _playerX;
                var dz = _store.Z[person] - _playerZ;
                return dx * dx + dz * dz <= _radiusSquared;
            }

            public void Tick()
            {
                var count = 0;
                foreach (var cell in _cells)
                    foreach (var person in _store.PeopleByCell[cell])
                        if (Eligible(person)) _requests[count++] = person;

                MaxEligible = Math.Max(MaxEligible, count);
                foreach (var tier in Tiers)
                {
                    ZombieCap.Configure(tier.cap);
                    tier.Tick(this, _store, _requests, count);
                }
            }

            public void EndDay(int day, int[] counts)
            {
                foreach (var tier in Tiers) tier.EndDay(day, counts);
            }
        }

        internal sealed class Tier
        {
            public readonly int cap;
            public int maxLive, capViolations, oneBodyViolations, conservationViolations;
            public long totalGrants, refusalsAtCap;
            public DayCounts day30;
            [JsonIgnore] public readonly DayCounts[] Days = new DayCounts[Program.Days];

            private readonly int _seeded;
            private readonly ZombieMaterializationLedger<object> _ledger = new();
            private readonly HashSet<int> _auditedIds;
            private readonly int[] _people;
            private readonly object[] _bodies;
            private readonly object _secondBody = new();
            private int _active, _uniqueTurned;

            public Tier(int cap, int seeded)
            {
                this.cap = cap;
                _seeded = seeded;
                _auditedIds = new HashSet<int>(cap);
                _people = new int[cap];
                _bodies = new object[cap];
                // Warm the ledger's backing dictionary before the tick loop and reuse distinct body tokens.
                for (var i = 0; i < cap; i++)
                {
                    _bodies[i] = new object();
                    _ledger.MarkLive(i, _bodies[i]);
                }
                _ledger.Clear();
            }

            internal void Tick(Materialization area, PopulationStore store, int[] requests, int count)
            {
                ReleaseDepartures(area, store);
                for (var i = 0; i < count; i++) Request(store, requests[i]);
                AuditOwners(store);
                maxLive = Math.Max(maxLive, _active);
                if (_active > cap || _ledger.Count > cap) capViolations++;
            }

            private void ReleaseDepartures(Materialization area, PopulationStore store)
            {
                for (var i = _active - 1; i >= 0; i--)
                {
                    var person = _people[i];
                    if (area.Eligible(person)) continue;
                    var released = _bodies[i];
                    if (!_ledger.Release(store.PersonId[person], released)) oneBodyViolations++;
                    _active--;
                    _people[i] = _people[_active];
                    _bodies[i] = _bodies[_active];
                    _bodies[_active] = released;
                }
            }

            private void Request(PopulationStore store, int person)
            {
                var id = store.PersonId[person];
                if (!_ledger.CanMaterialize(id, _active))
                {
                    if (_active == cap && !_ledger.TryGet(id, out _)) refusalsAtCap++;
                    return;
                }
                if (_active >= cap)
                {
                    capViolations++; // A faulty admission must fail the gate even with a bounded token pool.
                    return;
                }
                if (!_ledger.MarkLive(id, _bodies[_active]))
                {
                    oneBodyViolations++;
                    return;
                }
                _people[_active++] = person;
                totalGrants++;
                if (_ledger.MarkLive(id, _secondBody)) oneBodyViolations++;
            }

            private void AuditOwners(PopulationStore store)
            {
                _auditedIds.Clear();
                _uniqueTurned = 0;
                for (var i = 0; i < _active; i++)
                {
                    var person = _people[i];
                    var id = store.PersonId[person];
                    if (!_auditedIds.Add(id) || !_ledger.TryGet(id, out var body) || !ReferenceEquals(body, _bodies[i]))
                    {
                        oneBodyViolations++;
                        continue;
                    }
                    if (store.State[person] == (int)PersonState.Turned) _uniqueTurned++;
                }
                if (_ledger.Count != _active) oneBodyViolations++;
            }

            internal void EndDay(int day, int[] counts)
            {
                var row = new DayCounts
                {
                    day = day,
                    cap = cap,
                    alive = counts[(int)PersonState.Alive] + counts[(int)PersonState.Sheltering] + counts[(int)PersonState.Fled],
                    infected = counts[(int)PersonState.Infected] + counts[(int)PersonState.Collapsed] + counts[(int)PersonState.Turned] - _uniqueTurned,
                    dead = counts[(int)PersonState.Dead],
                    materialized = _active
                };
                if (row.alive + row.infected + row.dead + row.materialized != _seeded) conservationViolations++;
                Days[day - 1] = row;
                if (day == Program.Days) day30 = row;
            }
        }
    }
}
