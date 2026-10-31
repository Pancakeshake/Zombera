// StructureAdoptRules tests: the Unity-free half of adopting a piece the placement commit already spawned.
// Reparenting, tile roots, marker/gate lookup, footprint resolution and the break subscription stay
// Unity-only; this covers the idempotent decision and the HP write-back claim.
//
// The rule lives in Zombera.World (02_World/Building), but Zombera.Tests.Building references only
// Zombera.Core and this task does not touch asmdefs. The tests therefore run in the offline core project,
// which links both files; the Unity test assembly compiles this file empty.
#if !UNITY_EDITOR
using System;
using NUnit.Framework;
using Zombera.Building;
using Zombera.World.Building.Streaming;

namespace Zombera.Tests.Building
{
    public sealed class StructureAdoptRulesTests
    {
        [Test]
        public void Decide_FreshRecordWithRoot_Adopts()
        {
            Assert.That(
                StructureAdoptRules.Decide(CreateRecord(7L), true, false),
                Is.EqualTo(StructureAdoptOutcome.Adopt));
        }

        [Test]
        public void Decide_SameIdAlreadyAdopted_ReturnsAlreadyAdopted()
        {
            var first = StructureAdoptRules.Decide(CreateRecord(7L), true, false);
            var second = StructureAdoptRules.Decide(CreateRecord(7L), true, alreadyAdopted: true);

            Assert.That(first, Is.EqualTo(StructureAdoptOutcome.Adopt));
            Assert.That(second, Is.EqualTo(StructureAdoptOutcome.AlreadyAdopted));
        }

        [Test]
        public void Decide_AlreadyAdopted_WinsOverOtherRejections()
        {
            Assert.That(
                StructureAdoptRules.Decide(CreateRecord(7L), hasRoot: false, alreadyAdopted: true),
                Is.EqualTo(StructureAdoptOutcome.AlreadyAdopted));
        }

        [Test]
        public void Decide_NullRecord_ReturnsNoRecord()
        {
            Assert.That(
                StructureAdoptRules.Decide(null, true, false),
                Is.EqualTo(StructureAdoptOutcome.NoRecord));
        }

        [Test]
        public void Decide_Ghost_IsNeverAdopted()
        {
            var record = CreateRecord(7L);
            record.State = StructureState.Ghost;

            Assert.That(
                StructureAdoptRules.Decide(record, true, false),
                Is.EqualTo(StructureAdoptOutcome.Ghost));
        }

        [Test]
        public void Decide_ZeroStructureId_ReturnsNoStructureId()
        {
            Assert.That(
                StructureAdoptRules.Decide(CreateRecord(0L), true, false),
                Is.EqualTo(StructureAdoptOutcome.NoStructureId));
        }

        [Test]
        public void Decide_MissingRoot_ReturnsNoRoot()
        {
            Assert.That(
                StructureAdoptRules.Decide(CreateRecord(7L), hasRoot: false, alreadyAdopted: false),
                Is.EqualTo(StructureAdoptOutcome.NoRoot));
        }

        [Test]
        public void HpMatchesRecord_EqualHp_ClaimsWriteBack()
        {
            Assert.That(StructureAdoptRules.HpMatchesRecord(175f, 175f), Is.True);
        }

        [Test]
        public void HpMatchesRecord_WithinAbsoluteTolerance_ClaimsWriteBack()
        {
            Assert.That(StructureAdoptRules.HpMatchesRecord(175.005f, 175f), Is.True);
        }

        [Test]
        public void HpMatchesRecord_PrefabDefaultDiffers_DoesNotClaimWriteBack()
        {
            Assert.That(StructureAdoptRules.HpMatchesRecord(250f, 175f), Is.False);
        }

        [Test]
        public void HpMatchesRecord_ZeroRecordHp_DoesNotClaimWriteBack()
        {
            Assert.That(StructureAdoptRules.HpMatchesRecord(0f, 0f), Is.False);
        }

        private static StructureRecord CreateRecord(long id) =>
            new(
                new StructureId(id),
                "wall",
                2,
                new Vec3(1f, 0f, 2f),
                0f,
                175f,
                StructureState.Site,
                0f,
                false,
                Array.Empty<ItemCost>(),
                null,
                null,
                null,
                false);
    }
}
#endif
