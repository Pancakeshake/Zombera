// Jobs tab rows: portrait/name/status, the 10 priority cells and the per-row preset, leash,
// back-to-work and expand controls.
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters.Work;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;
using Zombera.Systems;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class JobsTabController
    {
        private sealed class CellView
        {
            public Image Chip;
            public TMP_Text Digit;
            public Image SkillFill;
            public int LastDisplay = int.MinValue;
            public bool LastUsable = true;
            public int LastSkillLevel = int.MinValue;
        }

        private sealed class RowView
        {
            public int Index;
            public long WorkerId;
            public SquadMember Member;
            public bool IsLeader;
            public RectTransform Root;
            public Image PortraitImage;
            public TMP_Text PortraitInitial;
            public TMP_Text NameText;
            public TMP_Text StatusText;
            public Image BadgeIcon;
            public Image ProgressFill;
            public CellView[] Cells;
            public RectTransform ScheduleRoot;
            public Image[] HourFills;
            public GameObject BackRoot;
            public TMP_Text PresetText;
            public TMP_Text LeashText;
            public TMP_Text ExpandText;
            public int LastPreset = -1;
            public float LastProgress = -1f;
            public MemberStatusKind LastKind = (MemberStatusKind)(-1);
            public int LastPercent = -1;
            public int LastColumn = -2;
            public bool LastOnOrders;
        }

        private RowView BuildRow(in JobsRowLayout layout, in UiRosterMember roster)
        {
            var view = new RowView
            {
                Index = layout.Index,
                WorkerId = roster.WorkerId,
                Member = roster.Member,
                IsLeader = roster.IsLeader,
                Root = JobsTabUIPrimitives.CreateRect("Row_" + roster.Name, _scrollContent)
            };

            PlaceInRows(view.Root, layout.Row);
            var background = MakePanel(view.Root,
                layout.Index % 2 == 0 ? RowBackground : RowBackgroundAlt);
            background.raycastTarget = false;

            BuildPortrait(view, layout, roster);
            BuildRowText(view, layout, roster);
            BuildProgressBar(view, layout);
            BuildCells(view, layout);
            BuildRowTools(view, layout);
            if (layout.HasSchedule)
            {
                BuildScheduleStrip(view, layout);
            }

            return view;
        }

        private void BuildPortrait(RowView view, in JobsRowLayout layout, in UiRosterMember roster)
        {
            var frame = JobsTabUIPrimitives.CreateRect("PortraitFrame", view.Root);
            PlaceInRows(frame, layout.Portrait);
            MakePanel(frame, new Color(0.24f, 0.23f, 0.20f, 1f));

            var portrait = JobsTabUIPrimitives.CreateRect("Portrait", frame);
            JobsTabUIPrimitives.Stretch(portrait, Vector2.zero, Vector2.one, new Vector2(2f, 2f), new Vector2(-2f, -2f));
            view.PortraitImage = JobsTabUIPrimitives.AddImage(portrait, new Color(0.24f, 0.28f, 0.24f, 1f), null);
            view.PortraitImage.preserveAspect = true;

            view.PortraitInitial = MakeText(portrait, "Initial", InitialOf(roster.Name), 16f, TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Center);
            JobsTabUIPrimitives.Stretch(view.PortraitInitial.rectTransform, Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero);
            JobsTabMemberCardBuilder.ApplyPortrait(view.PortraitImage, view.PortraitInitial, roster.Member);
        }

        private void BuildRowText(RowView view, in JobsRowLayout layout, in UiRosterMember roster)
        {
            view.NameText = MakeText(view.Root, "Name", roster.Name.ToUpperInvariant(), 13f, TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
            PlaceInRows(view.NameText.rectTransform, layout.Name);

            view.StatusText = MakeText(view.Root, "Status", "idle", 11f, TextMuted, FontStyles.Normal,
                TextAlignmentOptions.MidlineLeft);
            PlaceInRows(view.StatusText.rectTransform, layout.Status);

            if (_badgeIconInset > 0f)
            {
                view.BadgeIcon = JobsTabUIPrimitives.AddImage(
                    JobsTabUIPrimitives.CreateRect("BadgeIcon", view.Root), Color.white, null);
                view.BadgeIcon.preserveAspect = true;
                view.BadgeIcon.raycastTarget = false;
                view.BadgeIcon.gameObject.SetActive(false);
                PlaceInRows(view.BadgeIcon.rectTransform,
                    new LayoutRect(layout.Status.X, layout.Status.Y + 2f, 14f, 14f));
            }
        }

        private void BuildProgressBar(RowView view, in JobsRowLayout layout)
        {
            // §13.6 lists the progress ring as a GAP and the audit allows the bar as its documented
            // stand-in, so this stays a bar until ring art arrives.
            var background = JobsTabUIPrimitives.CreateRect("ProgressBar", view.Root);
            PlaceInRows(background, layout.ProgressBar);
            JobsTabUIPrimitives.AddImage(background, SkillBarBack, null);

            var fill = JobsTabUIPrimitives.CreateRect("Fill", background);
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0f, 1f);
            fill.offsetMin = Vector2.zero;
            fill.offsetMax = Vector2.zero;
            view.ProgressFill = JobsTabUIPrimitives.AddImage(fill, AccentGreenBright, null);
            view.ProgressFill.raycastTarget = false;
        }

        private void BuildCells(RowView view, in JobsRowLayout layout)
        {
            view.Cells = new CellView[JobColumns.Count];
            for (var column = 0; column < JobColumns.Count; column++)
            {
                var cellRoot = JobsTabUIPrimitives.CreateRect("Cell_" + ColumnGlyphs[column], view.Root);
                PlaceInRows(cellRoot, layout.Cells[column]);
                var chip = JobsTabUIPrimitives.AddImage(cellRoot, ChipOff, _chipIconSprite);
                if (_chipIconSprite != null)
                {
                    chip.type = Image.Type.Sliced;
                }

                var gridCell = cellRoot.gameObject.AddComponent<JobsTabGridCell>();
                gridCell.Bind(this, view.WorkerId, column);

                var digit = MakeText(cellRoot, "Digit", "–", 15f, TextPrimary, FontStyles.Bold,
                    TextAlignmentOptions.Center);
                JobsTabUIPrimitives.Stretch(digit.rectTransform, new Vector2(0f, 0.30f), new Vector2(1f, 1f),
                    Vector2.zero, Vector2.zero);

                var skillBack = JobsTabUIPrimitives.CreateRect("SkillBar", cellRoot);
                skillBack.anchorMin = new Vector2(0f, 0f);
                skillBack.anchorMax = new Vector2(1f, 0f);
                skillBack.pivot = new Vector2(0.5f, 0f);
                skillBack.offsetMin = new Vector2(6f, 6f);
                skillBack.offsetMax = new Vector2(-6f, 10f);
                JobsTabUIPrimitives.AddImage(skillBack, SkillBarBack, null);

                var skillFill = JobsTabUIPrimitives.CreateRect("Fill", skillBack);
                skillFill.anchorMin = Vector2.zero;
                skillFill.anchorMax = new Vector2(0f, 1f);
                skillFill.offsetMin = Vector2.zero;
                skillFill.offsetMax = Vector2.zero;
                var fillImage = JobsTabUIPrimitives.AddImage(skillFill, new Color(0.58f, 0.80f, 0.46f, 0.95f), null);
                fillImage.raycastTarget = false;

                view.Cells[column] = new CellView
                {
                    Chip = chip,
                    Digit = digit,
                    SkillFill = fillImage
                };
            }
        }

        private void BuildRowTools(RowView view, in JobsRowLayout layout)
        {
            var presetRoot = CreateRowPlaced("PresetButton", view.Root, layout.Preset);
            var presetImage = MakeClickable(presetRoot, new Color(0.22f, 0.28f, 0.20f, 1f), () => CyclePreset(view));
            var preset = _workManager != null ? _workManager.GetPreset(view.WorkerId) : JobPreset.Suggested;
            view.PresetText = AddButtonLabel(presetImage.rectTransform, JobPresetLabels.For(preset), 10f);
            view.LastPreset = (int)preset;

            var leashRoot = CreateRowPlaced("LeashButton", view.Root, layout.Leash);
            var leashImage = MakeClickable(leashRoot, new Color(0.20f, 0.22f, 0.26f, 1f), () => CycleLeash(view));
            view.LeashText = AddButtonLabel(leashImage.rectTransform, "RANGE: BASE", 10f);

            var backRoot = CreateRowPlaced("BackToWork", view.Root, layout.BackToWork);
            var backImage = MakeClickable(backRoot, AccentGreen, () => BackToWorkClicked(view));
            AddButtonLabel(backImage.rectTransform, "BACK TO WORK", 10f);
            view.BackRoot = backRoot.gameObject;

            var expandRoot = CreateRowPlaced("ScheduleToggle", view.Root, layout.ExpandToggle);
            var expandImage = MakeClickable(expandRoot, new Color(0.20f, 0.20f, 0.19f, 1f), () => ToggleSchedule(view));
            view.ExpandText = AddButtonLabel(expandImage.rectTransform, "SCHEDULE >", 10f);

            var leash = _workManager != null ? _workManager.GetLeash(view.WorkerId) : RangeLeash.Base;
            view.LeashText.text = "RANGE: " + LeashLabels[(int)leash];
            view.ExpandText.text = view.Index == _expandedRow ? "SCHEDULE v" : "SCHEDULE >";
            view.BackRoot.SetActive(false);
        }

        private RectTransform CreateRowPlaced(string name, RectTransform parent, in LayoutRect area)
        {
            var rect = JobsTabUIPrimitives.CreateRect(name, parent);
            PlaceInRows(rect, in area);
            return rect;
        }

        internal bool IsCellUsable(long workerId, int column) =>
            _workManager != null && _workManager.CanUseColumn(workerId, column);

        internal void HandleCellClicked(long workerId, int column, bool rightClick)
        {
            if (_workManager == null || column < 0 || column >= JobColumns.Count)
            {
                return;
            }

            var row = FindRow(workerId);
            if (row == null)
            {
                return;
            }

            if (!_workManager.CanUseColumn(workerId, column))
            {
                ShowCellTooltip(workerId, column);
                return;
            }

            var mode = _workManager.GetMode(workerId);
            var stored = _workManager.GetCell(workerId, column);
            var shift = UnityEngine.InputSystem.Keyboard.current != null &&
                        (UnityEngine.InputSystem.Keyboard.current.leftShiftKey.isPressed ||
                         UnityEngine.InputSystem.Keyboard.current.rightShiftKey.isPressed);

            if (shift)
            {
                var fill = PriorityCellRules.ColumnFillValue(mode, stored, !rightClick);
                _workManager.FillColumn(column, fill);
                RefreshAllCells();
                return;
            }

            var next = PriorityCellRules.NextFor(mode, stored, !rightClick);
            _workManager.SetCellByPlayer(workerId, column, next);
            ApplyCell(row, column);
        }

        private RowView FindRow(long workerId)
        {
            for (var i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].WorkerId == workerId)
                {
                    return _rows[i];
                }
            }

            return null;
        }

        private void CyclePreset(RowView row)
        {
            if (_workManager == null)
            {
                return;
            }

            _workManager.ApplyPreset(row.WorkerId, JobPresetCycle.Next(_workManager.GetPreset(row.WorkerId)));
            RefreshRowPreset(row);
            RefreshAllCells();
        }

        private void CycleLeash(RowView row)
        {
            if (_workManager == null)
            {
                return;
            }

            var next = (RangeLeash)(((int)_workManager.GetLeash(row.WorkerId) + 1) % LeashLabels.Length);
            _workManager.SetLeash(row.WorkerId, next);
            row.LeashText.text = "RANGE: " + LeashLabels[(int)next];
        }

        private void BackToWorkClicked(RowView row)
        {
            _workManager?.BackToWork(row.WorkerId);
            RefreshRowStatus(row);
        }

        private void ToggleSchedule(RowView row)
        {
            CancelPaintStroke();
            _expandedRow = _expandedRow == row.Index ? -1 : row.Index;
            RebuildGrid();
        }

        private static string InitialOf(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "?";
            }

            return name.Trim()[0].ToString().ToUpperInvariant();
        }
    }
}
