// Budget selection partial: visual priority ordering, light ordering and one-shot victim search.
namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxBudget
    {
        // Rule: during rebalance, every live entry (long-lived or one-shot) competes in descending priority,
        // oldest sequence first on ties. A higher-priority long-lived entry therefore displaces lower-priority
        // one-shots, which are evicted from the budget instead of starving it; Critical long-lived entries are
        // always selected. Admission mirrors this: a lower-priority one-shot can never evict a long-lived entry.
        private void SelectVisuals()
        {
            ResetSelection();
            var totalCount = 0;
            var totalFill = 0f;
            for (var priority = (int)VfxPriority.Critical; priority >= 0; priority--)
            {
                while (true)
                {
                    var candidate = BestUnselectedVisual((VfxPriority)priority);
                    if (candidate < 0) break;

                    _examined[candidate] = true;
                    SelectCandidate(candidate, ref totalCount, ref totalFill);
                }
            }
        }

        private void ResetSelection()
        {
            for (var i = 0; i < _capacity; i++)
            {
                _selected[i] = false;
                _examined[i] = false;
            }

            for (var i = 0; i < VfxCategoryCaps.CategoryCount; i++)
            {
                _scratchCatCount[i] = 0;
                _scratchCatFill[i] = 0f;
                _oneShotCount[i] = 0;
                _oneShotOverdraw[i] = 0f;
            }
        }

        private int BestUnselectedVisual(VfxPriority priority)
        {
            var best = -1;
            for (var slot = 0; slot < _capacity; slot++)
            {
                if (!_live[slot] || _examined[slot] || _priority[slot] != priority) continue;
                if (_longLived[slot])
                {
                    if (!_visualEligible[slot]) continue;
                }
                else if (!_visual[slot])
                {
                    continue;
                }

                if (best < 0 || _sequence[slot] < _sequence[best]) best = slot;
            }

            return best;
        }

        private void SelectCandidate(int slot, ref int totalCount, ref float totalFill)
        {
            var category = _category[slot];
            var cat = Index(category);
            var fill = _screenFill[slot];
            var fits = _scratchCatCount[cat] + 1 <= _caps.MaxActive(category)
                       && FitsOverdraw(_caps.OverdrawCap(category), _scratchCatFill[cat], fill)
                       && totalCount + 1 <= _globalActiveCap
                       && FitsOverdraw(_globalOverdrawCap, totalFill, fill);
            if (!fits && (!_longLived[slot] || _priority[slot] != VfxPriority.Critical)) return;

            _selected[slot] = true;
            _scratchCatCount[cat]++;
            _scratchCatFill[cat] += fill;
            totalCount++;
            totalFill += fill;
            if (_longLived[slot]) return;

            _oneShotCount[cat]++;
            _oneShotOverdraw[cat] += fill;
        }

        private void SelectLights(float[] cameraDistances)
        {
            for (var i = 0; i < _capacity; i++) _selectedLight[i] = false;
            for (var i = 0; i < _capacity; i++) _hasLight[i] = false;

            for (var grant = 0; grant < _maxLights; grant++)
            {
                var best = -1;
                for (var slot = 0; slot < _capacity; slot++)
                {
                    if (!_live[slot] || !_longLived[slot] || !_selected[slot]) continue;
                    if (!_lightRequested[slot] || _selectedLight[slot]) continue;
                    if (best < 0 || BetterLight(slot, best, cameraDistances)) best = slot;
                }

                if (best < 0) break;
                _selectedLight[best] = true;
                _hasLight[best] = true;
            }
        }

        private bool BetterLight(int candidate, int current, float[] cameraDistances)
        {
            if (_lightPriority[candidate] != _lightPriority[current])
                return _lightPriority[candidate] > _lightPriority[current];

            var candidateDistance = Distance(candidate, cameraDistances);
            var currentDistance = Distance(current, cameraDistances);
            if (candidateDistance != currentDistance) return candidateDistance < currentDistance;
            return _sequence[candidate] < _sequence[current];
        }

        private float Distance(int slot, float[] cameraDistances)
        {
            if (cameraDistances != null && slot < cameraDistances.Length) return cameraDistances[slot];
            return _lightDistance[slot];
        }

        private int FindEvictionCandidate(int cat, VfxPriority requestPriority)
        {
            var best = -1;
            for (var slot = 0; slot < _capacity; slot++)
            {
                if (!_live[slot] || _longLived[slot]) continue;
                if (Index(_category[slot]) != cat) continue;
                if (_priority[slot] > requestPriority) continue;
                if (best < 0 || _priority[slot] < _priority[best]
                    || (_priority[slot] == _priority[best] && _sequence[slot] < _sequence[best]))
                {
                    best = slot;
                }
            }

            return best;
        }
    }
}
