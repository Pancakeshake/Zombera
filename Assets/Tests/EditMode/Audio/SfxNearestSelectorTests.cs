using NUnit.Framework;
using UnityEngine;

namespace Zombera.Audio.Tests
{
    public sealed class SfxNearestSelectorTests
    {
        private static SfxCandidate[] BuildCandidates()
        {
            return new[]
            {
                new SfxCandidate(1, new Vector3(5f, 0f, 0f), 0, 0),
                new SfxCandidate(2, new Vector3(1f, 0f, 0f), 1, 0),
                new SfxCandidate(3, new Vector3(3f, 0f, 0f), 2, 0),
                new SfxCandidate(4, new Vector3(2f, 0f, 0f), 3, 0)
            };
        }

        [Test]
        public void Select_ReturnsNearestFirst()
        {
            var result = new int[2];
            var picked = SfxNearestSelector.Select(Vector3.zero, BuildCandidates(), 4, 2, result);
            Assert.That(picked, Is.EqualTo(2));
            Assert.That(result[0], Is.EqualTo(1));
            Assert.That(result[1], Is.EqualTo(3));
        }

        [Test]
        public void Select_TiesBreakOnSmallerId()
        {
            var candidates = new[]
            {
                new SfxCandidate(20, new Vector3(2f, 0f, 0f), 0, 0),
                new SfxCandidate(10, new Vector3(-2f, 0f, 0f), 1, 0)
            };
            var result = new int[1];
            SfxNearestSelector.Select(Vector3.zero, candidates, 2, 1, result);
            Assert.That(result[0], Is.EqualTo(1));
        }

        [Test]
        public void Select_ClampsToResultLength()
        {
            var result = new int[2];
            var picked = SfxNearestSelector.Select(Vector3.zero, BuildCandidates(), 4, 10, result);
            Assert.That(picked, Is.EqualTo(2));
        }

        [Test]
        public void Select_EmptyOrInvalidInputs_ReturnZero()
        {
            var result = new int[2];
            Assert.That(SfxNearestSelector.Select(Vector3.zero, null, 4, 2, result), Is.EqualTo(0));
            Assert.That(SfxNearestSelector.Select(Vector3.zero, BuildCandidates(), 0, 2, result), Is.EqualTo(0));
            Assert.That(SfxNearestSelector.Select(Vector3.zero, BuildCandidates(), 4, 0, result), Is.EqualTo(0));
            Assert.That(SfxNearestSelector.Select(Vector3.zero, BuildCandidates(), 4, 2, null), Is.EqualTo(0));
        }

        [Test]
        public void Select_NeverRepeatsAnIndex()
        {
            var result = new int[4];
            var picked = SfxNearestSelector.Select(Vector3.zero, BuildCandidates(), 4, 4, result);
            Assert.That(picked, Is.EqualTo(4));
            Assert.That(result[0], Is.Not.EqualTo(result[1]));
            Assert.That(result[0], Is.Not.EqualTo(result[2]));
            Assert.That(result[0], Is.Not.EqualTo(result[3]));
            Assert.That(result[1], Is.Not.EqualTo(result[2]));
            Assert.That(result[1], Is.Not.EqualTo(result[3]));
            Assert.That(result[2], Is.Not.EqualTo(result[3]));
        }
    }
}
