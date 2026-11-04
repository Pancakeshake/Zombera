// Failing-first proofs for the old-save overflow rule: a load restores only the first
// max(0, SquadManager.EffectiveSquadCap - 1) rows and keeps every later row unchanged in a pending list,
// and the next save writes those rows back after the captured rows. The pure rule lives in
// Assets/01_Game/02_World/SaveIntegration/SquadOverflowRows.cs and is linked by JobsCore.Tests.csproj.
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.Jobs.Offline
{
    public sealed class SquadOverflowRowsTests
    {
        [Test]
        public void SeventeenRowsWithCapSixRestoreFiveAndKeepTwelvePendingInSaveOrder()
        {
            var rows = BuildRows(17);

            var split = SquadOverflowRows.Split(rows, 5);

            CollectionAssert.AreEqual(
                new[] { "unit-01", "unit-02", "unit-03", "unit-04", "unit-05" },
                split.Restore.Select(row => row.UnitId).ToArray());
            CollectionAssert.AreEqual(
                new[]
                {
                    "unit-06", "unit-07", "unit-08", "unit-09", "unit-10", "unit-11",
                    "unit-12", "unit-13", "unit-14", "unit-15", "unit-16", "unit-17"
                },
                split.Overflow.Select(row => row.UnitId).ToArray(),
                "every row after the restore limit must stay pending in save order");
            Assert.AreSame(rows[0], split.Restore[0], "the restore path must use the saved row object");
            Assert.AreSame(rows[16], split.Overflow[11], "the pending list must keep the same saved row object");
        }

        [Test]
        public void NextSaveWritesAllSeventeenRowsBackAndPendingRowsAreValueEqual()
        {
            var rows = BuildRows(17);
            var split = SquadOverflowRows.Split(rows, 5);
            var captured = rows
                .Take(5)
                .Select(row => new Row(row.UnitId, row.SquadRole, row.Position))
                .ToList();

            var merged = SquadOverflowRows.MergeForSave(captured, split.Overflow, row => row.UnitId);

            Assert.AreEqual(17, merged.Count, "the next save must not delete the pending rows");
            for (var i = 0; i < captured.Count; i++)
                Assert.AreSame(captured[i], merged[i], "captured rows stay first and unchanged");

            for (var i = 0; i < split.Overflow.Count; i++)
            {
                var mergedRow = merged[captured.Count + i];
                Assert.AreSame(split.Overflow[i], mergedRow, "a pending row is written back as the same object");
                AssertRowEqual(rows[captured.Count + i], mergedRow);
            }
        }

        [Test]
        public void PendingRowCapturedLiveIsNotWrittenTwice()
        {
            var rows = BuildRows(17);
            var split = SquadOverflowRows.Split(rows, 5);
            var captured = split.Restore
                .Select(row => new Row(row.UnitId, row.SquadRole, row.Position))
                .ToList();
            captured.Add(new Row("unit-06", 2, 6));

            var merged = SquadOverflowRows.MergeForSave(captured, split.Overflow, row => row.UnitId);

            Assert.AreEqual(17, merged.Count, "the 5 restored rows plus the live unit-06 plus 11 pending rows");
            Assert.AreEqual(
                1,
                merged.Count(row => row.UnitId == "unit-06"),
                "the live captured row is the only unit-06 written");
            Assert.AreSame(captured[5], merged[5], "the live captured row wins");
            Assert.AreSame(split.Overflow[1], merged[6], "the rest of the pending rows keep their order");
        }

        [Test]
        public void ThreeRowSaveUnderTheCapHasNoPendingRows()
        {
            var rows = BuildRows(3);

            var split = SquadOverflowRows.Split(rows, 5);

            Assert.AreEqual(3, split.Restore.Count);
            Assert.AreEqual(0, split.Overflow.Count);
        }

        [Test]
        public void NewSessionClearsPendingSoTheNextSaveWritesNoStaleRows()
        {
            var previousRows = BuildRows(17);
            var previous = SquadOverflowRows.Split(previousRows, 5);
            var pending = new List<Row>(previous.Overflow);
            Assert.AreEqual(12, pending.Count);

            // PlayerSaveProvider clears this list when a new session starts, before the next save.
            pending.Clear();

            var newRows = BuildRows(3, "new-");
            var nextSession = SquadOverflowRows.Split(newRows, 5);
            pending.AddRange(nextSession.Overflow);

            var merged = SquadOverflowRows.MergeForSave(nextSession.Restore, pending, row => row.UnitId);

            CollectionAssert.AreEqual(
                new[] { "new-01", "new-02", "new-03" },
                merged.Select(row => row.UnitId).ToArray(),
                "a following save in a new session must not carry rows from the previous session");
        }

        [Test]
        public void ZeroRestoreLimitRestoresNothingAndKeepsEveryRow()
        {
            var rows = BuildRows(4);

            var split = SquadOverflowRows.Split(rows, 0);

            Assert.AreEqual(0, split.Restore.Count);
            Assert.AreEqual(4, split.Overflow.Count);
            CollectionAssert.AreEqual(
                rows.Select(row => row.UnitId).ToArray(),
                split.Overflow.Select(row => row.UnitId).ToArray());
        }

        private static List<Row> BuildRows(int count, string idPrefix = "unit-")
        {
            var rows = new List<Row>(count);
            for (var i = 1; i <= count; i++)
                rows.Add(new Row(idPrefix + i.ToString("00"), 2, i));

            return rows;
        }

        private static void AssertRowEqual(Row expected, Row actual)
        {
            Assert.AreEqual(expected.UnitId, actual.UnitId);
            Assert.AreEqual(expected.SquadRole, actual.SquadRole);
            Assert.AreEqual(expected.Position, actual.Position);
        }

        private sealed class Row
        {
            public Row(string unitId, int squadRole, int position)
            {
                UnitId = unitId;
                SquadRole = squadRole;
                Position = position;
            }

            public string UnitId { get; }
            public int SquadRole { get; }
            public int Position { get; }
        }
    }
}
