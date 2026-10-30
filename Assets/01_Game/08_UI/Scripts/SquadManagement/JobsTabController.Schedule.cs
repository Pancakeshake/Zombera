// Jobs tab schedule strip: 24 hour cells, drag-paint via SchedulePaintStroke, and the three presets.
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class JobsTabController
    {
        private static readonly string[] SchedulePresetLabels = { "DAY SHIFT", "NIGHT WATCH", "ANY" };

        private void BuildScheduleStrip(RowView view, in JobsRowLayout layout)
        {
            view.ScheduleRoot = JobsTabUIPrimitives.CreateRect("Schedule_" + view.WorkerId, _scrollContent);
            PlaceInRows(view.ScheduleRoot, layout.ScheduleStrip);
            var background = MakePanel(view.ScheduleRoot, new Color(0.12f, 0.12f, 0.11f, 0.98f));
            background.raycastTarget = false;

            view.HourFills = new Image[JobsGridLayout.HourCount];
            for (var hour = 0; hour < JobsGridLayout.HourCount; hour++)
            {
                var cell = JobsTabUIPrimitives.CreateRect("Hour_" + hour, view.ScheduleRoot);
                PlaceRelative(cell, layout.Hours[hour], layout.ScheduleStrip);
                var fill = JobsTabUIPrimitives.AddImage(cell, ScheduleAny, null);
                var paintCell = cell.gameObject.AddComponent<JobsTabScheduleCell>();
                paintCell.Bind(this, view.Index, hour);
                view.HourFills[hour] = fill;
            }

            for (var preset = 0; preset < layout.SchedulePresets.Length; preset++)
            {
                var index = preset;
                var buttonRoot = JobsTabUIPrimitives.CreateRect("SchedulePreset_" + preset, view.ScheduleRoot);
                PlaceRelative(buttonRoot, layout.SchedulePresets[preset], layout.ScheduleStrip);
                var image = MakeClickable(buttonRoot, new Color(0.22f, 0.24f, 0.20f, 1f),
                    () => ApplySchedulePreset(view, index));
                AddButtonLabel(image.rectTransform, SchedulePresetLabels[preset], 9f);
            }

            var hint = MakeText(view.ScheduleRoot, "ScrollHint", "drag: LMB work · RMB sleep · Ctrl free · Alt any",
                9f, TextMuted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            hint.rectTransform.anchorMin = new Vector2(0f, 0f);
            hint.rectTransform.anchorMax = new Vector2(1f, 0f);
            hint.rectTransform.pivot = new Vector2(0f, 0f);
            hint.rectTransform.offsetMin = new Vector2(312f, 4f);
            hint.rectTransform.offsetMax = new Vector2(-8f, 24f);

            RefreshScheduleColors(view);
        }

        private static void PlaceRelative(RectTransform rect, in LayoutRect area, in LayoutRect container)
        {
            var x0 = (area.X - container.X) / container.W;
            var x1 = (area.Right - container.X) / container.W;
            var y0 = (area.Y - container.Y) / container.H;
            var y1 = (area.Bottom - container.Y) / container.H;
            rect.anchorMin = new Vector2(x0, 1f - y1);
            rect.anchorMax = new Vector2(x1, 1f - y0);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private void ApplySchedulePreset(RowView view, int preset)
        {
            if (_workManager == null)
            {
                return;
            }

            CancelPaintStroke();
            _workManager.ApplySchedulePreset(view.WorkerId, preset);
            RefreshScheduleColors(view);
        }

        internal void BeginPaintStroke(int rowIndex, int hour, ScheduleSlot slot)
        {
            if (_workManager == null)
            {
                return;
            }

            CancelPaintStroke();
            var row = RowAt(rowIndex);
            if (row == null)
            {
                return;
            }

            _stroke = new SchedulePaintStroke();
            if (_stroke.Begin(rowIndex, hour, slot, _workManager.GetSchedule(row.WorkerId)))
            {
                _strokeRow = rowIndex;
                RefreshScheduleColors(row);
            }
        }

        internal void ExtendPaintStroke(int rowIndex, int hour)
        {
            if (_stroke == null || !_stroke.IsActive || rowIndex != _strokeRow)
            {
                return;
            }

            _stroke.Extend(hour);
            RefreshScheduleColors(RowAt(rowIndex));
        }

        internal void CommitPaintStroke()
        {
            if (_stroke == null || !_stroke.IsActive)
            {
                return;
            }

            var row = RowAt(_strokeRow);
            var committed = _stroke.Commit();
            _strokeRow = -1;
            if (row == null || committed == null || _workManager == null)
            {
                return;
            }

            _workManager.SetSchedule(row.WorkerId, committed);
            RefreshScheduleColors(row);
        }

        private void TrackPaintStroke()
        {
            if (_stroke == null || !_stroke.IsActive)
            {
                return;
            }

            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                CancelPaintStroke();
                return;
            }

            var mouse = Mouse.current;
            if (mouse != null && (mouse.leftButton.isPressed || mouse.rightButton.isPressed))
            {
                return;
            }

            CommitPaintStroke();
        }

        private void RefreshScheduleColors(RowView view)
        {
            if (view == null || view.HourFills == null || _workManager == null)
            {
                return;
            }

            ScheduleSlot[] schedule;
            if (_stroke != null && _stroke.IsActive && _stroke.Row == view.Index)
            {
                schedule = _stroke.Draft;
            }
            else
            {
                schedule = _workManager.GetSchedule(view.WorkerId);
            }

            for (var hour = 0; hour < view.HourFills.Length; hour++)
            {
                view.HourFills[hour].color = ColorFor(schedule[hour]);
            }
        }

        private static Color ColorFor(ScheduleSlot slot)
        {
            switch (slot)
            {
                case ScheduleSlot.Work: return ScheduleWork;
                case ScheduleSlot.Sleep: return ScheduleSleep;
                case ScheduleSlot.Free: return ScheduleFree;
                default: return ScheduleAny;
            }
        }

        internal static ScheduleSlot PaintSlotFor(PointerEventData.InputButton button)
        {
            var keyboard = Keyboard.current;
            if (button == PointerEventData.InputButton.Right)
            {
                return ScheduleSlot.Sleep;
            }

            if (keyboard != null && keyboard.leftCtrlKey.isPressed)
            {
                return ScheduleSlot.Free;
            }

            if (keyboard != null && keyboard.leftAltKey.isPressed)
            {
                return ScheduleSlot.Any;
            }

            return ScheduleSlot.Work;
        }
    }
}
