// Civilian witness core: which crowd bodies may witness a crime, when victim awareness settles it, and the
// nearest-first ordering that keeps a small linecast budget pointed at the closest civilians.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class CivilianWitnessRulesTests
    {
        [Test]
        public void MaxRecordsPerActIsCappedForACrowd()
        {
            Assert.That(CivilianWitnessRules.MaxRecordsPerAct, Is.EqualTo(8));
        }

        [Test]
        public void TrespassHasItsOwnScanAndEveryOtherKindScansTheCrowd()
        {
            foreach (WitnessKind kind in System.Enum.GetValues(typeof(WitnessKind)))
            {
                var expected = kind != WitnessKind.Trespass;
                Assert.That(CivilianWitnessRules.ScansOnReport(kind), Is.EqualTo(expected), kind.ToString());
            }
        }

        [Test]
        public void OnlyAnIdentifiedPersonCanWitness()
        {
            Assert.That(CivilianWitnessRules.CanWitness(-1), Is.False);
            Assert.That(CivilianWitnessRules.CanWitness(0), Is.True);
        }

        [Test]
        public void SuccessfulPickLeavesTheVictimUnaware()
        {
            var victim = PerceptionKeys.Person(7);
            var bystander = PerceptionKeys.Person(9);

            Assert.That(CivilianWitnessRules.IsUnawareVictim(victim, victim, VictimAwareness.Unaware), Is.True);
            Assert.That(CivilianWitnessRules.IsUnawareVictim(bystander, victim, VictimAwareness.Unaware), Is.False);
        }

        [Test]
        public void FailedPickLeavesTheVictimNoticing()
        {
            var victim = PerceptionKeys.Person(7);
            var bystander = PerceptionKeys.Person(9);

            Assert.That(CivilianWitnessRules.IsNoticingVictim(victim, victim, VictimAwareness.Noticed), Is.True);
            Assert.That(CivilianWitnessRules.IsUnawareVictim(victim, victim, VictimAwareness.Noticed), Is.False);
            Assert.That(CivilianWitnessRules.IsNoticingVictim(bystander, victim, VictimAwareness.Noticed), Is.False);
        }

        [Test]
        public void UnknownVictimAwarenessIsNeitherUnawareNorNoticing()
        {
            var victim = PerceptionKeys.Person(7);

            Assert.That(CivilianWitnessRules.IsUnawareVictim(victim, victim, VictimAwareness.Unknown), Is.False);
            Assert.That(CivilianWitnessRules.IsNoticingVictim(victim, victim, VictimAwareness.Unknown), Is.False);
        }

        [Test]
        public void ANullVictimKeyNeverMatchesEvenWithANullObserverKey()
        {
            Assert.That(CivilianWitnessRules.IsUnawareVictim(0L, 0L, VictimAwareness.Unaware), Is.False);
            Assert.That(CivilianWitnessRules.IsNoticingVictim(0L, 0L, VictimAwareness.Noticed), Is.False);
        }

        [Test]
        public void SortNearestFirstOrdersNearToFar()
        {
            var distances = new[] { 4f, 1f, 3f, 2f };
            var order = new int[4];

            CivilianWitnessRules.SortNearestFirst(distances, order, 4);

            Assert.That(order, Is.EqualTo(new[] { 1, 3, 2, 0 }));
        }

        [Test]
        public void SortNearestFirstIsStableOnTies()
        {
            var distances = new[] { 2f, 1f, 1f, 3f };
            var order = new int[4];

            CivilianWitnessRules.SortNearestFirst(distances, order, 4);

            Assert.That(order, Is.EqualTo(new[] { 1, 2, 0, 3 }));
        }

        [Test]
        public void SortNearestFirstHandlesAnEmptyOrSingleCandidate()
        {
            var distances = new[] { 7f };
            var order = new[] { -1 };

            CivilianWitnessRules.SortNearestFirst(distances, order, 0);
            Assert.That(order, Is.EqualTo(new[] { -1 }));

            CivilianWitnessRules.SortNearestFirst(distances, order, 1);
            Assert.That(order, Is.EqualTo(new[] { 0 }));
        }

        [Test]
        public void SortNearestFirstIgnoresEntriesPastTheCount()
        {
            var distances = new[] { 3f, 1f, 0f };
            var order = new[] { -1, -1, -1 };

            CivilianWitnessRules.SortNearestFirst(distances, order, 2);

            Assert.That(order, Is.EqualTo(new[] { 1, 0, -1 }));
        }
    }
}
