// Pointer down/enter/up for one schedule hour cell: the drag-paint surface.
using UnityEngine;
using UnityEngine.EventSystems;

namespace Zombera.UI.SquadManagement
{
    internal sealed class JobsTabScheduleCell : MonoBehaviour, IPointerDownHandler, IPointerEnterHandler, IPointerUpHandler
    {
        private JobsTabController _owner;
        private int _row;
        private int _hour;

        public void Bind(JobsTabController owner, int row, int hour)
        {
            _owner = owner;
            _row = row;
            _hour = hour;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            _owner?.BeginPaintStroke(_row, _hour, JobsTabController.PaintSlotFor(eventData.button));
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _owner?.ExtendPaintStroke(_row, _hour);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _owner?.CommitPaintStroke();
        }
    }
}
