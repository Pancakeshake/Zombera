// One member row and the whole Jobs-tab layout, in design pixels. Plain data: no Unity types.
using System.Collections.Generic;

namespace Zombera.Jobs.Presentation
{
    /// <summary>Per-member row rects. Rows past <see cref="JobsGridLayoutResult.VisibleRows" /> live in scroll content.</summary>
    public sealed class JobsRowLayout
    {
        public int Index;
        public bool IsVisible;
        public bool Expanded;
        public LayoutRect Row;
        public LayoutRect Portrait;
        public LayoutRect Name;
        public LayoutRect Status;
        public LayoutRect ProgressBar;
        public LayoutRect Preset;
        public LayoutRect Leash;
        public LayoutRect BackToWork;
        public LayoutRect ExpandToggle;
        public LayoutRect[] Cells;

        /// <summary>Empty when the row is not expanded.</summary>
        public LayoutRect ScheduleStrip;
        public LayoutRect[] Hours;
        public LayoutRect[] SchedulePresets;

        public bool HasSchedule => !ScheduleStrip.IsEmpty;
    }

    /// <summary>All rects for the Jobs tab. Computed once per roster/expand change.</summary>
    public sealed class JobsGridLayoutResult
    {
        public LayoutRect Panel;
        public LayoutRect TitleBar;
        public LayoutRect TitleLabel;
        public LayoutRect ModeNumbers;
        public LayoutRect ModeSimple;
        public LayoutRect PostureBadge;
        public LayoutRect QuietHoursToggle;
        public LayoutRect OpenJobSummary;
        public LayoutRect PausedHint;

        public LayoutRect HeaderRow;
        public LayoutRect MemberLabel;
        public LayoutRect[] ColumnHeaders;

        public LayoutRect RowViewport;
        public LayoutRect PostsPanel;
        public LayoutRect PostsTitle;
        public LayoutRect PostsList;
        public LayoutRect AddGuardPost;
        public LayoutRect DrawPatrol;
        public LayoutRect PostsNote;

        public JobsRowLayout[] Rows;
        public int MemberCount;
        public int VisibleRows;
        public int ExpandedRow;
        public float RowStride;

        /// <summary>Content height measured from the row viewport's top edge, in design px.</summary>
        public float ScrollContentHeight;

        public bool Scrolls => ScrollContentHeight > RowViewport.H + 0.5f;

        /// <summary>
        ///     Rects the player can click. Only visible rows are listed; rows and strips that have scrolled
        ///     out of the viewport are excluded, which keeps the overlap/inside invariants meaningful.
        /// </summary>
        public readonly List<LayoutRect> InteractiveRects = new(160);
    }
}
