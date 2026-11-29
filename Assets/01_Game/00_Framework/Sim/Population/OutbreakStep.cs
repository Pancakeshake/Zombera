// OutbreakStep.cs
// Scope: one 10 s outbreak step over population records — state, seeding and the per-person transition
// bookkeeping. Spread and the time-driven household/cell transitions live in OutbreakStep.Spread.cs.
//
// Unity-free on purpose: no UnityEngine usings, so the offline simulator keeps compiling this file. The
// collapse-budget rules it used from uma-zombies' turning layer are behind IOutbreakSeedingPolicy; see
// OutbreakSeedingPolicy.cs for why.

using System;
using Zombera.Systems;

namespace Zombera.World.Population
{
    /// <summary>
    ///     One 10 s outbreak step over records. Seeding follows OutbreakGate's continuous progress through
    ///     the <see cref="IOutbreakSeedingPolicy" /> collapse budget; spread is an aggregate per-cell step so
    ///     the cost is O(cells + people who changed state), not O(population).
    /// </summary>
    public sealed partial class OutbreakStep
    {
        public const float TickSeconds = 10f;
        public const int DefaultStartDay = 2;
        public const float DefaultRampDays = 4f;

        /// <summary>
        ///     Daily collapse budget as a share of the still-living, one per outbreak phase. The user relaxed the
        ///     old day-5 target, so the saturated share is back to 0.40 (it had been raised to 0.85): the
        ///     schedule is 0.02/0.40/0.40 and full outbreak is expected later than day 5. The contact model is
        ///     unchanged. See report.json "outbreakCalibration".
        /// </summary>
        public const float IncipientCollapseShare = 0.02f;

        public const float EscalatingCollapseShare = 0.40f;
        public const float SaturatedCollapseShare = 0.40f;

        /// <summary>Mass-action contact constant for the per-cell spread step (unchanged by the bedroom rule).</summary>
        public const float DefaultContactRatePerSecond = 2e-5f;

        public float ContactRatePerSecond = DefaultContactRatePerSecond;
        public int SeedCapPerTick = 128;
        public int InfectionCapPerTick = 2048;
        public int PerCellInfectionCap = 64;
        public float IncubationMinSeconds = 45f;
        public float IncubationMaxSeconds = 120f;
        public float RiseMinSeconds = 5f;
        public float RiseMaxSeconds = 30f;
        public float DeathChanceOnTurn = 0.06f;
        public float DeathDelayMinSeconds = 20f;
        public float DeathDelayMaxSeconds = 180f;
        public int StartDay = DefaultStartDay;
        public float RampDays = DefaultRampDays;

        /// <summary>
        ///     Per-tick chance that a barricaded household is overrun, multiplied by the turned share of the
        ///     household's cell. Low on purpose: most barricaded families are expected to last to day 7.
        /// </summary>
        public float OverrunChancePerTick = 0.0015f;

        /// <summary>
        /// Design section 6 threshold: a barricaded household can only be overrun once its cell's turned
        /// outnumber its members by this ratio. Below it the roll is never made.
        /// </summary>
        public float OverrunDefenderRatio = 1.5f;

        /// <summary>
        /// Stage I-V taper on the daily collapse budget, indexed by <see cref="OutbreakEscalationStage"/>. Stages
        /// I-III keep the phase shares, Stage IV cuts them to a tenth, and Stage V stops the budget
        /// (Owed rounds up, so any share above 0 still takes one person a day until nobody is left).
        /// </summary>
        public float[] StageCollapseScale = { 0f, 1f, 1f, 1f, 0.1f, 0f };

        public long SeededTotal;
        public long HouseholdInfections;
        public long CellInfections;
        public long TurnedTotal;
        public long DeadTotal;
        public int OverrunHouseholds;
        public int MaxPendingTransitions;
        public float LastProgress;

        public readonly PopulationStore Store;
        public readonly PopulationIndex Index;
        public readonly DensityField Density;
        public readonly IOutbreakSeedingPolicy Policy;

        private readonly DeterministicRng _rng;
        private readonly double[] _cellWeights;
        private readonly float[] _cellCarry;
        private readonly int[] _pending;
        private readonly int[] _pendingSlot;
        private readonly int[] _deathPending;
        private readonly int[] _deathSlot;
        private readonly int[] _activeHouseholds;
        private readonly bool[] _householdQueued;
        private readonly int[] _dirtyHouseholds;
        private readonly bool[] _dirty;
        private readonly int[] _barricades;

        private int _pendingCount;
        private int _deathCount;
        private int _activeCount;
        private int _dirtyCount;
        private int _barricadeCount;
        private int _seedDay = -1;
        private int _doneToday;
        private int _cellCursor;

        public OutbreakStep(PopulationStore store, DensityField density, int seed,
            IOutbreakSeedingPolicy policy = null)
        {
            Store = store;
            Density = density;
            Policy = policy ?? DefaultOutbreakSeedingPolicy.Instance;
            Index = new PopulationIndex(store, density.CellCount);
            store.PersonMoved += (person, from, to) => Index.Move(person, store.State[person], from, to);
            _rng = new DeterministicRng((ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ 0x5DEECE66DUL);
            _cellWeights = new double[density.CellCount];
            _cellCarry = new float[density.CellCount];
            _pending = new int[store.PersonCount + 1];
            _pendingSlot = new int[store.PersonCount];
            _deathPending = new int[store.PersonCount + 1];
            _deathSlot = new int[store.PersonCount];
            _activeHouseholds = new int[Math.Max(1, store.HouseholdCount)];
            _householdQueued = new bool[Math.Max(1, store.HouseholdCount)];
            _dirtyHouseholds = new int[Math.Max(1, store.HouseholdCount)];
            _dirty = new bool[Math.Max(1, store.HouseholdCount)];
            _barricades = new int[Math.Max(1, store.HouseholdCount)];
            for (var household = 0; household < store.HouseholdCount; household++)
            {
                if (!store.Barricaded[household]) continue;
                _barricades[_barricadeCount++] = household;
            }

            for (var i = 0; i < _pendingSlot.Length; i++)
            {
                _pendingSlot[i] = -1;
                _deathSlot[i] = -1;
            }
        }

        public int PendingTransitions => _pendingCount;
        public int ActiveHouseholds => _activeCount;
        public int OpenBarricades => _barricadeCount;

        /// <summary>
        ///     Runs a whole tick in one call. Kept for the offline simulation and for tests that do not need a
        ///     frame budget; semantically identical to <see cref="BeginTick" /> plus <see cref="AdvanceTick" />
        ///     with an unlimited budget.
        /// </summary>
        public void Step(int day, float dayFraction, float nowSeconds)
        {
            BeginTick(day, dayFraction, nowSeconds);
            while (!AdvanceTick(int.MaxValue))
            {
            }
        }

        private void RebuildCellWeights()
        {
            double total = 0.0;
            for (var cell = 0; cell < _cellWeights.Length; cell++)
            {
                total += Density.CellDensity(cell) * Index.ExposedCount[cell];
                _cellWeights[cell] = total;
            }
        }

        private int PickWeightedCell()
        {
            var last = _cellWeights.Length - 1;
            if (last < 0 || _cellWeights[last] <= 0.0) return -1;
            var roll = _rng.NextDouble() * _cellWeights[last];
            var low = 0;
            var high = last;
            while (low < high)
            {
                var mid = (low + high) >> 1;
                if (_cellWeights[mid] <= roll) low = mid + 1;
                else high = mid;
            }

            return low;
        }

        private int PickFromCell(int cell, OutbreakPhase phase)
        {
            var list = Index.Exposed[cell];
            var count = Index.ExposedCount[cell];
            if (count <= 0) return -1;

            // One draw, exactly as the linked CollapsePicker call consumed; the policy maps it to a position.
            var picked = Policy.PickCellCandidate(count, (int)phase, _rng.NextDouble());
            if (picked >= 0 && picked < count) return list[picked];
            return Index.PickExposed(cell, _rng);
        }

        /// <summary>Infects an Alive person. Sheltering members are not cell-exposed and are skipped.</summary>
        private bool Infect(int person, float nowSeconds)
        {
            if (!PopulationStates.IsCellExposed(Store.State[person])) return false;
            return SetInfected(person, nowSeconds);
        }

        /// <summary>Infects anyone still alive or sheltering; only an overrun of the household uses this.</summary>
        private bool InfectSealed(int person, float nowSeconds)
        {
            if (!PopulationStates.IsExposed(Store.State[person])) return false;
            return SetInfected(person, nowSeconds);
        }

        private bool SetInfected(int person, float nowSeconds)
        {
            var cell = Store.CellId[person];
            Index.RemoveExposed(person);
            if (cell >= 0 && cell < Index.CellCount) Index.InfectedCount[cell]++;
            Store.State[person] = (int)PersonState.Infected;
            Store.RiseAt[person] = nowSeconds + _rng.Range(IncubationMinSeconds, IncubationMaxSeconds);
            AddPending(person);
            QueueHousehold(Store.HouseholdId[person]);
            MarkDirty(Store.HouseholdId[person]);
            return true;
        }

        private bool HasInfectedMember(int household)
        {
            var start = Store.MemberStart[household];
            var count = Store.MemberCount[household];
            for (var m = 0; m < count; m++)
            {
                var state = Store.State[start + m];
                if (state == (int)PersonState.Infected || state == (int)PersonState.Collapsed
                                                         || state == (int)PersonState.Turned) return true;
            }

            return false;
        }

        private bool HasExposedMember(int household)
        {
            var start = Store.MemberStart[household];
            var count = Store.MemberCount[household];
            for (var m = 0; m < count; m++)
                if (PopulationStates.IsCellExposed(Store.State[start + m])) return true;
            return false;
        }

        private void AddPending(int person)
        {
            if (_pendingSlot[person] >= 0) return;
            _pending[_pendingCount] = person;
            _pendingSlot[person] = _pendingCount;
            _pendingCount++;
        }

        private void RemovePendingAt(int index)
        {
            var removed = _pending[index];
            var last = --_pendingCount;
            if (index != last)
            {
                var moved = _pending[last];
                _pending[index] = moved;
                _pendingSlot[moved] = index;
            }

            _pendingSlot[removed] = -1;
        }

        private void AddPendingDeath(int person)
        {
            if (_deathSlot[person] >= 0) return;
            _deathPending[_deathCount] = person;
            _deathSlot[person] = _deathCount;
            _deathCount++;
        }

        private void RemoveDeathAt(int index)
        {
            var removed = _deathPending[index];
            var last = --_deathCount;
            if (index != last)
            {
                var moved = _deathPending[last];
                _deathPending[index] = moved;
                _deathSlot[moved] = index;
            }

            _deathSlot[removed] = -1;
        }

        private void QueueHousehold(int household)
        {
            if (household < 0 || household >= _householdQueued.Length) return;
            if (_householdQueued[household]) return;
            _householdQueued[household] = true;
            _activeHouseholds[_activeCount++] = household;
        }

        private void RemoveActiveAt(int index)
        {
            var removed = _activeHouseholds[index];
            var last = --_activeCount;
            if (index != last) _activeHouseholds[index] = _activeHouseholds[last];
            _householdQueued[removed] = false;
        }

        private void MarkDirty(int household)
        {
            if (household < 0 || household >= _dirty.Length) return;
            if (_dirty[household]) return;
            _dirty[household] = true;
            _dirtyHouseholds[_dirtyCount++] = household;
        }

    }
}
