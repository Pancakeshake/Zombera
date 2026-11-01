// Jobs tab refresh: every 0.5 s (and on a coalesced board change) update only the text, colour and
// fill anchors that actually changed. No rebuild, no per-frame allocation.
using UnityEngine;
using Zombera.Characters.Work;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;
using Zombera.Systems;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class JobsTabController
    {
        private void RefreshDynamic()
        {
            if (!_built)
            {
                return;
            }

            UpdateScrollContentHeight();
            RefreshTitleBar();
            RefreshHeaderCounts();
            for (var i = 0; i < _rows.Count; i++)
            {
                RefreshRowStatus(_rows[i]);
                RefreshRowPreset(_rows[i]);
            }

            RefreshAllCells();
        }

        private void RefreshTitleBar()
        {
            RefreshModeButtons();

            var posture = _workManager != null ? _workManager.Posture : ThreatPosture.Calm;
            _postureText.text = posture switch
            {
                ThreatPosture.Alert => "POSTURE ALERT",
                ThreatPosture.Wary => "POSTURE WARY",
                _ => "POSTURE CALM"
            };
            var postureColor = posture switch
            {
                ThreatPosture.Alert => new Color(0.62f, 0.24f, 0.20f, 1f),
                ThreatPosture.Wary => new Color(0.58f, 0.44f, 0.20f, 1f),
                _ => new Color(0.22f, 0.30f, 0.22f, 1f)
            };
            _postureImage.color = postureColor;
            var postureSprite = posture == ThreatPosture.Alert
                ? _postureAlertSprite
                : posture == ThreatPosture.Wary
                    ? _postureWarySprite
                    : null;
            JobsTabUIPrimitives.SetOptionalSprite(_postureIcon, postureSprite);
            var postureMargin = postureSprite != null
                ? new Vector4(_postureIconInset, 0f, 0f, 0f)
                : Vector4.zero;
            if (_postureText.margin != postureMargin)
            {
                _postureText.margin = postureMargin;
            }

            var quiet = _workManager != null && _workManager.QuietHours;
            _quietText.text = quiet ? "QUIET HOURS: ON" : "QUIET HOURS: OFF";
            _quietImage.color = quiet ? new Color(0.28f, 0.40f, 0.24f, 1f) : new Color(0.22f, 0.22f, 0.20f, 1f);

            RefreshOpenJobSummary();
        }

        private void RefreshModeButtons()
        {
            var mode = _roster.Count > 0 && _workManager != null
                ? _workManager.GetMode(_roster[0].WorkerId)
                : PriorityMode.Numbers;
            var numbers = mode == PriorityMode.Numbers;
            _modeNumbersImage.color = numbers ? AccentGreen : new Color(0.22f, 0.22f, 0.20f, 1f);
            _modeSimpleImage.color = numbers ? new Color(0.22f, 0.22f, 0.20f, 1f) : AccentGreen;
            _modeNumbersText.color = numbers ? Color.white : TextMuted;
            _modeSimpleText.color = numbers ? TextMuted : Color.white;
        }

        private void RefreshOpenJobSummary()
        {
            if (_summaryText == null || !CollectOpenJobCounts())
            {
                return;
            }

            _countsInitialized = true;
            _summaryText.text = BuildSummaryText();
        }

        private bool CollectOpenJobCounts()
        {
            var changed = !_countsInitialized;
            for (var column = 0; column < JobColumns.Count; column++)
            {
                var count = _workManager != null ? _workManager.OpenJobCount(column) : 0;
                if (_lastCounts[column] == count)
                {
                    continue;
                }

                changed = true;
                _lastCounts[column] = count;
            }

            return changed;
        }

        private string BuildSummaryText()
        {
            _summaryBuilder.Clear();
            _summaryBuilder.Append("OPEN JOBS: ");
            var any = false;
            for (var column = 0; column < JobColumns.Count; column++)
            {
                if (_lastCounts[column] <= 0)
                {
                    continue;
                }

                if (any)
                {
                    _summaryBuilder.Append("  ·  ");
                }

                var label = WorkManager.ColumnLabelAt(column);
                _summaryBuilder.Append(label != null ? label.ToLowerInvariant() : "jobs");
                _summaryBuilder.Append(' ');
                _summaryBuilder.Append(_lastCounts[column]);
                any = true;
            }

            if (!any)
            {
                _summaryBuilder.Append("none");
            }

            return _summaryBuilder.ToString();
        }

        private void RefreshHeaderCounts()
        {
            for (var column = 0; column < JobColumns.Count; column++)
            {
                var count = _lastCounts[column];
                if (_headerCountsInitialized && _shownHeaderCounts[column] == count)
                {
                    continue;
                }

                _shownHeaderCounts[column] = count;
                _headerCounts[column].text = count > 0 ? count.ToString() : string.Empty;
            }

            _headerCountsInitialized = true;
        }

        private void RefreshRowStatus(RowView row)
        {
            if (_workManager == null || row.StatusText == null)
            {
                return;
            }

            var status = _workManager.GetStatus(row.WorkerId);
            var columnLabel = status.ColumnIndex >= 0 ? WorkManager.ColumnLabelAt(status.ColumnIndex) : null;
            var input = new MemberStatusInput(status.DirectControl, status.OnOrders, status.Asleep,
                status.Blocked, columnLabel, status.Progress01);
            var kind = MemberStatusText.Kind(input);
            var percent = kind == MemberStatusKind.Working ? MemberStatusText.Percent(status.Progress01) : 0;

            if (kind == row.LastKind && percent == row.LastPercent &&
                status.ColumnIndex == row.LastColumn && status.OnOrders == row.LastOnOrders)
            {
                return;
            }

            row.LastKind = kind;
            row.LastPercent = percent;
            row.LastColumn = status.ColumnIndex;
            row.LastOnOrders = status.OnOrders;
            row.StatusText.text = MemberStatusText.TextFor(kind, input);
            row.BackRoot?.SetActive(status.OnOrders);
            var badgeSprite = kind == MemberStatusKind.OnOrders
                ? _badgeOnOrdersSprite
                : kind == MemberStatusKind.Blocked
                    ? _badgeBlockedSprite
                    : null;
            JobsTabUIPrimitives.SetOptionalSprite(row.BadgeIcon, badgeSprite);
            var statusMargin = badgeSprite != null
                ? new Vector4(_badgeIconInset, 0f, 0f, 0f)
                : Vector4.zero;
            if (row.StatusText.margin != statusMargin)
            {
                row.StatusText.margin = statusMargin;
            }

            var progress = kind == MemberStatusKind.Working
                ? Mathf.Clamp01(status.Progress01)
                : 0f;
            if (!Mathf.Approximately(progress, row.LastProgress))
            {
                row.LastProgress = progress;
                row.ProgressFill.rectTransform.anchorMax = new Vector2(progress, 1f);
            }
        }

        private void RefreshRowPreset(RowView row)
        {
            if (row.PresetText == null)
            {
                return;
            }

            var preset = _workManager != null ? _workManager.GetPreset(row.WorkerId) : JobPreset.Suggested;
            var value = (int)preset;
            if (value == row.LastPreset)
            {
                return;
            }

            row.LastPreset = value;
            row.PresetText.text = JobPresetLabels.For(preset);
        }

        private void RefreshAllCells()
        {
            for (var i = 0; i < _rows.Count; i++)
            {
                for (var column = 0; column < JobColumns.Count; column++)
                {
                    ApplyCell(_rows[i], column);
                }
            }
        }

        private void ApplyCell(RowView row, int column)
        {
            if (_workManager == null || row.Cells == null || column >= row.Cells.Length)
            {
                return;
            }

            var cell = row.Cells[column];
            ApplyCellValue(row, column, cell);
            ApplyCellSkill(row, column, cell);
        }

        private void ApplyCellValue(RowView row, int column, CellView cell)
        {
            var mode = _workManager.GetMode(row.WorkerId);
            var stored = _workManager.GetCell(row.WorkerId, column);
            var usable = _workManager.CanUseColumn(row.WorkerId, column);
            var display = PriorityCellRules.DisplayValue(mode, stored);
            if (display == cell.LastDisplay && usable == cell.LastUsable)
            {
                return;
            }

            cell.LastDisplay = display;
            cell.LastUsable = usable;
            cell.Chip.color = ChipColor(display, usable);
            cell.Digit.text = display == 0 ? "–" : display.ToString();
            cell.Digit.color = DigitColor(display, usable);
        }

        private void ApplyCellSkill(RowView row, int column, CellView cell)
        {
            var level = _workManager.ColumnSkillLevel(row.WorkerId, column);
            if (level == cell.LastSkillLevel)
            {
                return;
            }

            cell.LastSkillLevel = level;
            cell.SkillFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(level / 100f), 1f);
            cell.SkillFill.enabled = level > 0;
        }

        private static Color DigitColor(int display, bool usable)
        {
            if (display == 0)
            {
                return usable ? TextMuted : new Color(0.42f, 0.42f, 0.40f, 1f);
            }

            return usable ? TextPrimary : new Color(0.58f, 0.58f, 0.55f, 1f);
        }

        private static Color ChipColor(int display, bool usable)
        {
            Color color;
            switch (display)
            {
                case 1: color = ChipP1; break;
                case 2: color = ChipP2; break;
                case 3: color = ChipP3; break;
                case 4: color = ChipP4; break;
                default: color = ChipOff; break;
            }

            if (!usable)
            {
                color.r *= DimFactor.r;
                color.g *= DimFactor.g;
                color.b *= DimFactor.b;
                if (color.a < 0.5f)
                {
                    color.a = 0.28f;
                }
            }

            return color;
        }
    }
}
