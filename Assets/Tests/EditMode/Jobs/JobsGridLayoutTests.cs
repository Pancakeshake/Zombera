using System;
using NUnit.Framework;
using Zombera.Jobs.Presentation;

namespace Zombera.Tests.EditMode.Jobs
{
    public sealed class JobsGridLayoutTests
    {
        private static readonly int[] _counts = { 1, 6, 12 };

        [Test]
        public void InteractiveRectsNeverOverlap([ValueSource(nameof(_counts))] int members)
        {
            foreach (var expanded in new[] { -1, 0, 1 })
            {
                var layout = JobsGridLayout.Compute(members, JobsGridLayout.DefaultPanel, expanded);
                var rects = layout.InteractiveRects;
                for (var i = 0; i < rects.Count; i++)
                {
                    for (var j = i + 1; j < rects.Count; j++)
                    {
                        Assert.IsFalse(rects[i].Overlaps(rects[j]),
                            "members=" + members + " expanded=" + expanded + " overlap " + rects[i] + " / " + rects[j]);
                    }
                }
            }
        }

        [Test]
        public void EverythingVisibleIsInsideThePanel([ValueSource(nameof(_counts))] int members)
        {
            var layout = JobsGridLayout.Compute(members, JobsGridLayout.DefaultPanel, -1);
            foreach (var rect in layout.InteractiveRects)
            {
                Assert.IsTrue(rect.IsInside(layout.Panel), "outside panel: " + rect);
            }

            Assert.IsTrue(layout.TitleBar.IsInside(layout.Panel));
            Assert.IsTrue(layout.HeaderRow.IsInside(layout.Panel));
            Assert.IsTrue(layout.RowViewport.IsInside(layout.Panel));
            Assert.IsTrue(layout.PostsPanel.IsInside(layout.Panel));
            Assert.IsTrue(layout.AddGuardPost.IsInside(layout.Panel));
            Assert.IsTrue(layout.DrawPatrol.IsInside(layout.Panel));
            Assert.IsTrue(layout.ModeNumbers.IsInside(layout.Panel));
            Assert.IsTrue(layout.ModeSimple.IsInside(layout.Panel));
            Assert.IsTrue(layout.QuietHoursToggle.IsInside(layout.Panel));
            Assert.IsTrue(layout.OpenJobSummary.IsInside(layout.Panel));
            Assert.IsTrue(layout.PausedHint.IsInside(layout.Panel));
            Assert.IsTrue(layout.PostureBadge.IsInside(layout.Panel));

            for (var i = 0; i < layout.ColumnHeaders.Length; i++)
            {
                Assert.IsTrue(layout.ColumnHeaders[i].IsInside(layout.Panel), "header " + i);
            }

            for (var row = 0; row < layout.VisibleRows; row++)
            {
                Assert.IsTrue(layout.Rows[row].Row.IsInside(layout.RowViewport), "row " + row);
            }
        }

        [Test]
        public void ElevenColumnsElevenCellsEach()
        {
            var layout = JobsGridLayout.Compute(6, JobsGridLayout.DefaultPanel, -1);
            Assert.AreEqual(11, layout.ColumnHeaders.Length);
            Assert.AreEqual(6, layout.Rows.Length);
            for (var row = 0; row < layout.Rows.Length; row++)
            {
                Assert.AreEqual(11, layout.Rows[row].Cells.Length);
            }
        }

        [Test]
        public void ElevenColumnsFitBeforeTheRowTools()
        {
            var layout = JobsGridLayout.Compute(6, JobsGridLayout.DefaultPanel, -1);
            var lastHeader = layout.ColumnHeaders[layout.ColumnHeaders.Length - 1];
            var lastCell = layout.Rows[0].Cells[layout.Rows[0].Cells.Length - 1];
            Assert.LessOrEqual(lastHeader.Right, JobsGridLayout.DefaultPanel.Right);
            Assert.LessOrEqual(lastCell.Right, layout.Rows[0].Preset.X);
            Assert.GreaterOrEqual(lastCell.W, JobsGridLayout.MinCellSize);
        }

        [Test]
        public void CellsAreAtLeast34Px([ValueSource(nameof(_counts))] int members)
        {
            var layout = JobsGridLayout.Compute(members, JobsGridLayout.DefaultPanel, -1);
            var cells = 0;
            for (var row = 0; row < layout.Rows.Length; row++)
            {
                for (var column = 0; column < layout.Rows[row].Cells.Length; column++)
                {
                    var cell = layout.Rows[row].Cells[column];
                    Assert.GreaterOrEqual(cell.W, JobsGridLayout.MinCellSize, "cell width");
                    Assert.GreaterOrEqual(cell.H, JobsGridLayout.MinCellSize, "cell height");
                    cells++;
                }
            }

            Assert.AreEqual(members * 11, cells);
        }

        [Test]
        public void TwelveMembersScrollAndReportVisibleRows()
        {
            var layout = JobsGridLayout.Compute(12, JobsGridLayout.DefaultPanel, -1);
            Assert.Less(layout.VisibleRows, 12);
            Assert.Greater(layout.VisibleRows, 0);
            Assert.AreEqual(12, layout.Rows.Length);
            Assert.Greater(layout.ScrollContentHeight, layout.RowViewport.H);
            Assert.IsTrue(layout.Scrolls);
        }

        [Test]
        public void SixMembersFitWithoutScrolling()
        {
            var layout = JobsGridLayout.Compute(6, JobsGridLayout.DefaultPanel, 1);
            Assert.AreEqual(6, layout.VisibleRows);
            Assert.IsFalse(layout.Scrolls);
            Assert.IsTrue(layout.Rows[1].HasSchedule);
            Assert.IsFalse(layout.Rows[0].HasSchedule);
            Assert.AreEqual(24, layout.Rows[1].Hours.Length);
            Assert.AreEqual(3, layout.Rows[1].SchedulePresets.Length);
        }

        [Test]
        public void LayoutIsDeterministic()
        {
            var first = JobsGridLayout.Compute(6, JobsGridLayout.DefaultPanel, 1);
            var second = JobsGridLayout.Compute(6, JobsGridLayout.DefaultPanel, 1);
            Assert.AreEqual(first.VisibleRows, second.VisibleRows);
            Assert.AreEqual(first.ScrollContentHeight, second.ScrollContentHeight);
            Assert.AreEqual(first.Rows.Length, second.Rows.Length);
            for (var row = 0; row < first.Rows.Length; row++)
            {
                Assert.AreEqual(first.Rows[row].Row, second.Rows[row].Row, "row " + row);
                for (var column = 0; column < first.Rows[row].Cells.Length; column++)
                {
                    Assert.AreEqual(first.Rows[row].Cells[column], second.Rows[row].Cells[column]);
                }
            }

            Assert.AreEqual(first.InteractiveRects.Count, second.InteractiveRects.Count);
            for (var i = 0; i < first.InteractiveRects.Count; i++)
            {
                Assert.AreEqual(first.InteractiveRects[i], second.InteractiveRects[i]);
            }
        }

        [Test]
        public void InvalidExpandedRowIsIgnored()
        {
            var layout = JobsGridLayout.Compute(3, JobsGridLayout.DefaultPanel, 9);
            Assert.AreEqual(-1, layout.ExpandedRow);
            foreach (var row in layout.Rows)
            {
                Assert.IsFalse(row.HasSchedule);
            }
        }

        [Test]
        public void ClampsMemberCountToTwelve()
        {
            var layout = JobsGridLayout.Compute(99);
            Assert.AreEqual(12, layout.MemberCount);
            Assert.AreEqual(12, layout.Rows.Length);
        }
    }
}
