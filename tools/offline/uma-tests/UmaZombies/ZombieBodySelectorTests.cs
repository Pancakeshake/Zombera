#region

using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.AI;

#endregion

namespace Zombera.OfflineTests
{
    /// <summary>
    ///     Offline tests for the UMA zombie body switch and the pure body-selection rules. No scene, no asset
    ///     database and no Unity editor: candidates are built by hand and every random input is explicit.
    /// </summary>
    [TestFixture]
    public sealed class ZombieBodySelectorTests
    {
        // ---------------------------------------------------------------- switch / command line

        [Test]
        public void TryParse_SpacedUma_ReadsUmaBaked()
        {
            var args = new[] { "-zombieBodies", "uma" };

            Assert.That(ZombieBodySourceOverride.TryParse(args, out var source), Is.True);
            Assert.That(source, Is.EqualTo(ZombieBodySource.UmaBaked));
        }

        [Test]
        public void TryParse_InlineUma_ReadsUmaBaked()
        {
            var args = new[] { "-zombieBodies=uma" };

            Assert.That(ZombieBodySourceOverride.TryParse(args, out var source), Is.True);
            Assert.That(source, Is.EqualTo(ZombieBodySource.UmaBaked));
        }

        [Test]
        public void TryParse_UppercaseRetopo_ReadsRetopo()
        {
            var args = new[] { "-zombieBodies", "RETOPO" };

            Assert.That(ZombieBodySourceOverride.TryParse(args, out var source), Is.True);
            Assert.That(source, Is.EqualTo(ZombieBodySource.Retopo));
        }

        [Test]
        public void TryParse_InlineUppercaseRetopo_ReadsRetopo()
        {
            var args = new[] { "-zombieBodies=ReToPo" };

            Assert.That(ZombieBodySourceOverride.TryParse(args, out var source), Is.True);
            Assert.That(source, Is.EqualTo(ZombieBodySource.Retopo));
        }

        [Test]
        public void TryParse_MissingFlagOrNullArgs_ReturnsFalse()
        {
            var args = new[] { "-batchmode", "-nographics", "-projectPath", "A:\\Zombera" };

            Assert.That(ZombieBodySourceOverride.TryParse(args, out var fromArgs), Is.False);
            Assert.That(fromArgs, Is.EqualTo(ZombieBodySource.Retopo));
            Assert.That(ZombieBodySourceOverride.TryParse(null, out var fromNull), Is.False);
            Assert.That(fromNull, Is.EqualTo(ZombieBodySource.Retopo));
        }

        [Test]
        public void TryParse_BadValue_ReturnsFalse()
        {
            var args = new[] { "-zombieBodies", "zombie" };

            Assert.That(ZombieBodySourceOverride.TryParse(args, out _), Is.False);
        }

        [Test]
        public void TryParse_EmptyInlineValue_ReturnsFalse()
        {
            var args = new[] { "-zombieBodies=" };

            Assert.That(ZombieBodySourceOverride.TryParse(args, out _), Is.False);
        }

        [Test]
        public void TryParse_FlagWithNoValue_ReturnsFalse()
        {
            var args = new[] { "-zombieBodies" };

            Assert.That(ZombieBodySourceOverride.TryParse(args, out _), Is.False);
        }

        [Test]
        public void TryParse_LastWellFormedOccurrenceWins()
        {
            var args = new[] { "-zombieBodies", "retopo", "-zombieBodies=uma" };

            Assert.That(ZombieBodySourceOverride.TryParse(args, out var source), Is.True);
            Assert.That(source, Is.EqualTo(ZombieBodySource.UmaBaked));
        }

        [Test]
        public void Resolve_UsesSerializedValueWhenNoFlagIsPresent()
        {
            Assert.That(
                ZombieBodySourceOverride.Resolve(ZombieBodySource.UmaBaked, new[] { "-batchmode" }),
                Is.EqualTo(ZombieBodySource.UmaBaked));
            Assert.That(
                ZombieBodySourceOverride.Resolve(ZombieBodySource.Retopo, null),
                Is.EqualTo(ZombieBodySource.Retopo));
        }

        [Test]
        public void Resolve_FlagWinsOverSerializedValue()
        {
            Assert.That(
                ZombieBodySourceOverride.Resolve(ZombieBodySource.Retopo, new[] { "-zombieBodies", "uma" }),
                Is.EqualTo(ZombieBodySource.UmaBaked));
            Assert.That(
                ZombieBodySourceOverride.Resolve(ZombieBodySource.UmaBaked, new[] { "-zombieBodies", "retopo" }),
                Is.EqualTo(ZombieBodySource.Retopo));
        }

        [Test]
        public void Resolve_BadFlagValueKeepsSerializedValue()
        {
            Assert.That(
                ZombieBodySourceOverride.Resolve(ZombieBodySource.UmaBaked, new[] { "-zombieBodies", "bogus" }),
                Is.EqualTo(ZombieBodySource.UmaBaked));
        }

        // ---------------------------------------------------------------- session subset

        [Test]
        public void SelectSessionSubset_IsDeterministicPerSeed()
        {
            var all = BuildCandidates(100);
            var first = new List<int>();
            var second = new List<int>();

            ZombieBodySelector.SelectSessionSubset(all, 32, 123456, first);
            ZombieBodySelector.SelectSessionSubset(all, 32, 123456, second);

            Assert.That(second, Is.EqualTo(first));
        }

        [Test]
        public void SelectSessionSubset_HasMinOfCapAndCount_WithoutDuplicates()
        {
            var all = BuildCandidates(100);
            var subset = new List<int>();

            var count = ZombieBodySelector.SelectSessionSubset(all, 32, 7, subset);

            Assert.That(count, Is.EqualTo(32));
            Assert.That(subset.Count, Is.EqualTo(32));
            Assert.That(new HashSet<int>(subset).Count, Is.EqualTo(32));
            foreach (var position in subset) Assert.That(position, Is.InRange(0, 99));
        }

        [Test]
        public void SelectSessionSubset_WhenCatalogFits_ReturnsEveryBodyInOrder()
        {
            var all = BuildCandidates(5);
            var subset = new List<int> { 42, 43 };

            var count = ZombieBodySelector.SelectSessionSubset(all, 32, 5, subset);

            Assert.That(count, Is.EqualTo(5));
            Assert.That(subset, Is.EqualTo(new[] { 0, 1, 2, 3, 4 }));
        }

        [Test]
        public void SelectSessionSubset_DiffersAcrossSeeds()
        {
            var all = BuildCandidates(100);
            var first = new List<int>();
            var second = new List<int>();

            ZombieBodySelector.SelectSessionSubset(all, 32, 111, first);
            ZombieBodySelector.SelectSessionSubset(all, 32, 222, second);

            Assert.That(second, Is.Not.EqualTo(first));
        }

        [Test]
        public void SelectSessionSubset_ClearsOutputAndHandlesUnusableInputs()
        {
            var subset = new List<int> { 9 };
            var all = BuildCandidates(10);

            Assert.That(ZombieBodySelector.SelectSessionSubset(null, 32, 1, subset), Is.EqualTo(0));
            Assert.That(subset, Is.Empty);

            subset.Add(9);
            Assert.That(ZombieBodySelector.SelectSessionSubset(BuildCandidates(0), 32, 1, subset), Is.EqualTo(0));
            Assert.That(subset, Is.Empty);

            Assert.That(ZombieBodySelector.SelectSessionSubset(all, 0, 1, subset), Is.EqualTo(0));
            Assert.That(ZombieBodySelector.SelectSessionSubset(all, -3, 1, subset), Is.EqualTo(0));
        }

        // ---------------------------------------------------------------- weighted pick

        [Test]
        public void PickWeighted_FrequenciesTrackWeights()
        {
            var all = BuildWeightedCandidates(1f, 2f, 3f, 4f);
            var subset = new List<int> { 0, 1, 2, 3 };
            var weights = new[] { 1f, 2f, 3f, 4f };
            var counts = new int[weights.Length];
            const int rolls = 10000;

            for (var i = 0; i < rolls; i++)
            {
                var roll = (i + 0.5) / rolls;
                var picked = ZombieBodySelector.PickWeighted(all, subset, null, roll);

                Assert.That(picked, Is.InRange(0, weights.Length - 1));
                counts[picked]++;
            }

            for (var i = 0; i < weights.Length; i++)
            {
                var expected = weights[i] / 10d;
                var actual = counts[i] / (double)rolls;
                Assert.That(actual, Is.EqualTo(expected).Within(0.03), "weight share for candidate " + i);
            }
        }

        [Test]
        public void PickWeighted_NeverPicksZeroWeight()
        {
            var all = BuildWeightedCandidates(1f, 0f, 3f, 0f);
            var subset = new List<int> { 0, 1, 2, 3 };
            const int rolls = 10000;

            for (var i = 0; i < rolls; i++)
            {
                var picked = ZombieBodySelector.PickWeighted(all, subset, null, (i + 0.5) / rolls);

                Assert.That(picked, Is.Not.EqualTo(1));
                Assert.That(picked, Is.Not.EqualTo(3));
            }
        }

        [Test]
        public void PickWeighted_EmptySubsetOrZeroTotalWeight_ReturnsMinusOne()
        {
            var all = BuildWeightedCandidates(1f, 2f);

            Assert.That(ZombieBodySelector.PickWeighted(all, new List<int>(), null, 0.5), Is.EqualTo(-1));
            Assert.That(ZombieBodySelector.PickWeighted(all, new List<int> { 0, 1 }, null, 0.5), Is.GreaterThanOrEqualTo(0));
            Assert.That(
                ZombieBodySelector.PickWeighted(BuildWeightedCandidates(0f, 0f), new List<int> { 0, 1 }, null, 0.5),
                Is.EqualTo(-1));
        }

        [Test]
        public void PickWeighted_RollOfOneLandsOnTheLastWeightedCandidate()
        {
            var all = BuildWeightedCandidates(1f, 1f);
            var subset = new List<int> { 0, 1 };

            Assert.That(ZombieBodySelector.PickWeighted(all, subset, null, 1.0), Is.EqualTo(1));
        }

        // ---------------------------------------------------------------- race filter

        [Test]
        public void PickWeighted_RaceFilterWithNoMatchFallsBackToAnyRace()
        {
            var all = BuildRacedCandidates("Female", "Female", "Female");
            var subset = new List<int> { 0, 1, 2 };
            var sawResult = false;

            for (var i = 0; i < 100; i++)
            {
                var picked = ZombieBodySelector.PickWeighted(all, subset, "Male", (i + 0.5) / 100d);

                Assert.That(picked, Is.GreaterThanOrEqualTo(0));
                Assert.That(all[picked].Race, Is.EqualTo("Female"));
                sawResult = true;
            }

            Assert.That(sawResult, Is.True);
        }

        [Test]
        public void PickWeighted_RaceFilterWithAMatchIgnoresOtherRaces()
        {
            var all = new List<BodyCandidate>
            {
                Candidate(0, "Male", new Color(0.5f, 0.5f, 0.5f), null, 0.01f),
                Candidate(1, "Female", new Color(0.5f, 0.5f, 0.5f), null, 1000f)
            };
            var subset = new List<int> { 0, 1 };

            for (var i = 0; i < 100; i++)
                Assert.That(ZombieBodySelector.PickWeighted(all, subset, "Male", (i + 0.5) / 100d), Is.EqualTo(0));
        }

        // ---------------------------------------------------------------- closest match

        [Test]
        public void ClosestMatch_SameRaceBeatsACloserSkinOfAnotherRace()
        {
            var target = new Color(0.1f, 0.1f, 0.1f, 1f);
            var all = new List<BodyCandidate>
            {
                Candidate(0, "Male", new Color(0.9f, 0.9f, 0.9f, 1f), null),
                Candidate(1, "Female", target, null)
            };
            var subset = new List<int> { 0, 1 };

            var picked = ZombieBodySelector.ClosestMatch(all, subset, "Male", target, null);

            Assert.That(picked, Is.EqualTo(0));
        }

        [Test]
        public void ClosestMatch_OrdersBySkinDistance()
        {
            var target = new Color(0.1f, 0.1f, 0.1f, 1f);
            var all = new List<BodyCandidate>
            {
                Candidate(0, "Male", new Color(0.6f, 0.1f, 0.1f, 1f), null),
                Candidate(1, "Male", new Color(0.2f, 0.1f, 0.1f, 1f), null)
            };
            var subset = new List<int> { 0, 1 };

            Assert.That(ZombieBodySelector.ClosestMatch(all, subset, "Male", target, null), Is.EqualTo(1));
        }

        [Test]
        public void ClosestMatch_WardrobeOverlapBreaksASkinTie()
        {
            var skin = new Color(0.3f, 0.3f, 0.3f, 1f);
            var all = new List<BodyCandidate>
            {
                Candidate(0, "Male", skin, new[] { "shirt" }),
                Candidate(1, "Male", skin, new[] { "shirt", "boots" })
            };
            var subset = new List<int> { 0, 1 };

            var picked = ZombieBodySelector.ClosestMatch(all, subset, "Male", skin, new[] { "shirt", "boots" });

            Assert.That(picked, Is.EqualTo(1));
        }

        [Test]
        public void ClosestMatch_IndexBreaksAnExactTie()
        {
            var skin = new Color(0.3f, 0.3f, 0.3f, 1f);
            var all = new List<BodyCandidate>
            {
                Candidate(5, "Male", skin, new[] { "shirt" }),
                Candidate(2, "Male", skin, new[] { "shirt" })
            };
            var subset = new List<int> { 0, 1 };

            var picked = ZombieBodySelector.ClosestMatch(all, subset, "Male", skin, new[] { "shirt" });

            Assert.That(picked, Is.EqualTo(1));
            Assert.That(all[picked].Index, Is.EqualTo(2));
        }

        [Test]
        public void ClosestMatch_RaceFilterWithNoMatchFallsBackToAnyRace()
        {
            var target = new Color(0.1f, 0.1f, 0.1f, 1f);
            var all = new List<BodyCandidate>
            {
                Candidate(0, "Female", new Color(0.9f, 0.1f, 0.1f, 1f), null),
                Candidate(1, "Female", new Color(0.2f, 0.1f, 0.1f, 1f), null)
            };
            var subset = new List<int> { 0, 1 };

            Assert.That(ZombieBodySelector.ClosestMatch(all, subset, "Male", target, null), Is.EqualTo(1));
        }

        [Test]
        public void ClosestMatch_EmptySubsetOrNullInputs_ReturnsMinusOne()
        {
            var all = BuildCandidates(4);

            Assert.That(ZombieBodySelector.ClosestMatch(all, new List<int>(), "Male", Color.white, null),
                Is.EqualTo(-1));
            Assert.That(ZombieBodySelector.ClosestMatch(null, new List<int> { 0 }, "Male", Color.white, null),
                Is.EqualTo(-1));
            Assert.That(ZombieBodySelector.ClosestMatch(all, null, "Male", Color.white, null), Is.EqualTo(-1));
        }

        // ---------------------------------------------------------------- body id

        [Test]
        public void FindBodyId_ReturnsTheCandidateIndex_OrMinusOne()
        {
            var all = BuildCandidates(10);

            Assert.That(ZombieBodySelector.FindBodyId(all, "body-7"), Is.EqualTo(7));
            Assert.That(ZombieBodySelector.FindBodyId(all, "BODY-7"), Is.EqualTo(7));
            Assert.That(ZombieBodySelector.FindBodyId(all, "missing"), Is.EqualTo(-1));
            Assert.That(ZombieBodySelector.FindBodyId(null, "body-1"), Is.EqualTo(-1));
        }

        // ---------------------------------------------------------------- allocation

        [Test]
        public void PickWeightedAndClosestMatch_DoNotAllocate()
        {
            var all = BuildCandidates(64);
            var subset = new List<int>(32);
            var wardrobe = new[] { "wardrobe-0", "wardrobe-1", "wardrobe-2" };
            var skin = new Color(0.4f, 0.5f, 0.6f, 1f);

            ZombieBodySelector.SelectSessionSubset(all, 32, 4242, subset);
            Assert.That(subset.Count, Is.EqualTo(32));

            for (var i = 0; i < 2000; i++)
            {
                ZombieBodySelector.PickWeighted(all, subset, "Male", (i % 97) / 97d);
                ZombieBodySelector.ClosestMatch(all, subset, "Male", skin, wardrobe);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();

            for (var i = 0; i < 1000; i++)
            {
                ZombieBodySelector.PickWeighted(all, subset, "Male", (i % 97) / 97d);
                ZombieBodySelector.ClosestMatch(all, subset, "Female", skin, wardrobe);
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.EqualTo(0), "bytes allocated by 1,000 pick + match calls");
        }

        // ---------------------------------------------------------------- helpers

        private static List<BodyCandidate> BuildCandidates(int count)
        {
            var all = new List<BodyCandidate>(count);

            for (var i = 0; i < count; i++)
            {
                var wardrobe = new[] { "wardrobe-" + i % 5, "wardrobe-" + (i + 1) % 5 };
                all.Add(Candidate(
                    i,
                    i % 2 == 0 ? "Male" : "Female",
                    new Color(0.2f + i * 0.005f, 0.3f, 0.4f, 1f),
                    wardrobe,
                    1f + i % 4,
                    i % 3 == 0));
            }

            return all;
        }

        private static List<BodyCandidate> BuildWeightedCandidates(params float[] weights)
        {
            var all = new List<BodyCandidate>(weights.Length);

            for (var i = 0; i < weights.Length; i++)
                all.Add(Candidate(i, "Male", Color.white, null, weights[i]));

            return all;
        }

        private static List<BodyCandidate> BuildRacedCandidates(params string[] races)
        {
            var all = new List<BodyCandidate>(races.Length);

            for (var i = 0; i < races.Length; i++)
                all.Add(Candidate(i, races[i], new Color(0.1f * i, 0.1f * i, 0.1f * i, 1f), null));

            return all;
        }

        private static BodyCandidate Candidate(
            int index,
            string race,
            Color skin,
            string[] wardrobeGuids,
            float weight = 1f,
            bool isTwin = true)
        {
            return new BodyCandidate(
                index,
                "body-" + index,
                race,
                skin,
                wardrobeGuids,
                weight,
                isTwin);
        }
    }
}
