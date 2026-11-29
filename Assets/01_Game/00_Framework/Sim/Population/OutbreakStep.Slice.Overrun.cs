// OutbreakStep.Slice.Overrun.cs
// Scope: the two tail stages of the frame-sliced outbreak tick — barricaded-household overruns and flushing
// the household summaries. Split from OutbreakStep.Slice.cs so each file stays under the repo's 500-line
// limit; the class is the same partial and the stage machine calls these methods.
//
// Unity-free on purpose: no UnityEngine usings.

using System;

namespace Zombera.World.Population
{
    public sealed partial class OutbreakStep
    {
        /// <summary>The horde stage (design section 2): runs once per tick after Barricades, before Flush, with the tick's sim time.</summary>
        public Action<float> HordeStage;

        private void EnterBarricades()
        {
            if (!(LastProgress > 0f))
            {
                EnterFlush();
                return;
            }

            _cursor = _barricadeCount - 1;
            _stage = TickStage.Barricades;
        }

        private void RunBarricades()
        {
            while (_cursor >= 0 && _sliceSpent < _sliceBudget)
            {
                var household = _barricades[_cursor];
                if (Store.Barricaded[household]
                    && Store.SummaryState[household] == (int)HouseholdState.Barricaded)
                {
                    var cell = Store.HouseholdCell[household];
                    if (cell >= 0 && cell < Index.CellCount && Index.TurnedCount[cell] > 0)
                    {
                        var members = Store.MemberCount[household];
                        if (_sliceSpent + members > _sliceBudget) return;
                        if (TryOverrun(household, cell))
                        {
                            RemoveBarricadeAt(_cursor);
                            _cursor--;
                            continue;
                        }
                    }
                }
                else
                {
                    RemoveBarricadeAt(_cursor);
                    _cursor--;
                    continue;
                }

                _sliceSpent++;
                _cursor--;
            }

            if (_cursor >= 0) return;
            EnterFlush();
        }

        private bool TryOverrun(int household, int cell)
        {
            var turned = Index.TurnedCount[cell];
            // Design section 6: an overrun needs the attackers to beat the defenders by the ratio.
            if (turned < OverrunDefenderRatio * Store.MemberCount[household]) return false;
            var turnedDensity = turned / (float)Math.Max(1, Index.CellPersons[cell]);
            if (!_rng.Chance(OverrunChancePerTick * turnedDensity)) return false;
            _sliceSpent += Store.MemberCount[household];
            OverrunHousehold(household, _sliceNow);
            return true;
        }

        private void EnterFlush()
        {
            HordeStage?.Invoke(_sliceNow);
            _flushCursor = 0;
            _stage = TickStage.Flush;
        }

        private void RunFlush()
        {
            while (_flushCursor < _dirtyCount && _sliceSpent < _sliceBudget)
            {
                var household = _dirtyHouseholds[_flushCursor];
                Store.RefreshHouseholdState(household);
                _dirty[household] = false;
                _flushCursor++;
                _sliceSpent++;
            }

            if (_flushCursor < _dirtyCount) return;
            _dirtyCount = 0;
            _stage = TickStage.Done;
        }
    }
}
