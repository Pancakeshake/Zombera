// OutbreakStep.Slice.cs
// Scope: resumable version of one outbreak tick. The stage machine below visits at most the caller's person
// budget per AdvanceTick call, so the Unity host can spread a 10 s tick across frames instead of paying for
// the whole city in one. Step() still runs the same stages with an unlimited budget, and the offline tests
// assert that both paths produce bit-identical records.
//
// NO ALLOCATION: every list and buffer was created in the constructor. A slice only advances cursors.
// Unity-free on purpose: no UnityEngine usings.

using System;
using Zombera.Systems;

namespace Zombera.World.Population
{
    public sealed partial class OutbreakStep
    {
        private enum TickStage
        {
            Idle,
            Transitions,
            Deaths,
            Seed,
            Households,
            Cells,
            Barricades,
            Flush,
            Done
        }

        private TickStage _stage;
        private int _sliceBudget;
        private int _sliceSpent;
        private float _sliceNow;
        private int _sliceDay;
        private float _sliceFraction;

        private int _cursor;
        private int _memberCursor;
        private bool _householdReady;
        private int _seedIndex;
        private int _seedRemaining;
        private OutbreakPhase _seedPhase;
        private int _spreadRemaining;
        private int _cellStart;
        private int _cellOffset;
        private int _cellNumber;
        private int _cellInfections;
        private bool _cellPicked;
        private int _flushCursor;

        /// <summary>True between <see cref="BeginTick" /> and the AdvanceTick call that finishes it.</summary>
        public bool TickInProgress => _stage != TickStage.Idle && _stage != TickStage.Done;

        /// <summary>Persons visited by the last <see cref="AdvanceTick" /> call (the frame's slice cost).</summary>
        public int LastSlicePersons { get; private set; }

        /// <summary>
        ///     Starts one tick. Exactly one tick may be in progress; the caller must drain it with
        ///     <see cref="AdvanceTick" /> before starting the next.
        /// </summary>
        public void BeginTick(int day, float dayFraction, float nowSeconds)
        {
            if (TickInProgress) RejectSecondBegin();

            // THE GATE IS THE ONLY CLOCK. This step keeps no schedule of its own: it used to hold a hard-coded
            // day-2 start, which ignored a rolled grace period and opened the population outbreak on day 2.
            StartDay = OutbreakGateRules.OutbreakStartDay;
            RampDays = OutbreakGateRules.RampDays;

            // An owned house is a permanent no-spawn zone. The step itself never places a position today, but a
            // host-side drift can, so a record found inside one is clamped out before the tick reads its cell.
            if (Store.ClampOwnedHouseExclusions() > 0) Index.Rebuild(Store);

            LastProgress = OutbreakGateRules.AllowsSpawningOnDay(day)
                ? OutbreakGateRules.ResolveOutbreakProgress(day, dayFraction, StartDay, RampDays)
                : 0f;

            _sliceNow = nowSeconds;
            _sliceDay = day;
            _sliceFraction = dayFraction;
            _sliceSpent = 0;
            _sliceBudget = 0;
            LastSlicePersons = 0;
            _cursor = _pendingCount - 1;
            _memberCursor = 0;
            _householdReady = false;
            _stage = TickStage.Transitions;
        }

        // Kept out of BeginTick (and out of the lint's "Tick" name match) so the per-tick method constructs nothing.
        private static void RejectSecondBegin() =>
            throw new InvalidOperationException("an outbreak tick is already in progress");

        /// <summary>
        ///     Runs stages until at most <paramref name="maxPersons" /> person visits have been spent, or the
        ///     tick completes. Returns true when the tick is complete. A budget below 1 is treated as 1.
        /// </summary>
        public bool AdvanceTick(int maxPersons)
        {
            if (!TickInProgress)
            {
                LastSlicePersons = 0;
                return true;
            }

            _sliceBudget = maxPersons > 0 ? maxPersons : 1;
            _sliceSpent = 0;
            while (_stage != TickStage.Done && _sliceSpent < _sliceBudget) RunStage();
            LastSlicePersons = _sliceSpent;

            if (_stage != TickStage.Done) return false;
            _stage = TickStage.Idle;
            return true;
        }

        private void RunStage()
        {
            switch (_stage)
            {
                case TickStage.Transitions:
                    RunTransitions();
                    break;
                case TickStage.Deaths:
                    RunDeaths();
                    break;
                case TickStage.Seed:
                    RunSeed();
                    break;
                case TickStage.Households:
                    RunHouseholds();
                    break;
                case TickStage.Cells:
                    RunCells();
                    break;
                case TickStage.Barricades:
                    RunBarricades();
                    break;
                case TickStage.Flush:
                    RunFlush();
                    break;
                default:
                    _stage = TickStage.Done;
                    break;
            }
        }

        private void RunTransitions()
        {
            while (_cursor >= 0 && _sliceSpent < _sliceBudget)
            {
                var person = _pending[_cursor];
                _sliceSpent++;
                if (_sliceNow >= Store.RiseAt[person]) AdvanceTransition(person);
                _cursor--;
            }

            if (_cursor >= 0) return;
            if (_pendingCount > MaxPendingTransitions) MaxPendingTransitions = _pendingCount;
            _cursor = _deathCount - 1;
            _stage = TickStage.Deaths;
        }

        private void AdvanceTransition(int person)
        {
            var state = Store.State[person];
            if (state == (int)PersonState.Infected)
            {
                Store.State[person] = (int)PersonState.Collapsed;
                Store.RiseAt[person] = _sliceNow + _rng.Range(RiseMinSeconds, RiseMaxSeconds);
                MarkDirty(Store.HouseholdId[person]);
                return;
            }

            if (state != (int)PersonState.Collapsed) return;

            var cell = Store.CellId[person];
            Store.State[person] = (int)PersonState.Turned;
            if (cell >= 0 && cell < Index.CellCount)
            {
                Index.InfectedCount[cell]--;
                Index.TurnedCount[cell]++;
            }

            TurnedTotal++;
            MarkDirty(Store.HouseholdId[person]);
            if (_rng.Chance(DeathChanceOnTurn))
            {
                Store.RiseAt[person] = _sliceNow + _rng.Range(DeathDelayMinSeconds, DeathDelayMaxSeconds);
                AddPendingDeath(person);
            }
            else
            {
                Store.RiseAt[person] = 0f;
            }

            RemovePendingAt(_cursor);
        }

        private void RunDeaths()
        {
            while (_cursor >= 0 && _sliceSpent < _sliceBudget)
            {
                var person = _deathPending[_cursor];
                _sliceSpent++;
                if (_sliceNow >= Store.RiseAt[person]) AdvanceDeath(person);
                _cursor--;
            }

            if (_cursor >= 0) return;
            EnterSeed();
        }

        private void AdvanceDeath(int person)
        {
            KillTurned(person);
            RemoveDeathAt(_cursor);
        }

        /// <summary>
        /// A Turned person dies: out of the cell's turned count and into DeadTotal exactly once.
        /// Also the siege's entry point (traps and towers), so a body killed there is never counted twice.
        /// </summary>
        public bool KillTurned(int person)
        {
            if (Store.State[person] != (int)PersonState.Turned) return false;
            Store.State[person] = (int)PersonState.Dead;
            Store.RiseAt[person] = 0f;
            var cell = Store.CellId[person];
            if (cell >= 0 && cell < Index.CellCount) Index.TurnedCount[cell]--;
            DeadTotal++;
            MarkDirty(Store.HouseholdId[person]);
            return true;
        }

        private void EnterSeed()
        {
            if (!(LastProgress > 0f))
            {
                EnterHouseholds();
                return;
            }

            if (_sliceDay != _seedDay)
            {
                _seedDay = _sliceDay;
                _doneToday = 0;
            }

            _seedPhase = OutbreakGateRules.ResolvePhase(_sliceDay, StartDay, RampDays);
            var fraction = Policy.FractionForPhase(_seedPhase, IncipientCollapseShare, EscalatingCollapseShare,
                SaturatedCollapseShare) * StageCollapseScale[(int)OutbreakStages.Resolve(_sliceDay, StartDay, RampDays)];
            var owed = Policy.Owed(Index.ExposedTotal, fraction, 1f, _sliceFraction, _doneToday);
            var wanted = Math.Min(owed, SeedCapPerTick);
            if (wanted <= 0 || Index.ExposedTotal <= 0)
            {
                EnterHouseholds();
                return;
            }

            RebuildCellWeights();
            _seedRemaining = wanted;
            _seedIndex = 0;
            _stage = TickStage.Seed;
        }

        private void RunSeed()
        {
            while (_seedRemaining > 0 && _sliceSpent < _sliceBudget)
            {
                if (Index.ExposedTotal <= 0)
                {
                    _seedRemaining = 0;
                    break;
                }

                var attempt = _seedIndex;
                _seedIndex++;
                _seedRemaining--;
                _sliceSpent++;
                var cell = PickWeightedCell();
                if (cell < 0 || Index.ExposedCount[cell] == 0)
                {
                    RebuildCellWeights();
                    continue;
                }

                var person = PickFromCell(cell, _seedPhase);
                if (person < 0 || !Infect(person, _sliceNow))
                {
                    RebuildCellWeights();
                    continue;
                }

                SeededTotal++;
                _doneToday++;
                if ((attempt & 15) == 15) RebuildCellWeights();
            }

            if (_seedRemaining > 0) return;
            EnterHouseholds();
        }

        private void EnterHouseholds()
        {
            if (!(LastProgress > 0f))
            {
                EnterFlush();
                return;
            }

            _cursor = _activeCount - 1;
            _memberCursor = 0;
            _householdReady = false;
            _stage = TickStage.Households;
        }

        private void RunHouseholds()
        {
            while (_cursor >= 0 && _sliceSpent < _sliceBudget)
            {
                var household = _activeHouseholds[_cursor];
                if (!_householdReady)
                {
                    _sliceSpent++;
                    if (!HasInfectedMember(household) || !HasExposedMember(household))
                    {
                        RemoveActiveAt(_cursor);
                        _cursor--;
                        continue;
                    }

                    if (Store.Barricaded[household])
                    {
                        _cursor--;
                        continue;
                    }

                    _memberCursor = 0;
                    _householdReady = true;
                }

                var start = Store.MemberStart[household];
                var count = Store.MemberCount[household];
                while (_memberCursor < count && _sliceSpent < _sliceBudget)
                {
                    var person = start + _memberCursor;
                    _memberCursor++;
                    _sliceSpent++;
                    if (!PopulationStates.IsCellExposed(Store.State[person])) continue;
                    if (!_rng.Chance(0.06f)) continue;
                    if (Infect(person, _sliceNow)) HouseholdInfections++;
                }

                if (_memberCursor < count) return;
                _householdReady = false;
                _cursor--;
            }

            if (_cursor >= 0) return;
            EnterCells();
        }

        private void EnterCells()
        {
            if (!(LastProgress > 0f))
            {
                EnterFlush();
                return;
            }

            _spreadRemaining = InfectionCapPerTick;
            var cells = Density.CellCount;
            _cellStart = cells > 0 ? _cellCursor % cells : 0;
            _cellCursor = cells > 0 ? (_cellStart + 1) % cells : 0;
            _cellOffset = 0;
            _cellPicked = false;
            _cellInfections = 0;
            _stage = TickStage.Cells;
        }

        private void RunCells()
        {
            var cells = Density.CellCount;
            while ((_cellPicked || _spreadRemaining > 0) && _cellOffset < cells
                   && _sliceSpent < _sliceBudget)
            {
                if (!_cellPicked) BeginCell(cells);
                if (!_cellPicked)
                {
                    _cellOffset++;
                    continue;
                }

                while (_cellInfections > 0 && _sliceSpent < _sliceBudget)
                {
                    _sliceSpent++;
                    var person = Index.PickExposed(_cellNumber, _rng);
                    if (person < 0 || !Infect(person, _sliceNow))
                    {
                        _cellInfections = 0;
                        continue;
                    }

                    CellInfections++;
                    _cellInfections--;
                }

                if (_cellInfections > 0) return;
                _cellPicked = false;
                _cellOffset++;
            }

            if (_cellOffset < cells && _spreadRemaining > 0) return;
            EnterBarricades();
        }

        /// <summary>Computes one cell's expected infections and charges them to the tick's cap exactly once.</summary>
        private void BeginCell(int cells)
        {
            var cell = _cellStart + _cellOffset;
            if (cell >= cells) cell -= cells;
            _cellNumber = cell;
            var turned = Index.TurnedCount[cell];
            var exposed = Index.ExposedCount[cell];
            if (turned == 0 || exposed == 0) return;

            var expected = ContactRatePerSecond * turned * exposed * Density.CellDensity(cell) * TickSeconds;
            var carry = _cellCarry[cell] + expected;
            var newInfections = (int)carry;
            _cellCarry[cell] = (float)(carry - newInfections);
            if (newInfections <= 0) return;

            if (newInfections > PerCellInfectionCap) newInfections = PerCellInfectionCap;
            if (newInfections > _spreadRemaining) newInfections = _spreadRemaining;
            if (newInfections > exposed) newInfections = exposed;
            _spreadRemaining -= newInfections;
            _cellInfections = newInfections;
            _cellPicked = true;
        }

    }
}
