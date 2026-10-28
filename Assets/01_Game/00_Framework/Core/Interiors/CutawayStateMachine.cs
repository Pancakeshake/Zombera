// Owns the cutaway/focussed-house view state: focus with a settle delay (doorstep flicker guard),
// floor-plan toggle, storey browsing and the versioned view the host applies. Pure state only.

using UnityEngine;

namespace Zombera.Interiors
{
    public enum CutawayMode : byte
    {
        Exterior,
        Interior,
        FloorPlan,
    }

    public readonly struct CutawayView
    {
        public readonly CutawayMode Mode;
        public readonly int HouseId;
        public readonly int CutStorey;
        public readonly int Version;

        public CutawayView(CutawayMode mode, int houseId, int cutStorey, int version)
        {
            Mode = mode;
            HouseId = houseId;
            CutStorey = cutStorey;
            Version = version;
        }
    }

    public sealed class CutawayStateMachine
    {
        private readonly float _settleSeconds;

        private int _focusHouseId = -1;
        private int _focusStorey;
        private int _focusStoreyCount;

        private bool _pending;
        private float _pendingElapsed;

        private CutawayMode _mode = CutawayMode.Exterior;
        private int _houseId = -1;
        private int _cutStorey;
        private int _viewFocusStorey;
        private int _viewStoreyCount;
        private int _version;

        public CutawayStateMachine(float settleSeconds = 0.3f)
        {
            _settleSeconds = settleSeconds < 0f ? 0f : settleSeconds;
        }

        public CutawayView View => new(_mode, _houseId, _cutStorey, _version);

        /// <summary>Call every tick with the focus unit's state; houseId -1 means outside every house.</summary>
        public void SetFocus(int houseId, int storey, int storeyCount)
        {
            if (houseId < 0)
            {
                houseId = -1;
                storey = 0;
                storeyCount = 0;
            }

            if (storeyCount < 0) storeyCount = 0;
            var clampedStorey = storeyCount > 0 ? Mathf.Clamp(storey, 0, storeyCount - 1) : 0;

            _focusStoreyCount = storeyCount;
            if (houseId == _focusHouseId && clampedStorey == _focusStorey) return;

            _focusHouseId = houseId;
            _focusStorey = clampedStorey;
            _pending = true;
            _pendingElapsed = 0f;
        }

        public void Tick(float dt)
        {
            if (!_pending) return;

            if (dt > 0f) _pendingElapsed += dt;
            if (_pendingElapsed < _settleSeconds) return;

            _pending = false;
            Commit();
        }

        /// <summary>False (no-op) when the focus is not inside a house.</summary>
        public bool ToggleFloorPlan()
        {
            if (_mode == CutawayMode.Exterior) return false;

            if (_mode == CutawayMode.FloorPlan)
            {
                Apply(CutawayMode.Interior, _houseId, _viewFocusStorey);
                return true;
            }

            Apply(CutawayMode.FloorPlan, _houseId, _viewFocusStorey);
            return true;
        }

        public void StoreyUp() => Browse(+1);

        public void StoreyDown() => Browse(-1);

        private void Browse(int delta)
        {
            if (_mode != CutawayMode.FloorPlan) return;

            var maxStorey = _viewStoreyCount > 0 ? _viewStoreyCount - 1 : 0;
            var next = Mathf.Clamp(_cutStorey + delta, 0, maxStorey);
            if (next == _cutStorey) return;

            Apply(CutawayMode.FloorPlan, _houseId, next);
        }

        private void Commit()
        {
            if (_focusHouseId < 0)
            {
                _viewFocusStorey = 0;
                _viewStoreyCount = 0;
                Apply(CutawayMode.Exterior, -1, 0);
                return;
            }

            var houseChanged = _focusHouseId != _houseId;
            var browsing = _mode == CutawayMode.FloorPlan && !houseChanged;

            _viewFocusStorey = _focusStorey;
            _viewStoreyCount = _focusStoreyCount;

            if (browsing) return;

            var targetMode = _mode == CutawayMode.Exterior ? CutawayMode.Interior : _mode;
            Apply(targetMode, _focusHouseId, _focusStorey);
        }

        private void Apply(CutawayMode mode, int houseId, int cutStorey)
        {
            var clampedCut = mode == CutawayMode.Exterior || _viewStoreyCount <= 0
                ? 0
                : Mathf.Clamp(cutStorey, 0, _viewStoreyCount - 1);

            if (_mode == mode && _houseId == houseId && _cutStorey == clampedCut) return;

            _mode = mode;
            _houseId = houseId;
            _cutStorey = clampedCut;
            _version++;
        }
    }
}
