// Failing-first coverage for restored squad UnitId ownership. Each case feeds plain units to the policy and
// then applies the decision the same way the load path does: evictions first, the preassigned write next,
// and the restore target last.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.Jobs.Offline
{
    public sealed class SquadRestoreIdClaimsTests
    {
        [Test]
        public void Repro_SurvivorHoldingRecruitId_IsEvicted_SoOneHolderRemains()
        {
            var units = new List<FakeUnit>
            {
                new("S", "R"),
                new("M", "R", isSquadMember: true)
            };
            var rows = new[] { "R" };
            var preassigned = Preassigned(("R", "M"));

            var decisions = Resolve(units, rows, preassigned);
            Apply(units, rows, decisions, preassigned);

            Assert.Multiple(() =>
            {
                Assert.AreEqual("M", decisions[0].TargetKey,
                    "the preassigned member must be the target, not the earlier survivor");
                CollectionAssert.AreEqual(new[] { "S" }, decisions[0].EvictedKeys,
                    "the survivor must be evicted from the saved id");
                Assert.AreEqual(1, CountHolders(units, "R"), "exactly one unit may hold the saved id");
                Assert.AreEqual(1, CountCapturedRows(units, rows), "the next save must write one row");
            });
        }

        [Test]
        public void NoCollision_KeepsThePreassignedMemberAndEvictsNobody()
        {
            var units = new List<FakeUnit>
            {
                new("S", "X"),
                new("M", "R", isSquadMember: true)
            };
            var rows = new[] { "R" };
            var preassigned = Preassigned(("R", "M"));

            var decisions = Resolve(units, rows, preassigned);

            Assert.Multiple(() =>
            {
                Assert.AreEqual("M", decisions[0].TargetKey);
                CollectionAssert.IsEmpty(decisions[0].EvictedKeys, "a unique saved id needs no eviction");
            });

            Apply(units, rows, decisions, preassigned);

            Assert.Multiple(() =>
            {
                Assert.AreEqual(1, CountHolders(units, "R"));
                Assert.AreEqual(1, CountCapturedRows(units, rows));
            });
        }

        [Test]
        public void TwoRows_TakeTheirOwnMembers_AndEvictOnlyTheCollidingSurvivor()
        {
            var units = new List<FakeUnit>
            {
                new("S", "R2"),
                new("M1", "R1", isSquadMember: true),
                new("M2", "R2", isSquadMember: true)
            };
            var rows = new[] { "R1", "R2" };
            var preassigned = Preassigned(("R1", "M1"), ("R2", "M2"));

            var decisions = Resolve(units, rows, preassigned);
            Apply(units, rows, decisions, preassigned);

            Assert.Multiple(() =>
            {
                Assert.AreEqual("M1", decisions[0].TargetKey);
                Assert.AreEqual("M2", decisions[1].TargetKey, "the second row must use its own member");
                CollectionAssert.IsEmpty(decisions[0].EvictedKeys);
                CollectionAssert.AreEqual(new[] { "S" }, decisions[1].EvictedKeys,
                    "only the survivor holding R2 may be evicted");
                Assert.AreEqual(1, CountHolders(units, "R1"));
                Assert.AreEqual(1, CountHolders(units, "R2"));
                Assert.AreEqual(2, CountCapturedRows(units, rows), "two rows, two squad members");
            });
        }

        [Test]
        public void RowWithoutPreassignedCandidate_KeepsTheFirstHolderFallback_AndEvictsNobody()
        {
            var units = new List<FakeUnit>
            {
                new("S1", "R"),
                new("S2", "R")
            };
            var rows = new[] { "R" };
            var preassigned = Preassigned();

            var decisions = Resolve(units, rows, preassigned);

            Assert.Multiple(() =>
            {
                Assert.AreEqual("S1", decisions[0].TargetKey, "the fallback is still the first active holder");
                CollectionAssert.IsEmpty(decisions[0].EvictedKeys, "a fallback row evicts nobody");
            });

            Apply(units, rows, decisions, preassigned);

            Assert.AreEqual(2, CountHolders(units, "R"), "the fallback deliberately leaves the other holder alone");
            Assert.AreEqual(1, CountCapturedRows(units, rows), "only the adopted unit is a squad member");
        }

        [Test]
        public void PlayerIsNeverTargetedOrEvicted()
        {
            var units = new List<FakeUnit>
            {
                new("P", "R", isPlayer: true),
                new("S", "R"),
                new("M", "R", isSquadMember: true)
            };
            var rows = new[] { "R" };
            var preassigned = Preassigned(("R", "M"));

            var decisions = Resolve(units, rows, preassigned);

            Assert.Multiple(() =>
            {
                Assert.IsFalse(decisions[0].HasTarget && decisions[0].TargetKey == "P",
                    "the player must never be the restore target");
                CollectionAssert.DoesNotContain(decisions[0].EvictedKeys, "P",
                    "the player must never be evicted");
            });

            Apply(units, rows, decisions, preassigned);

            Assert.Multiple(() =>
            {
                Assert.AreEqual("R", units[0].UnitId, "the player keeps its id");
                Assert.IsFalse(units[0].IsSquadMember, "the player is not adopted into the squad");
            });
        }

        private static List<SquadRestoreIdDecision<string>> Resolve(
            IReadOnlyList<FakeUnit> units,
            IReadOnlyList<string> rows,
            IReadOnlyDictionary<string, string> preassigned)
        {
            var claims = new List<SquadRestoreIdUnit<string>>(units.Count);
            for (var i = 0; i < units.Count; i++)
                claims.Add(new SquadRestoreIdUnit<string>(units[i].Key, units[i].UnitId, units[i].IsPlayer));

            return SquadRestoreIdClaims<string>.Resolve(claims, rows, preassigned);
        }

        private static void Apply(
            List<FakeUnit> units,
            IReadOnlyList<string> rows,
            IReadOnlyList<SquadRestoreIdDecision<string>> decisions,
            IReadOnlyDictionary<string, string> preassigned)
        {
            for (var i = 0; i < decisions.Count; i++)
            {
                var evictedKeys = decisions[i].EvictedKeys;
                for (var j = 0; j < evictedKeys.Count; j++)
                {
                    var evicted = Find(units, evictedKeys[j]);
                    if (evicted != null) evicted.UnitId = "fresh-" + evicted.Key;
                }
            }

            foreach (var pair in preassigned)
            {
                var target = Find(units, pair.Value);
                if (target == null) continue;

                target.UnitId = pair.Key;
                target.IsSquadMember = true;
            }

            for (var i = 0; i < decisions.Count; i++)
            {
                if (!decisions[i].HasTarget) continue;

                var target = Find(units, decisions[i].TargetKey);
                if (target == null) continue;

                target.UnitId = rows[i];
                target.IsSquadMember = true;
            }
        }

        private static FakeUnit Find(List<FakeUnit> units, string key)
        {
            for (var i = 0; i < units.Count; i++)
                if (units[i].Key == key) return units[i];

            return null;
        }

        private static int CountHolders(List<FakeUnit> units, string unitId)
        {
            var count = 0;
            for (var i = 0; i < units.Count; i++)
                if (units[i].UnitId == unitId) count++;

            return count;
        }

        private static int CountCapturedRows(List<FakeUnit> units, IReadOnlyList<string> rows)
        {
            var count = 0;
            for (var i = 0; i < units.Count; i++)
            {
                if (!units[i].IsSquadMember) continue;

                for (var j = 0; j < rows.Count; j++)
                {
                    if (units[i].UnitId != rows[j]) continue;
                    count++;
                    break;
                }
            }

            return count;
        }

        private static Dictionary<string, string> Preassigned(params (string Row, string Key)[] pairs)
        {
            var map = new Dictionary<string, string>();
            for (var i = 0; i < pairs.Length; i++) map[pairs[i].Row] = pairs[i].Key;

            return map;
        }

        private sealed class FakeUnit
        {
            public FakeUnit(string key, string unitId, bool isPlayer = false, bool isSquadMember = false)
            {
                Key = key;
                UnitId = unitId;
                IsPlayer = isPlayer;
                IsSquadMember = isSquadMember;
            }

            public string Key { get; }
            public string UnitId { get; set; }
            public bool IsPlayer { get; }
            public bool IsSquadMember { get; set; }
        }
    }
}
