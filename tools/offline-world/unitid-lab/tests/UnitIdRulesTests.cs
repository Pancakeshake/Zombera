using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.UnitIdLab.Tests
{
    [TestFixture]
    public sealed class UnitIdRulesTests
    {
        private const string BakedPrefabId = "3ff9e8b83dea4e299e30093714fe1ca3";
        private const string RestoredId = "9f0d2a455f8e4c05994f6f1d9a2b7c31";

        [Test]
        public void TwoInstancesClonedFromBakedPrefab_EachAwake_GetsDistinctNonBakedIds()
        {
            var prefab = new TestUnit(BakedPrefabId);
            var first = prefab.Clone();
            var second = prefab.Clone();

            first.Awake();
            second.Awake();

            Assert.Multiple(() =>
            {
                Assert.That(first.UnitId, Is.Not.EqualTo(second.UnitId));
                Assert.That(first.UnitId, Is.Not.EqualTo(BakedPrefabId));
                Assert.That(second.UnitId, Is.Not.EqualTo(BakedPrefabId));
                Assert.That(first.UnitId, Is.Not.Empty);
                Assert.That(second.UnitId, Is.Not.Empty);
            });
        }

        [Test]
        public void TwoInstancesClonedFromEmptyPrefab_EachAwake_GetsDistinctNonBlankIds()
        {
            var prefab = new TestUnit(string.Empty);
            var first = prefab.Clone();
            var second = prefab.Clone();

            first.Awake();
            second.Awake();

            Assert.Multiple(() =>
            {
                Assert.That(first.UnitId, Is.Not.EqualTo(second.UnitId));
                Assert.That(first.UnitId, Is.Not.Empty);
                Assert.That(second.UnitId, Is.Not.Empty);
            });
        }

        [Test]
        public void SaveRoundTrip_RestoreKeepsSavedIdThroughLaterUnitIdReadAndAwake()
        {
            var prefab = new TestUnit(BakedPrefabId);
            var sessionOneUnit = prefab.Clone();
            sessionOneUnit.Awake();
            var savedId = sessionOneUnit.UnitId;

            var json = JsonSerializer.Serialize(new SaveRecord { unitId = savedId });
            var loadedRecord = JsonSerializer.Deserialize<SaveRecord>(json);

            var sessionTwoUnit = prefab.Clone();
            sessionTwoUnit.Awake();
            sessionTwoUnit.AssignUnitIdForRestore(loadedRecord.unitId);

            Assert.That(sessionTwoUnit.UnitId, Is.EqualTo(savedId));

            sessionTwoUnit.Awake();
            Assert.That(sessionTwoUnit.UnitId, Is.EqualTo(savedId));
        }

        [Test]
        public void RestoreBeforeFirstAwake_KeepsRestoredId()
        {
            var prefab = new TestUnit(BakedPrefabId);
            var inactiveClone = prefab.Clone();

            inactiveClone.AssignUnitIdForRestore(RestoredId);
            inactiveClone.Awake();

            Assert.That(inactiveClone.UnitId, Is.EqualTo(RestoredId));
        }

        [Test]
        public void OldSaveCarryingBakedId_OnlyRestoredRecruitKeepsIt()
        {
            var prefab = new TestUnit(BakedPrefabId);

            var population = Enumerable.Range(0, 20).Select(_ => prefab.Clone()).ToList();
            foreach (var populationUnit in population) populationUnit.Awake();

            var restoredRecruit = prefab.Clone();
            restoredRecruit.AssignUnitIdForRestore(BakedPrefabId);
            restoredRecruit.Awake();

            var allUnits = population.Append(restoredRecruit).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(allUnits.Count(unit => unit.UnitId == BakedPrefabId), Is.EqualTo(1));
                Assert.That(allUnits.Single(unit => unit.UnitId == BakedPrefabId), Is.SameAs(restoredRecruit));
                Assert.That(population.Select(unit => unit.UnitId).Distinct().Count(), Is.EqualTo(20));
            });
        }

        [Test]
        public void BlankRestoreKeepsCurrentId_AndRegeneratedIdSurvivesAwake()
        {
            var prefab = new TestUnit(BakedPrefabId);
            var unit = prefab.Clone();
            unit.Awake();
            var beforeBlankRestore = unit.UnitId;

            unit.AssignUnitIdForRestore("   ");
            Assert.That(unit.UnitId, Is.EqualTo(beforeBlankRestore));

            unit.RegenerateUnitId();
            var regeneratedId = unit.UnitId;
            Assert.That(regeneratedId, Is.Not.Empty);
            Assert.That(regeneratedId, Is.Not.EqualTo(beforeBlankRestore));

            unit.Awake();
            Assert.That(unit.UnitId, Is.EqualTo(regeneratedId));
        }

        private sealed class SaveRecord
        {
            public string unitId { get; set; }
        }

        /// <summary>
        ///     Models the order in which a Unit instance invokes the pure rules:
        ///     Instantiate copies the serialized id but not the issued flag.
        /// </summary>
        private sealed class TestUnit
        {
            private string _unitId;
            private bool _issued;

            public TestUnit(string serializedUnitId)
            {
                _unitId = serializedUnitId;
            }

            public string UnitId
            {
                get
                {
                    if (!_issued)
                    {
                        _unitId = UnitIdRules.IssueRuntimeId(_unitId, _issued, UnitIdRules.NewId);
                        _issued = true;
                    }

                    return _unitId;
                }
            }

            public TestUnit Clone()
            {
                return new TestUnit(_unitId);
            }

            public void Awake()
            {
                _unitId = UnitIdRules.IssueRuntimeId(_unitId, _issued, UnitIdRules.NewId);
                _issued = true;
            }

            public void AssignUnitIdForRestore(string restoredUnitId)
            {
                if (string.IsNullOrWhiteSpace(restoredUnitId)) return;

                _unitId = UnitIdRules.ApplyRestore(_unitId, restoredUnitId);
                _issued = true;
            }

            public void RegenerateUnitId()
            {
                _unitId = UnitIdRules.NewId();
                _issued = true;
            }
        }
    }
}
