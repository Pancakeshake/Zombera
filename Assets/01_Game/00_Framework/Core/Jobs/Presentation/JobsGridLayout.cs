// Pure Jobs-tab layout: title bar, 11-column header, one row per member, schedule strip and the
// posts/patrol section. Design pixels (1672x940 frame); deterministic, no UnityEngine types.
using System;

namespace Zombera.Jobs.Presentation
{
    /// <summary>
    ///     Computes the whole Jobs tab. Content is laid out top-left to bottom-right; rows that do not fit
    ///     the viewport are still returned (in scroll-content coordinates) and are marked not visible.
    /// </summary>
    public static class JobsGridLayout
    {
        public const int ColumnCount = JobColumns.Count;
        public const int HourCount = DaySchedule.HourCount;
        public const int SchedulePresetCount = 3;

        /// <summary>Hard floor for a priority cell, per the UI brief.</summary>
        public const float MinCellSize = 34f;

        public const float DesignWidth = 1672f;
        public const float DesignHeight = 940f;

        public const float Pad = 12f;
        public const float RowHeight = 52f;
        public const float RowGap = 6f;
        // Eleven cells must stop before the row tools start at +922; 52 + 6 gap leaves 18 px of slack.
        // 58 px was the ten-column width and overlapped the preset button at the eleventh column.
        public const float CellWidth = 52f;
        public const float CellHeight = 38f;
        public const float CellGap = 6f;

        public const float ScheduleStripHeight = 54f;

        public static readonly LayoutRect DefaultPanel = new(120f, 115f, 1432f, 635f);

        private const float TitleBarHeight = 52f;
        private const float HeaderHeight = 32f;
        private const float PostsHeight = 108f;
        private const float RowTopInset = 8f;
        private const float ExpandedShift = RowGap + ScheduleStripHeight;

        // Fixed horizontal anchors inside the default panel width (1432).
        private const float IdentityWidth = 250f;
        private const float CellOffset = 272f;
        private const float ToolPresetWidth = 118f;
        private const float ToolLeashWidth = 104f;
        private const float ToolBackWidth = 112f;
        private const float ToolExpandWidth = 136f;

        public static JobsGridLayoutResult Compute(int memberCount) =>
            Compute(memberCount, DefaultPanel, -1);

        public static JobsGridLayoutResult Compute(int memberCount, LayoutRect panel, int expandedRow)
        {
            if (memberCount < 0)
            {
                memberCount = 0;
            }
            else if (memberCount > 12)
            {
                memberCount = 12;
            }

            if (expandedRow >= memberCount)
            {
                expandedRow = -1;
            }

            var result = new JobsGridLayoutResult
            {
                Panel = panel,
                MemberCount = memberCount,
                ExpandedRow = expandedRow,
                RowStride = RowHeight + RowGap
            };

            LayoutTitleBar(result, panel);
            LayoutHeader(result, panel);

            var viewportY = panel.Y + TitleBarHeight + HeaderHeight;
            var postsY = panel.Bottom - Pad - PostsHeight;
            var viewportH = postsY - viewportY - 8f;
            if (viewportH < RowHeight)
            {
                viewportH = RowHeight;
            }

            result.RowViewport = new LayoutRect(panel.X + 4f, viewportY, panel.W - 8f, viewportH);
            result.VisibleRows = FitRows(viewportH, memberCount, expandedRow);
            result.ScrollContentHeight = RowTopInset + (memberCount * RowHeight) +
                                         (memberCount > 1 ? (memberCount - 1) * RowGap : 0f) +
                                         (expandedRow >= 0 ? ExpandedShift : 0f);

            LayoutPosts(result, panel, postsY);
            LayoutRows(result, viewportY, viewportH);
            CollectInteractive(result);
            return result;
        }

        private static void LayoutTitleBar(JobsGridLayoutResult result, in LayoutRect panel)
        {
            var y = panel.Y;
            result.TitleBar = new LayoutRect(panel.X, y, panel.W, TitleBarHeight);
            result.TitleLabel = new LayoutRect(panel.X + Pad, y + 9f, 90f, 34f);
            result.ModeNumbers = new LayoutRect(panel.X + 112f, y + 10f, 86f, 32f);
            result.ModeSimple = new LayoutRect(panel.X + 202f, y + 10f, 78f, 32f);
            result.PostureBadge = new LayoutRect(panel.X + 292f, y + 10f, 112f, 32f);
            result.QuietHoursToggle = new LayoutRect(panel.X + 412f, y + 10f, 136f, 32f);
            result.PausedHint = new LayoutRect(panel.Right - Pad - 420f, y + 12f, 420f, 28f);
            var summaryX = panel.X + 562f;
            result.OpenJobSummary = new LayoutRect(summaryX, y + 12f,
                Math.Max(120f, result.PausedHint.X - 12f - summaryX), 28f);
        }

        private static void LayoutHeader(JobsGridLayoutResult result, in LayoutRect panel)
        {
            var y = panel.Y + TitleBarHeight;
            result.HeaderRow = new LayoutRect(panel.X, y, panel.W, HeaderHeight);
            result.MemberLabel = new LayoutRect(panel.X + Pad, y + 4f, IdentityWidth, 24f);
            result.ColumnHeaders = new LayoutRect[ColumnCount];
            for (var column = 0; column < ColumnCount; column++)
            {
                result.ColumnHeaders[column] = new LayoutRect(
                    panel.X + CellOffset + (column * (CellWidth + CellGap)), y, CellWidth, HeaderHeight);
            }
        }

        private static void LayoutPosts(JobsGridLayoutResult result, in LayoutRect panel, float postsY)
        {
            result.PostsPanel = new LayoutRect(panel.X, postsY, panel.W, PostsHeight);
            result.PostsTitle = new LayoutRect(panel.X + Pad, postsY + 8f, 260f, 20f);
            result.PostsList = new LayoutRect(panel.X + Pad, postsY + 30f, panel.W - (2f * Pad), 16f);
            result.AddGuardPost = new LayoutRect(panel.X + Pad, postsY + 48f, 200f, 30f);
            result.DrawPatrol = new LayoutRect(panel.X + Pad + 210f, postsY + 48f, 180f, 30f);
            result.PostsNote = new LayoutRect(panel.X + Pad + 402f, postsY + 46f, 380f, 32f);
        }

        private static void LayoutRows(JobsGridLayoutResult result, float viewportY, float viewportH)
        {
            var panel = result.Panel;
            var rowX = panel.X + Pad;
            var rowW = panel.W - (2f * Pad);
            result.Rows = new JobsRowLayout[result.MemberCount];

            for (var index = 0; index < result.MemberCount; index++)
            {
                var shift = result.ExpandedRow >= 0 && index > result.ExpandedRow ? ExpandedShift : 0f;
                var rowY = viewportY + RowTopInset + (index * result.RowStride) + shift;
                var row = new JobsRowLayout
                {
                    Index = index,
                    IsVisible = index < result.VisibleRows,
                    Expanded = index == result.ExpandedRow,
                    Row = new LayoutRect(rowX, rowY, rowW, RowHeight)
                };

                row.Portrait = new LayoutRect(rowX + 6f, rowY + 8f, 36f, 36f);
                row.Name = new LayoutRect(rowX + 48f, rowY + 6f, 196f, 20f);
                row.Status = new LayoutRect(rowX + 48f, rowY + 25f, 100f, 18f);
                row.ProgressBar = new LayoutRect(rowX + 154f, rowY + 31f, 88f, 9f);
                LayoutTools(row, panel, rowY);
                LayoutCells(row, panel, rowY);

                if (index == result.ExpandedRow)
                {
                    LayoutScheduleStrip(row, rowX, rowW, rowY + RowHeight + 4f);
                }

                result.Rows[index] = row;
            }
        }

        private static void LayoutTools(JobsRowLayout row, in LayoutRect panel, float rowY)
        {
            var y = rowY + 11f;
            var presetX = panel.X + 922f;
            row.Preset = new LayoutRect(presetX, y, ToolPresetWidth, 30f);
            row.Leash = new LayoutRect(presetX + ToolPresetWidth + 6f, y, ToolLeashWidth, 30f);
            row.BackToWork = new LayoutRect(row.Leash.Right + 6f, y, ToolBackWidth, 30f);
            row.ExpandToggle = new LayoutRect(row.BackToWork.Right + 6f, y, ToolExpandWidth, 30f);
        }

        private static void LayoutCells(JobsRowLayout row, in LayoutRect panel, float rowY)
        {
            row.Cells = new LayoutRect[ColumnCount];
            var y = rowY + 7f;
            for (var column = 0; column < ColumnCount; column++)
            {
                row.Cells[column] = new LayoutRect(
                    panel.X + CellOffset + (column * (CellWidth + CellGap)), y, CellWidth, CellHeight);
            }
        }

        private static void LayoutScheduleStrip(JobsRowLayout row, float rowX, float rowW, float stripY)
        {
            row.ScheduleStrip = new LayoutRect(rowX, stripY, rowW, ScheduleStripHeight);
            row.Hours = new LayoutRect[HourCount];
            const float hourX = 4f;
            const float hourGap = 3f;
            var hoursWidth = rowW - 8f;
            var hourWidth = (hoursWidth - ((HourCount - 1) * hourGap)) / HourCount;
            for (var hour = 0; hour < HourCount; hour++)
            {
                row.Hours[hour] = new LayoutRect(rowX + hourX + (hour * (hourWidth + hourGap)),
                    stripY + 3f, hourWidth, 20f);
            }

            row.SchedulePresets = new LayoutRect[SchedulePresetCount];
            for (var preset = 0; preset < SchedulePresetCount; preset++)
            {
                row.SchedulePresets[preset] = new LayoutRect(rowX + 4f + (preset * 100f),
                    stripY + 30f, 92f, 20f);
            }
        }

        private static int FitRows(float viewportH, int memberCount, int expandedRow)
        {
            var available = viewportH - RowTopInset;
            var fit = (int)Math.Floor((available + RowGap) / (RowHeight + RowGap));
            if (expandedRow >= 0 && expandedRow < fit)
            {
                fit = (int)Math.Floor((available - ExpandedShift + RowGap) / (RowHeight + RowGap));
            }

            if (fit > memberCount)
            {
                fit = memberCount;
            }

            return Math.Max(0, fit);
        }

        private static void CollectInteractive(JobsGridLayoutResult result)
        {
            var viewport = result.RowViewport;
            Add(result, result.ModeNumbers);
            Add(result, result.ModeSimple);
            Add(result, result.QuietHoursToggle);
            Add(result, result.AddGuardPost);
            Add(result, result.DrawPatrol);

            for (var i = 0; i < result.Rows.Length; i++)
            {
                var row = result.Rows[i];
                if (!row.IsVisible)
                {
                    continue;
                }

                Add(result, row.Preset);
                Add(result, row.Leash);
                Add(result, row.ExpandToggle);
                if (row.BackToWork.Bottom <= viewport.Bottom)
                {
                    Add(result, row.BackToWork);
                }

                for (var column = 0; column < row.Cells.Length; column++)
                {
                    Add(result, row.Cells[column]);
                }

                AddSchedule(result, row, viewport);
            }
        }

        private static void AddSchedule(JobsGridLayoutResult result, JobsRowLayout row, in LayoutRect viewport)
        {
            if (!row.HasSchedule || row.ScheduleStrip.Bottom > viewport.Bottom)
            {
                return;
            }

            for (var hour = 0; hour < row.Hours.Length; hour++)
            {
                Add(result, row.Hours[hour]);
            }

            for (var preset = 0; preset < row.SchedulePresets.Length; preset++)
            {
                Add(result, row.SchedulePresets[preset]);
            }
        }

        private static void Add(JobsGridLayoutResult result, in LayoutRect rect)
        {
            if (!rect.IsEmpty)
            {
                result.InteractiveRects.Add(rect);
            }
        }
    }
}
