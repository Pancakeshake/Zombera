// Left/right click + hover tooltip for one priority cell. Routes back through the owning controller so
// the grid needs no per-cell delegates.
using UnityEngine;
using UnityEngine.EventSystems;

namespace Zombera.UI.SquadManagement
{
    internal sealed class JobsTabGridCell : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        private JobsTabController _owner;
        private long _workerId;
        private int _column;

        public void Bind(JobsTabController owner, long workerId, int column)
        {
            _owner = owner;
            _workerId = workerId;
            _column = column;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (_owner == null)
            {
                return;
            }

            _owner.HandleCellClicked(_workerId, _column,
                eventData.button == PointerEventData.InputButton.Right);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_owner != null && !_owner.IsCellUsable(_workerId, _column))
            {
                _owner.ShowCellTooltip(_workerId, _column);
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _owner?.HideCellTooltip();
        }
    }
}
