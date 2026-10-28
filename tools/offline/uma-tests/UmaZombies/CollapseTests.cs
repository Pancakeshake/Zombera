// CollapseTests.cs
// Offline tests for the pure outbreak-collapse core: the daily budget arithmetic, the weighted picker's
// eligibility matrix and its zero-allocation contract. No Unity objects are created.

#region

using System;
using NUnit.Framework;
using Zombera.AI.Turning;
using Zombera.Systems;

#endregion

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class CollapseTests
    {
        [Test]
        public void Budget_DormantPhaseOwesNothing()
        {
            Assert.That(
                CollapseBudget.FractionForPhase(OutbreakPhase.Dormant, 0.05f, 0.15f, 0.30f),
                Is.EqualTo(0f));
            Assert.That(CollapseBudget.Owed(100, 0f, 1f, 1f, 0), Is.EqualTo(0));
        }

        [Test]
        public void Budget_RoundsUpAndClampsElapsedFraction()
        {
            // 10 x 0.05 = 0.5, which rounds up to one collapse.
            Assert.That(CollapseBudget.Owed(10, 0.05f, 1f, 1f, 0), Is.EqualTo(1));

            // Half the day gives a quarter of a collapse, still one when rounded up.
            Assert.That(CollapseBudget.Owed(10, 0.05f, 1f, 0.5f, 0), Is.EqualTo(1));

            // An elapsed fraction above 1 is clamped to 1.
            Assert.That(CollapseBudget.Owed(10, 0.05f, 1f, 5f, 0), Is.EqualTo(1));
        }

        [Test]
        public void Budget_ZeroElapsedFractionOwesNothing()
        {
            Assert.That(CollapseBudget.Owed(100, 0.5f, 1f, 0f, 0), Is.EqualTo(0));
            Assert.That(CollapseBudget.Owed(100, 0.5f, 1f, -1f, 0), Is.EqualTo(0));
            Assert.That(CollapseBudget.Owed(100, 0.5f, 1f, float.NaN, 0), Is.EqualTo(0));
        }

        [Test]
        public void Budget_SubtractsDoneTodayAndNeverGoesNegative()
        {
            Assert.That(CollapseBudget.Owed(100, 0.10f, 1f, 1f, 3), Is.EqualTo(7));
            Assert.That(CollapseBudget.Owed(100, 0.10f, 1f, 1f, 10), Is.EqualTo(0));
            Assert.That(CollapseBudget.Owed(100, 0.10f, 1f, 1f, 99), Is.EqualTo(0));
            Assert.That(CollapseBudget.Owed(0, 0.50f, 1f, 1f, 0), Is.EqualTo(0));
            Assert.That(CollapseBudget.Owed(-5, 0.50f, 1f, 1f, 0), Is.EqualTo(0));
        }

        [Test]
        public void Budget_ScalesWithSpawnRateMultiplier()
        {
            Assert.That(CollapseBudget.Owed(100, 0.10f, 1f, 1f, 0), Is.EqualTo(10));
            Assert.That(CollapseBudget.Owed(100, 0.10f, 0.5f, 1f, 0), Is.EqualTo(5));
            Assert.That(CollapseBudget.Owed(100, 0.10f, 0.25f, 1f, 0), Is.EqualTo(3));
            Assert.That(CollapseBudget.Owed(100, 0.10f, 2f, 1f, 0), Is.EqualTo(20));
            Assert.That(CollapseBudget.Owed(100, 0.10f, 0f, 1f, 0), Is.EqualTo(0));
        }

        [Test]
        public void PhaseFractions_ReturnConfiguredValueAndDormantIsZero()
        {
            Assert.That(
                CollapseBudget.FractionForPhase(OutbreakPhase.Incipient, 0.05f, 0.15f, 0.30f),
                Is.EqualTo(0.05f).Within(1e-6f));
            Assert.That(
                CollapseBudget.FractionForPhase(OutbreakPhase.Escalating, 0.05f, 0.15f, 0.30f),
                Is.EqualTo(0.15f).Within(1e-6f));
            Assert.That(
                CollapseBudget.FractionForPhase(OutbreakPhase.Saturated, 0.05f, 0.15f, 0.30f),
                Is.EqualTo(0.30f).Within(1e-6f));
            Assert.That(
                CollapseBudget.FractionForPhase((OutbreakPhase)99, 0.05f, 0.15f, 0.30f),
                Is.EqualTo(0f));
        }

        [Test]
        public void Picker_ExcludesThePlayer()
        {
            var candidates = new[] { Candidate(isPlayer: true) };

            Assert.That(CollapsePicker.Pick(candidates, Saturated, false, 0f, 0.5), Is.EqualTo(-1));
        }

        [Test]
        public void Picker_ExcludesSquadUnlessAllowed()
        {
            var candidates = new[] { Candidate(index: 4, isSquad: true) };

            Assert.That(CollapsePicker.Pick(candidates, Saturated, false, 0f, 0.5), Is.EqualTo(-1));
            Assert.That(CollapsePicker.Pick(candidates, Saturated, true, 0f, 0.5), Is.EqualTo(4));
        }

        [Test]
        public void Picker_ExcludesExemptCandidates()
        {
            var candidates = new[] { Candidate(exempt: true) };

            Assert.That(CollapsePicker.Pick(candidates, Saturated, false, 0f, 0.5), Is.EqualTo(-1));
        }

        [Test]
        public void Picker_ExcludesCandidatesBelowTheirEarliestPhase()
        {
            var candidates = new[] { Candidate(index: 2, earliestPhase: (int)OutbreakPhase.Escalating) };

            Assert.That(CollapsePicker.Pick(candidates, (int)OutbreakPhase.Incipient, false, 0f, 0.5),
                Is.EqualTo(-1));
            Assert.That(CollapsePicker.Pick(candidates, (int)OutbreakPhase.Escalating, false, 0f, 0.5),
                Is.EqualTo(2));
        }

        [Test]
        public void Picker_ExcludesAlreadyCollapsedCandidates()
        {
            var candidates = new[] { Candidate(alreadyCollapsed: true) };

            Assert.That(CollapsePicker.Pick(candidates, Saturated, false, 0f, 0.5), Is.EqualTo(-1));
        }

        [Test]
        public void Picker_EnforcesMinimumPlayerDistance()
        {
            var tooClose = new[] { Candidate(index: 1, sqrDistance: 4.9f * 4.9f) };
            var onTheEdge = new[] { Candidate(index: 2, sqrDistance: 5f * 5f) };

            Assert.That(CollapsePicker.Pick(tooClose, Saturated, false, 5f, 0.5), Is.EqualTo(-1));
            Assert.That(CollapsePicker.Pick(onTheEdge, Saturated, false, 5f, 0.5), Is.EqualTo(2));
        }

        [Test]
        public void Picker_ReturnsMinusOneWhenNothingIsEligible()
        {
            var allIneligible = new[]
            {
                Candidate(index: 0, isPlayer: true),
                Candidate(index: 1, exempt: true),
                Candidate(index: 2, alreadyCollapsed: true),
                Candidate(index: 3, isSquad: true)
            };

            Assert.That(CollapsePicker.Pick(allIneligible, Saturated, false, 0f, 0.5), Is.EqualTo(-1));
            Assert.That(CollapsePicker.Pick(Array.Empty<CollapseCandidateData>(), Saturated, false, 0f, 0.5),
                Is.EqualTo(-1));
            Assert.That(CollapsePicker.Pick(null, Saturated, false, 0f, 0.5), Is.EqualTo(-1));
        }

        [Test]
        public void Picker_WeightedDrawFollowsWeightsWithinThreePercent()
        {
            var candidates = new[]
            {
                Candidate(index: 0, weight: 1f),
                Candidate(index: 1, weight: 2f),
                Candidate(index: 2, weight: 3f)
            };

            const int rolls = 10000;
            var counts = new int[3];

            for (var i = 0; i < rolls; i++)
            {
                var picked = CollapsePicker.Pick(candidates, Saturated, false, 0f, (i + 0.5) / rolls);
                if (picked < 0) Assert.Fail("every roll should find an eligible candidate");

                counts[picked]++;
            }

            var expected = new[] { 1.0 / 6.0, 2.0 / 6.0, 3.0 / 6.0 };

            for (var i = 0; i < counts.Length; i++)
            {
                Assert.That(
                    counts[i] / (double)rolls,
                    Is.EqualTo(expected[i]).Within(0.03 * expected[i]),
                    $"candidate {i} share");
            }
        }

        [Test]
        public void Picker_DoesNotAllocate()
        {
            var candidates = new[]
            {
                Candidate(index: 0, weight: 1f),
                Candidate(index: 1, weight: 2f),
                Candidate(index: 2, weight: 3f)
            };

            for (var i = 0; i < 64; i++) CollapsePicker.Pick(candidates, Saturated, false, 0f, 0.5);

            GC.GetAllocatedBytesForCurrentThread();
            var before = GC.GetAllocatedBytesForCurrentThread();

            var sum = 0;
            for (var i = 0; i < 10000; i++)
                sum += CollapsePicker.Pick(candidates, Saturated, false, 0f, (i + 0.5) / 10000.0);

            var after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(sum, Is.GreaterThanOrEqualTo(0));
            Assert.That(after, Is.EqualTo(before), "the picker must not allocate after warm-up");
        }

        private const int Saturated = (int)OutbreakPhase.Saturated;

        private static CollapseCandidateData Candidate(
            int index = 0,
            float weight = 1f,
            int earliestPhase = (int)OutbreakPhase.Dormant,
            bool exempt = false,
            bool isPlayer = false,
            bool isSquad = false,
            bool alreadyCollapsed = false,
            float sqrDistance = 0f)
        {
            return new CollapseCandidateData(
                index,
                weight,
                earliestPhase,
                exempt,
                isPlayer,
                isSquad,
                alreadyCollapsed,
                sqrDistance);
        }
    }
}
