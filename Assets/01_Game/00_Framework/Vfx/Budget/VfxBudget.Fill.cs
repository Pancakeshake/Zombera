// Budget fill partial: live screen-fill updates keep every running overdraw sum consistent.
namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxBudget
    {
        /// <summary>
        ///     Replaces a live slot's screen-fill and keeps category/total overdraw (plus the one-shot sub-total)
        ///     balanced. A dead or out-of-range slot is ignored. NaN and negative fills are sanitised to zero.
        /// </summary>
        public bool UpdateScreenFill(int slot, float fill)
        {
            if (!IsLive(slot)) return false;

            if (float.IsNaN(fill) || fill < 0f) fill = 0f;
            var cat = Index(_category[slot]);
            var delta = fill - _screenFill[slot];
            _screenFill[slot] = fill;
            if (!_visual[slot]) return true;

            _categoryOverdraw[cat] += delta;
            _totalOverdraw += delta;
            if (!_longLived[slot]) _oneShotOverdraw[cat] += delta;
            return true;
        }

        /// <summary>Current screen fill of a live slot (zero for a dead slot), for dev diagnostics.</summary>
        public float GetScreenFill(int slot) => IsLive(slot) ? _screenFill[slot] : 0f;

        public float CategoryOverdraw(VfxCategory category) => _categoryOverdraw[Index(category)];

        public int OneShotCount(VfxCategory category) => _oneShotCount[Index(category)];
    }
}
