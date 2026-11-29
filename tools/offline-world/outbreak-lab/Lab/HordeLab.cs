// HordeLab.cs - O2 claim-bridge driver over the real PopulationStore. Every step tick it releases members that
// stopped being Turned, forms one horde per zone from its densest dense cells via TryClaimZombies, and drifts each horde
// through PopulationStore.ShiftMembers -> MovePerson. Audit() (HordeLab.Audit.cs) checks the O2 invariants.
using System;
using System.Collections.Generic;
using Zombera.World.Population;

namespace Zombera.OutbreakLab
{
    internal sealed class LabHorde
    {
        public int[] ids = new int[HordeLab.MaxStrength];
        public int count;
        public float centreX, centreZ;
        public int homeZone;
        public HordeState state;
        // wayCell is the next cell centre on the graph; routeGoal is the goal it was picked for.
        public int wayCell, goalCell = -1, routeGoal = -1;
        public float holdUntil, lastNoise;
    }

    internal enum HordeState { Drifting, Attracted, Returning }

    internal sealed partial class HordeLab
    {
        public const int MaxStrength = 120;
        private const int FormMinTurned = 30;
        private const int DisperseBelow = 12;

        public readonly List<LabHorde> Hordes = new();
        public int Formed, Violations;
        public long Crossings;
        public string FirstViolation;
        public int Merges, WaypointMoves, GraphViolations;
        /// <summary>Horde-ticks spent in each cell, for the zone heatmap.</summary>
        public readonly int[] Visits;
        // Checks switch forming off to follow one horde; the rest are design numbers (section 4).
        internal bool Forming = true;
        internal float KeepSeconds = 30f, ReturnAfterSeconds = 120f, MergeMeters = 25f;
        private float _clock;
        private int[] _zoneTurned;

        private readonly PopulationStore _store;
        private readonly PopulationIndex _index;
        private readonly DensityField _field;
        private readonly DeterministicRng _rng;
        private readonly int[] _order;
        private readonly int[] _scratch = new int[MaxStrength];

        public HordeLab(OutbreakStep step, int seed)
        {
            _store = step.Store;
            _index = step.Index;
            _field = step.Density;
            _rng = new DeterministicRng((ulong)(uint)seed * 0xA24BAED4963EE407UL ^ 0x0DD0B0DEUL);
            _order = new int[_field.CellCount];
            _store.PersonMoved += (_, _, _) => Crossings++;
            InitAudit();
            InitNoise(step, seed);
            InitSiege(step, seed);
            _zoneTurned = new int[Zones.Zones.Count];
            Visits = new int[_field.CellCount];
        }

        public int ClaimedTotal
        {
            get
            {
                var total = 0;
                foreach (var horde in Hordes) total += horde.count;
                return total;
            }
        }

        public void Tick()
        {
            TickNoise();
            for (var i = Hordes.Count - 1; i >= 0; i--) Prune(i);
            _clock += OutbreakStep.TickSeconds;
            if (Forming) TryForm();
            foreach (var horde in Hordes) Drift(horde);
            MergeClose();
            TickSiege();
            foreach (var horde in Hordes) Visits[CellOf(horde)]++;
        }

        // A member that died (or otherwise left Turned) is released, so its body never counts twice.
        private void Prune(int hordeIndex)
        {
            var horde = Hordes[hordeIndex];
            for (var i = horde.count - 1; i >= 0; i--)
            {
                if (_store.State[horde.ids[i]] == (int)PersonState.Turned) continue;
                _scratch[0] = horde.ids[i];
                _store.ReleaseZombies(_scratch, 1);
                horde.ids[i] = horde.ids[--horde.count];
            }

            if (horde.count >= DisperseBelow) return;
            _store.ReleaseZombies(horde.ids, horde.count);
            Hordes.RemoveAt(hordeIndex);
        }

        // Design section 4 "Forming": one horde per zone, claimed from the zone's dense cells once
        // they hold FormMinTurned turned. A zone keeps its horde while that horde lives, wherever it roams.
        private void TryForm()
        {
            Array.Clear(_zoneTurned, 0, _zoneTurned.Length);
            for (var cell = 0; cell < _index.CellCount; cell++)
                if (Zones.DenseCell[cell]) _zoneTurned[Zones.ZoneOfCell(cell)] += _index.TurnedCount[cell];

            var sorted = false;
            foreach (var zone in Zones.Zones)
            {
                if (_zoneTurned[zone.ZoneId] < FormMinTurned || HasHome(zone.ZoneId)) continue;
                if (!sorted) SortCellsByTurned();
                sorted = true;
                FormIn(zone.ZoneId, _zoneTurned[zone.ZoneId]);
            }
        }

        private bool HasHome(int zoneId)
        {
            foreach (var horde in Hordes)
                if (horde.homeZone == zoneId) return true;
            return false;
        }

        private void FormIn(int zoneId, int turned)
        {
            var horde = new LabHorde { homeZone = zoneId };
            var target = Math.Min(MaxStrength, (int)Math.Floor(0.6 * turned));
            for (var i = 0; i < _order.Length && horde.count < target; i++)
            {
                var cell = _order[i];
                if (_index.TurnedCount[cell] == 0) break;
                if (!Zones.DenseCell[cell] || Zones.ZoneOfCell(cell) != zoneId) continue;
                var got = _store.TryClaimZombies(cell, target - horde.count, _scratch);
                Array.Copy(_scratch, 0, horde.ids, horde.count, got);
                horde.count += got;
            }

            if (horde.count < DisperseBelow)
            {
                _store.ReleaseZombies(horde.ids, horde.count);
                return;
            }

            PlaceAtCentre(horde);
            horde.wayCell = CellOf(horde);
            Hordes.Add(horde);
            Formed++;
        }

        private void SortCellsByTurned()
        {
            for (var i = 0; i < _order.Length; i++) _order[i] = i;
            var turned = _index.TurnedCount;
            Array.Sort(_order, (a, b) => turned[a] != turned[b] ? turned[b].CompareTo(turned[a]) : a.CompareTo(b));
        }

        private void PlaceAtCentre(LabHorde horde)
        {
            double x = 0, z = 0;
            for (var i = 0; i < horde.count; i++)
            {
                x += _store.X[horde.ids[i]];
                z += _store.Z[horde.ids[i]];
            }

            horde.centreX = (float)(x / horde.count);
            horde.centreZ = (float)(z / horde.count);
        }
    }
}
